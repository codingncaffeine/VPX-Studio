namespace VpxStudio.Core.Firmware;

/// <summary>What to do about a subroutine the program is about to call.</summary>
internal enum CallAction
{
    Enter,
    Skip,
    Stop,
}

/// <summary>
/// Runs short pieces of 65C02 program code: a machine's own routines for one of its settings. There are no
/// interrupts, no timing and no hardware. The first 8 KB are memory, nothing answers between that and
/// 4000 hex, and what is above cannot be written.
/// </summary>
internal sealed class Cpu65C02
{
    private const int MemorySize = 0x2000;
    private const int RomStart = 0x4000;
    private readonly byte[] _space;
    private byte _x, _y, _stack;
    private bool _negative, _overflow, _decimal, _interrupts, _zero, _carry;

    /// <param name="rom">64 KB as the processor sees it. Only the part from 4000 hex is used.</param>
    public Cpu65C02(byte[] rom)
    {
        if (rom.Length != 0x10000)
        {
            throw new InvalidDataException("The program ROM does not have the expected length.");
        }

        _space = (byte[])rom.Clone();
        _space.AsSpan(0, RomStart).Clear();
    }

    /// <summary>The accumulator, where the routines leave a value for the one they call.</summary>
    public byte A { get; private set; }

    public Span<byte> Memory => _space.AsSpan(0, MemorySize);

    /// <summary>Some bytes of the ROM, or of whatever else is at a place.</summary>
    public ReadOnlySpan<byte> Rom(int at, int length) => _space.AsSpan(at, length);

