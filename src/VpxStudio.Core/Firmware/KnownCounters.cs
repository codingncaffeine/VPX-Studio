using System.Text.Json;

namespace VpxStudio.Core.Firmware;

/// <summary>
/// The counters of a few machines whose maps leave them out and whose ROMs do not say where they are stored. They are
/// one after another, two decimal digits in each byte.
/// </summary>
internal static class KnownCounters
{
    private sealed record Machine(IReadOnlyList<string> Roms, uint Start, int Length, IReadOnlyDictionary<int, string> Names);

    private static readonly Lazy<IReadOnlyList<Machine>> Machines = new(() =>
    {
        using var file = typeof(KnownCounters).Assembly.GetManifestResourceStream("Counters.json")!;
        return JsonSerializer.Deserialize<List<Machine>>(file, JsonSerializerOptions.Web)!;
    });

    public static IReadOnlyList<MappedValue> Of(string rom) =>
        Machines.Value.FirstOrDefault(one => one.Roms.Contains(rom, StringComparer.OrdinalIgnoreCase)) is { } machine
            ? machine.Names.OrderBy(name => name.Key)
                .Select(name => new MappedValue("Audits", name.Value, ValueCoding.Decimal, [.. Enumerable.Range(0, machine.Length).Select(index => machine.Start + (uint)((name.Key * machine.Length) + index))]))
                .ToList()
            : [];
}
