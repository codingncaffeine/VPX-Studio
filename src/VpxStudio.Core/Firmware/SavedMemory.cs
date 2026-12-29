namespace VpxStudio.Core.Firmware;

/// <summary>
/// A machine's saved memory, as the emulator's file holds it, read and changed through the machine's map. A
/// change also brings the copies and sums the machine checks up to date, or the machine would drop it.
/// </summary>
public sealed class SavedMemory
{
    private const int SwitchBytes = 6;
    private readonly byte[] _data;
    private readonly MemoryMap? _map;

    public SavedMemory(byte[] data, MemoryMap? map)
    {
        if (data.Length < SwitchBytes || (map is not null && data.Length != map.FileLength))
        {
            throw new InvalidDataException("The table's memory file does not have the length this machine's should.");
        }

        _data = (byte[])data.Clone();
        _map = map;
    }

    public byte[] ToArray() => (byte[])_data.Clone();

    /// <summary>The first 32 switches on the machine's circuit board. The emulator keeps them at the end of the file, switch 1 in the lowest bit.</summary>
    public uint Switches
    {
        get => BitConverter.IsLittleEndian ? BitConverter.ToUInt32(_data, _data.Length - SwitchBytes) : throw new PlatformNotSupportedException();
        set => BitConverter.TryWriteBytes(_data.AsSpan(_data.Length - SwitchBytes), value);
    }

    public long Read(MappedSetting setting)
    {
        long value = 0;
        foreach (var address in Order(setting))
        {
            var (part, nibble) = Get(address);
            value = setting.Decimal
                ? nibble == Nibble.Both ? (value * 100) + (Digit(part >> 4) * 10) + Digit(part & 15) : (value * 10) + Digit(part)
                : (value * (nibble == Nibble.Both ? 256 : 16)) + part;
        }

        return value;
    }

    /// <summary>A score or a count, or null when the emulator does not save the memory it is in.</summary>
    public long? Read(MappedValue value)
    {
        if (value.Coding == ValueCoding.Switches)
        {
            if (value.Addresses.Any(number => number is < 1 or > 32))
            {
                return null;
            }

            var position = value.Addresses.Aggregate(0, (sum, number) => (sum * 2) + (int)((Switches >> ((int)number - 1)) & 1));
            return position < value.Choices.Count && value.Choices[position] >= 0 ? value.Choices[position] : null;
        }

        if (_map is null || value.Addresses.Any(address => !_map.Regions.Any(region => address >= region.Address && address < region.Address + (uint)region.Size)))
        {
            return null;
        }

        return Decode(value, Get);
    }

    /// <summary>The same from the memory of a machine that is switched on. Null when some of it could not be read.</summary>
    internal static long? ReadLive(MappedValue value, MemoryMap map, IReadOnlyDictionary<uint, byte> memory)
    {
        if (value.Coding == ValueCoding.Switches || !value.Addresses.All(memory.ContainsKey))
        {
            return null;
        }

        return Decode(value, address => InHalf(memory[address], map.Halves.FirstOrDefault(region => address >= region.Address && address < region.Address + (uint)region.Size)?.Nibble ?? Nibble.Both));
    }

    private static long? Decode(MappedValue value, Func<uint, (int Value, Nibble Nibble)> get)
    {
        try
        {
            long total = 0;
            foreach (var address in value.Addresses)
            {
                var (part, nibble) = get(address);
                part &= value.Mask;
                if (nibble == Nibble.Both && value.Half != Nibble.Both)
                {
                    (part, nibble) = (value.Half == Nibble.Low ? part & 15 : part >> 4, value.Half);
                }

                total = checked(value.Coding == ValueCoding.Decimal
                    ? nibble == Nibble.Both ? (total * 100) + (Digit(part >> 4) * 10) + Digit(part & 15) : (total * 10) + Digit(part)
                    : (total * (nibble == Nibble.Both ? 256 : 16)) + part);
            }

            return value.Coding == ValueCoding.Flag
                ? total + value.Offset != 0 != value.Inverted ? 1 : 0
                : checked(((total - (total % value.Step)) * value.Scale) + value.Offset);
        }
        catch (OverflowException)
        {
            // No machine counts this far: the memory holds something else.
            return null;
        }
    }

    /// <summary>True when every sum over the setting's memory is right now. If one is not, the machine is not using this memory as the map describes.</summary>
    public bool IsSound(MappedSetting setting) => _map!.IsUnchecked ? _map.Settings.All(IsWithinLimits) : setting.IsProven
        ? _map.Sums.All(sum => Stored(sum) == Computed(sum))
        : Copies(setting).All(address => _map.Sums.Where(sum => Covers(sum, address)).All(sum => Stored(sum) == Computed(sum)));

