using System.Globalization;

namespace VpxStudio.Core.Controls;

/// <summary>
/// One button, key or direction of a stick, the way Visual Pinball numbers it. A controller's buttons count from 0,
/// its hats from 256 with four directions each, and its axes from 512. An axis counts as pressed past a threshold.
/// </summary>
/// <param name="Device">The device's name in the settings file: "Key" for the keyboard.</param>
/// <param name="Number">The key, button, hat direction or axis.</param>
/// <param name="Threshold">For an axis, from -1 to 1: where it starts to count as pressed.</param>
/// <param name="Below">For an axis: true when it is pressed below the threshold, not above it.</param>
public sealed record ControlPart(string Device, int Number, float Threshold = 0, bool Below = false)
{
    public const string Keyboard = "Key";
    public const int FirstHat = 0x100, FirstAxis = 0x200;

    public bool IsKey => Device == Keyboard;
    public bool IsAxis => !IsKey && Number >= FirstAxis;

    /// <summary>The same button, key or half of an axis, wherever the threshold is.</summary>
    public bool IsSameInput(ControlPart other) => Device == other.Device && Number == other.Number && (!IsAxis || Below == other.Below);

    public override string ToString() => Threshold != 0 || Below
        ? string.Create(CultureInfo.InvariantCulture, $"{Device};{Number};{(Below ? 'x' : 'o')};{Threshold:F6}")
        : string.Create(CultureInfo.InvariantCulture, $"{Device};{Number}");

    public static ControlPart? Parse(string text)
    {
        var fields = text.Split(';', StringSplitOptions.TrimEntries);
        if (fields.Length is not (2 or 4) || fields[0].Length == 0 || !int.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number > 0xFFFF)
        {
            return null;
        }

        if (fields.Length == 2)
        {
            return new ControlPart(fields[0], number);
        }

        return fields[2] is "x" or "o" && float.TryParse(fields[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var threshold)
            ? new ControlPart(fields[0], number, threshold, fields[2] == "x") : null;
    }
}

/// <summary>What sets an action off: a button, or several that have to be held together.</summary>
public sealed record ControlBinding(IReadOnlyList<ControlPart> Parts)
{
    public ControlBinding(ControlPart part)
        : this([part])
    {
    }

    public bool Uses(string device) => Parts.Any(part => part.Device == device);
    public bool Equals(ControlBinding? other) => other is not null && Parts.SequenceEqual(other.Parts);
    public override int GetHashCode() => Parts.Aggregate(0, (hash, part) => HashCode.Combine(hash, part));
    public override string ToString() => string.Join(" & ", Parts);

    /// <summary>Reads everything that sets an action off. Null when there is something in it this program does not know, which is then left alone.</summary>
    public static IReadOnlyList<ControlBinding>? ParseAll(string text)
    {
        var all = new List<ControlBinding>();
        foreach (var one in text.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = one.Split('&', StringSplitOptions.TrimEntries).Select(ControlPart.Parse).ToList();
            if (parts.Contains(null))
            {
                return null;
            }

            all.Add(new ControlBinding(parts!));
        }

        return all;
    }

    public static string Format(IEnumerable<ControlBinding> bindings) => string.Join(" | ", bindings);
}