    /// <summary>
    /// Runs from a place until <paramref name="until"/> is reached, a call or a jump is answered with
    /// <see cref="CallAction.Stop"/>, or the outermost routine returns. False when none of that happens within
    /// a generous number of steps, or the program does something this processor cannot.
    /// </summary>
    public bool Run(int start, int until, Func<int, CallAction> call)
    {
        const int MostSteps = 100_000;
        _stack = 0xFF;
        (_x, _y, A) = (0, 0, 0);
        (_negative, _overflow, _decimal, _interrupts, _zero, _carry) = (false, false, false, true, false, false);
        var at = (ushort)start;
        for (var step = 0; step < MostSteps; step++)
        {
            if (at == until)
            {
                return true;
            }

            if (at < RomStart)
            {
                return false;
            }

            var code = _space[at];
            var next = (ushort)(at + 1);
            int Byte() => _space[next++];
            int Word()
            {
                var low = Byte();
                return low | (Byte() << 8);
            }

            switch (code)
            {
                // Calls, jumps and returns.
                case 0x20:
                    var target = Word();
                    switch (call(target))
                    {
                        case CallAction.Stop:
                            return true;
                        case CallAction.Enter:
                            Push((next - 1) >> 8);
                            Push(next - 1);
                            next = (ushort)target;
                            break;
                    }

                    break;
                case 0x60:
                    if (_stack == 0xFF)
                    {
                        return true;
                    }

                    next = (ushort)((Pull() | (Pull() << 8)) + 1);
                    break;
                case 0x4C:
                    // A jump to a subroutine at the end of another is a call as well: it returns for both.
                    var place16 = Word();
                    switch (call(place16))
                    {
                        case CallAction.Stop:
                            return true;
                        case CallAction.Enter:
                            next = (ushort)place16;
                            break;
                        default:
                            if (_stack == 0xFF)
                            {
                                return true;
                            }

                            next = (ushort)((Pull() | (Pull() << 8)) + 1);
                            break;
                    }

                    break;
                case 0x6C: next = (ushort)Word16(Word()); break;
                case 0x7C: next = (ushort)Word16(Word() + _x); break;

                // Branches.
                case 0x80: Branch(true); break;
                case 0x10: Branch(!_negative); break;
                case 0x30: Branch(_negative); break;
                case 0x50: Branch(!_overflow); break;
                case 0x70: Branch(_overflow); break;
                case 0x90: Branch(!_carry); break;
                case 0xB0: Branch(_carry); break;
                case 0xD0: Branch(!_zero); break;
                case 0xF0: Branch(_zero); break;

                // Flags, registers and the stack.
                case 0x18: _carry = false; break;
                case 0x38: _carry = true; break;
                case 0x58: _interrupts = false; break;
                case 0x78: _interrupts = true; break;
                case 0xB8: _overflow = false; break;
                case 0xD8: _decimal = false; break;
                case 0xF8: _decimal = true; break;
                case 0xEA: break;
                case 0xAA: _x = Flags(A); break;
                case 0x8A: A = Flags(_x); break;
                case 0xA8: _y = Flags(A); break;
                case 0x98: A = Flags(_y); break;
                case 0xBA: _x = Flags(_stack); break;
                case 0x9A: _stack = _x; break;
                case 0xE8: _x = Flags(_x + 1); break;
                case 0xCA: _x = Flags(_x - 1); break;
                case 0xC8: _y = Flags(_y + 1); break;
                case 0x88: _y = Flags(_y - 1); break;
                case 0x1A: A = Flags(A + 1); break;
                case 0x3A: A = Flags(A - 1); break;
                case 0x48: Push(A); break;
                case 0x68: A = Flags(Pull()); break;
                case 0xDA: Push(_x); break;
                case 0xFA: _x = Flags(Pull()); break;
                case 0x5A: Push(_y); break;
                case 0x7A: _y = Flags(Pull()); break;
                case 0x08: Push(Status()); break;
                case 0x28: SetStatus(Pull()); break;

                // The index registers with memory.
                case 0xA2: _x = Flags(Byte()); break;
                case 0xA6: _x = Flags(Read(Byte())); break;
                case 0xB6: _x = Flags(Read((Byte() + _y) & 0xFF)); break;
                case 0xAE: _x = Flags(Read(Word())); break;
                case 0xBE: _x = Flags(Read(Word() + _y)); break;
                case 0xA0: _y = Flags(Byte()); break;
                case 0xA4: _y = Flags(Read(Byte())); break;
                case 0xB4: _y = Flags(Read((Byte() + _x) & 0xFF)); break;
                case 0xAC: _y = Flags(Read(Word())); break;
                case 0xBC: _y = Flags(Read(Word() + _x)); break;
                case 0x86: Write(Byte(), _x); break;
                case 0x96: Write((Byte() + _y) & 0xFF, _x); break;
                case 0x8E: Write(Word(), _x); break;
                case 0x84: Write(Byte(), _y); break;
                case 0x94: Write((Byte() + _x) & 0xFF, _y); break;
                case 0x8C: Write(Word(), _y); break;
                case 0x64: Write(Byte(), 0); break;
                case 0x74: Write((Byte() + _x) & 0xFF, 0); break;
                case 0x9C: Write(Word(), 0); break;
                case 0x9E: Write(Word() + _x, 0); break;
                case 0xE0: Compare(_x, Byte()); break;
                case 0xE4: Compare(_x, Read(Byte())); break;
                case 0xEC: Compare(_x, Read(Word())); break;
                case 0xC0: Compare(_y, Byte()); break;
                case 0xC4: Compare(_y, Read(Byte())); break;
                case 0xCC: Compare(_y, Read(Word())); break;

                // Single bits.
                case 0x89: _zero = (A & Byte()) == 0; break;
                case 0x24: Bits(Read(Byte())); break;
                case 0x34: Bits(Read((Byte() + _x) & 0xFF)); break;
                case 0x2C: Bits(Read(Word())); break;
                case 0x3C: Bits(Read(Word() + _x)); break;
                case 0x04: TestAndChange(Byte(), set: true); break;
                case 0x0C: TestAndChange(Word(), set: true); break;
                case 0x14: TestAndChange(Byte(), set: false); break;
                case 0x1C: TestAndChange(Word(), set: false); break;

                default:
                    if ((code & 0x0F) == 0x07)
                    {
                        var place = Byte();
                        var bit = 1 << ((code >> 4) & 7);
                        Write(place, code >= 0x80 ? Read(place) | bit : Read(place) & ~bit);
                    }
                    else if ((code & 0x0F) == 0x0F)
                    {
                        var isSet = (Read(Byte()) >> ((code >> 4) & 7) & 1) != 0;
                        Branch(isSet == code >= 0x80);
                    }
                    else if ((code & 3) == 1 || (code & 0x1F) == 0x12)
                    {
                        Accumulate(code >> 5, (code & 0x1F) switch
                        {
                            0x01 => Zero16(Byte() + _x),
                            0x05 => Byte(),
                            0x09 => next++,
                            0x0D => Word(),
                            0x11 => Zero16(Byte()) + _y,
                            0x12 => Zero16(Byte()),
                            0x15 => (Byte() + _x) & 0xFF,
                            0x19 => Word() + _y,
                            _ => Word() + _x,
                        });
                    }
                    else if ((code & 7) == 6 || code is 0x0A or 0x2A or 0x4A or 0x6A)
                    {
                        // 0A, 2A, 4A and 6A shift the accumulator; the rest, and the counting up and down, work on memory.
                        int? place = (code & 0x1F) switch
                        {
                            0x06 => Byte(),
                            0x0E => Word(),
                            0x16 => (Byte() + _x) & 0xFF,
                            0x1E => Word() + _x,
                            _ => null,
                        };
                        var value = Change(code >> 5, place is { } from ? Read(from) : A);
                        if (place is { } to)
                        {
                            Write(to, value);
                        }
                        else
                        {
                            A = value;
                        }
                    }
                    else
                    {
                        return false;
                    }

                    break;
            }

            at = next;

            void Branch(bool taken)
            {
                var distance = (sbyte)Byte();
                if (taken)
                {
                    next = (ushort)(next + distance);
                }
            }
        }

        return false;
    }