    /// <summary>True when the setting's memory is guarded by a sum or kept in copies, so that a change can be made the way the machine makes it.</summary>
    public bool IsGuarded(MappedSetting setting) => setting.IsProven || _map!.IsUnchecked ||
        _map.Sums.Any(sum => Covers(sum, setting.Start)) || _map.Mirrors.Any(mirror => mirror.Starts.Any(start => setting.Start >= start && setting.Start < start + (uint)mirror.Length));

    private bool IsWithinLimits(MappedSetting setting) => Read(setting) is var value
        && (setting.Kind == ValueKind.Choice ? value < setting.Values.Count : (setting.Minimum is not { } low || value >= low) && (setting.Maximum is not { } high || value <= high));

    public void Write(MappedSetting setting, long value)
    {
        if (value < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(value));
        }

        var rest = value;
        foreach (var address in Order(setting).Reverse())
        {
            var nibble = RegionOf(address).Nibble;
            int part;
            if (setting.Decimal)
            {
                (part, rest) = nibble == Nibble.Both ? ((int)((rest / 10 % 10 * 16) + (rest % 10)), rest / 100) : ((int)(rest % 10), rest / 10);
            }
            else
            {
                (part, rest) = nibble == Nibble.Both ? ((int)(rest & 255), rest >> 8) : ((int)(rest & 15), rest >> 4);
            }

            foreach (var copy in CopiesOf(address))
            {
                Set(copy, part);
            }
        }

        if (rest != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(value));
        }

        // The copies come first: a sum can cover them.
        var touched = Copies(setting).ToList();
        foreach (var sum in _map!.Sums.Where(sum => touched.Any(address => Covers(sum, address))))
        {
            var total = Computed(sum);
            if (sum.StoredBytes == 2)
            {
                Set(sum.StoredAt, _map.BigEndian ? total >> 8 : total & 255);
                Set(sum.StoredAt + 1, _map.BigEndian ? total & 255 : total >> 8);
            }
            else
            {
                Set(sum.StoredAt, total);
            }
        }
    }

    private IEnumerable<uint> Order(MappedSetting setting)
    {
        var addresses = Enumerable.Range(0, setting.Length).Select(index => setting.Start + (uint)index);
        return setting.BigEndian ? addresses : addresses.Reverse();
    }

    private IEnumerable<uint> Copies(MappedSetting setting) => Order(setting).SelectMany(CopiesOf).Distinct();

    private IEnumerable<uint> CopiesOf(uint address)
    {
        var copies = new HashSet<uint> { address };
        foreach (var mirror in _map!.Mirrors)
        {
            foreach (var start in mirror.Starts)
            {
                if (address >= start && address < start + (uint)mirror.Length)
                {
                    copies.UnionWith(mirror.Starts.Select(other => other + (address - start)));
                }
            }
        }

        return copies;
    }

    private static bool Covers(MemorySum sum, uint address) => address >= sum.Start && address < sum.Start + (uint)sum.Length;

    private int Computed(MemorySum sum)
    {
        var total = 0;
        for (uint index = 0; index < sum.Length; index++)
        {
            total += Get(sum.Start + index).Value;
        }

        var mask = (1 << sum.Bits) - 1;
        return (sum.Complement ? ~total : total) & mask;
    }

    private int Stored(MemorySum sum)
    {
        if (sum.StoredBytes == 1)
        {
            return Get(sum.StoredAt).Value & ((1 << sum.Bits) - 1);
        }

        var (first, second) = (Get(sum.StoredAt).Value, Get(sum.StoredAt + 1).Value);
        return _map!.BigEndian ? (first << 8) | second : (second << 8) | first;
    }

    private SavedRegion RegionOf(uint address) =>
        _map!.Regions.FirstOrDefault(region => address >= region.Address && address < region.Address + (uint)region.Size)
        ?? throw new InvalidDataException("The machine's map names memory that is not saved.");

    private (int Value, Nibble Nibble) Get(uint address)
    {
        var region = RegionOf(address);
        var stored = _data[region.FileOffset + (int)(address - region.Address)];
        return InHalf(stored, region.Nibble);
    }

    private static (int Value, Nibble Nibble) InHalf(byte stored, Nibble nibble) => (nibble switch { Nibble.Low => stored & 15, Nibble.High => stored >> 4, _ => stored }, nibble);

    /// <summary>Changes one value. In 4-bit memory the other half of the byte is left as it is.</summary>
    private void Set(uint address, int value)
    {
        var region = RegionOf(address);
        ref var stored = ref _data[region.FileOffset + (int)(address - region.Address)];
        stored = region.Nibble switch
        {
            Nibble.Low => (byte)((stored & 0xF0) | (value & 15)),
            Nibble.High => (byte)((stored & 0x0F) | ((value & 15) << 4)),
            _ => (byte)value,
        };
    }

    private static int Digit(int value) => value > 9 ? 0 : value;
}