    private byte Read(int address) => _space[address & 0xFFFF];

    private int Word16(int address) => Read(address) | (Read(address + 1) << 8);

    private int Zero16(int address) => Read(address & 0xFF) | (Read((address + 1) & 0xFF) << 8);

    private void Write(int address, int value)
    {
        if ((address & 0xFFFF) < MemorySize)
        {
            _space[address & 0xFFFF] = (byte)value;
        }
    }

    private void Push(int value) => _space[0x100 + _stack--] = (byte)value;

    private byte Pull() => _space[0x100 + ++_stack];

    private byte Flags(int value)
    {
        _negative = (value & 0x80) != 0;
        _zero = (value & 0xFF) == 0;
        return (byte)value;
    }

    private void Compare(int register, int value)
    {
        _carry = register >= value;
        Flags(register - value);
    }

    private void Bits(int value)
    {
        _zero = (A & value) == 0;
        _negative = (value & 0x80) != 0;
        _overflow = (value & 0x40) != 0;
    }

    private void TestAndChange(int address, bool set)
    {
        var value = Read(address);
        _zero = (A & value) == 0;
        Write(address, set ? value | A : value & ~A);
    }

    private int Status() => (_negative ? 0x80 : 0) | (_overflow ? 0x40 : 0) | 0x30 | (_decimal ? 8 : 0) | (_interrupts ? 4 : 0) | (_zero ? 2 : 0) | (_carry ? 1 : 0);

    private void SetStatus(int value) =>
        (_negative, _overflow, _decimal, _interrupts, _zero, _carry) = ((value & 0x80) != 0, (value & 0x40) != 0, (value & 8) != 0, (value & 4) != 0, (value & 2) != 0, (value & 1) != 0);

    /// <summary>The eight things that are done with the accumulator and a value.</summary>
    private void Accumulate(int what, int address)
    {
        switch (what)
        {
            case 0: A = Flags(A | Read(address)); break;
            case 1: A = Flags(A & Read(address)); break;
            case 2: A = Flags(A ^ Read(address)); break;
            case 3: Add(Read(address)); break;
            case 4: Write(address, A); break;
            case 5: A = Flags(Read(address)); break;
            case 6: Compare(A, Read(address)); break;
            default: Subtract(Read(address)); break;
        }
    }

    private void Add(int value)
    {
        var carry = _carry ? 1 : 0;
        var sum = A + value + carry;
        _overflow = (~(A ^ value) & (A ^ sum) & 0x80) != 0;
        if (_decimal)
        {
            var low = (A & 15) + (value & 15) + carry;
            var high = (A >> 4) + (value >> 4) + (low > 9 ? 1 : 0);
            sum = ((high > 9 ? high + 6 : high) << 4) | ((low > 9 ? low + 6 : low) & 15);
        }

        _carry = sum > 0xFF;
        A = Flags(sum);
    }

    private void Subtract(int value)
    {
        var borrow = _carry ? 0 : 1;
        var difference = A - value - borrow;
        _overflow = ((A ^ value) & (A ^ difference) & 0x80) != 0;
        _carry = difference >= 0;
        if (_decimal)
        {
            var low = (A & 15) - (value & 15) - borrow;
            var high = (A >> 4) - (value >> 4) - (low < 0 ? 1 : 0);
            difference = ((high < 0 ? high - 6 : high) << 4) | ((low < 0 ? low - 6 : low) & 15);
        }

        A = Flags(difference);
    }

    /// <summary>The shifts, and counting up and down.</summary>
    private byte Change(int what, int value)
    {
        var carry = _carry ? 1 : 0;
        switch (what)
        {
            case 0: _carry = (value & 0x80) != 0; return Flags(value << 1);
            case 1: _carry = (value & 0x80) != 0; return Flags((value << 1) | carry);
            case 2: _carry = (value & 1) != 0; return Flags(value >> 1);
            case 3: _carry = (value & 1) != 0; return Flags((value >> 1) | (carry << 7));
            case 6: return Flags(value - 1);
            default: return Flags(value + 1);
        }
    }
}
