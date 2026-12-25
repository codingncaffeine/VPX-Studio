using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using VpxStudio.Core.Firmware;

namespace VpxStudio.Core.Controls;

/// <summary>A controller the settings know, whether or not it is plugged in.</summary>
public sealed record KnownController(string Id, string Name, IReadOnlyList<ControllerElement> Elements);

/// <summary>
/// The controls in Visual Pinball's own settings file: which keys and buttons do what. Only the lines that change are
/// written; everything else in the file, and every control this program does not show, stays as it is.
/// </summary>
public sealed partial class ControlSettings
{
    private const string Section = "[Input]";
    private const float SecondStage = 0.3f;

    private readonly string _path;
    private readonly Dictionary<string, string> _loaded;
    private readonly Dictionary<string, string> _values;

    private ControlSettings(string path, Dictionary<string, string> values)
    {
        _path = path;
        _loaded = values;
        _values = new Dictionary<string, string>(values, values.Comparer);
    }

    public static ControlSettings Load(string path) => new(path, Read(ReadLines(path).Lines));

    /// <summary>What sets an action off now, whether the settings say so or it is Visual Pinball's default.</summary>
    public IReadOnlyList<ControlBinding> Bindings(string action) =>
        ControlBinding.ParseAll(Mapping(action)) ?? [];

    /// <summary>False when the settings hold something for this action that this program does not understand, and so must not touch.</summary>
    public bool CanChange(string action) => ControlBinding.ParseAll(Mapping(action)) is not null;

    public bool HasChanges => Changed().Any();

    /// <summary>The controllers the settings mention, by the names they were last known by.</summary>
    public IReadOnlyList<KnownController> KnownControllers()
    {
        var used = ControlAction.All.SelectMany(action => Bindings(action.Id)).SelectMany(binding => binding.Parts).Select(part => part.Device)
            .Concat(Sensors("Plunger").Concat(Sensors("Nudge")).SelectMany(sensor => sensor.Values).Where(value => value.Contains(';', StringComparison.Ordinal)).Select(DeviceOf));
        return used.Where(id => id is not (ControlPart.Keyboard or "Mouse")).Distinct(StringComparer.Ordinal)
            .Select(id => new KnownController(id, NumberAtEnd().Replace(Value($"Device.{id}.Name"), "") is { Length: > 0 } name ? name : "A controller", ElementsOf(id))).ToList();
    }

    /// <summary>Lets a button do something, beside whatever does it already.</summary>
    public void Add(string action, ControlPart part)
    {
        AddOne(action, part);
        if (ControlAction.SecondStageOf(action) is { } second)
        {
            // A trigger moves the upper flippers when it is pulled further. A button has no further.
            AddOne(second, part is { IsAxis: true, Below: false, Threshold: < 0 } ? part with { Threshold = SecondStage } : part);
        }
    }

    public void Remove(string action, ControlBinding binding)
    {
        RemoveWhere(action, one => one.Equals(binding));
        if (ControlAction.SecondStageOf(action) is { } second && binding.Parts is [var part])
        {
            RemoveWhere(second, one => one.Parts is [var other] && other.IsSameInput(part));
        }
    }

    /// <summary>The axis that is a controller's plunger, or null.</summary>
    public int? PlungerAxis(string controller) =>
        Sensors("Plunger").Select(sensor => AxisOf(sensor, "Position", controller)).FirstOrDefault(axis => axis is not null);

    /// <summary>Makes an axis of a controller the plunger: pulled down, it pulls the plunger back as far. Null takes that away.</summary>
    public void SetPlungerAxis(string controller, int? axis)
    {
        var sensors = Sensors("Plunger");
        sensors.RemoveAll(sensor => AxisOf(sensor, "Position", controller) is not null);
        if (axis is { } number)
        {
            sensors.Add(new() { ["Position"] = Sensor(controller, number) });
        }

        SetSensors("Plunger", sensors);
    }

    /// <summary>The two axes that nudge the machine, or null.</summary>
    public (int Side, int Front)? NudgeAxes(string controller) =>
        Sensors("Nudge").Select(sensor => AxisOf(sensor, "X", controller) is { } side && AxisOf(sensor, "Y", controller) is { } front ? ((int, int)?)(side, front) : null)
            .FirstOrDefault(axes => axes is not null);

    public void SetNudgeAxes(string controller, (int Side, int Front)? axes)
    {
        var sensors = Sensors("Nudge");
        sensors.RemoveAll(sensor => AxisOf(sensor, "X", controller) is not null || AxisOf(sensor, "Y", controller) is not null);
        if (axes is var (side, front))
        {
            sensors.Add(new() { ["Type"] = "0", ["X"] = Sensor(controller, side), ["Y"] = Sensor(controller, front) });
        }

        SetSensors("Nudge", sensors);
    }

    /// <summary>True when a controller has the parts of a gamepad, so that the usual layout can be offered for it.</summary>
    public static bool HasUsualLayout(Controller controller) => Usual.All(one => controller.ByRole(one.Role) is not null);

    private static readonly (string Action, string Role)[] Usual =
    [
        ("LeftFlipper", "lefttrigger"), ("RightFlipper", "righttrigger"), ("LeftMagna", "leftshoulder"), ("RightMagna", "rightshoulder"),
        ("LaunchBall", "south"), ("Start", "east"), ("Credit1", "north"), ("InGameUI", "back"),
        ("Service1", "dpleft"), ("Service2", "dpdown"), ("Service3", "dpup"), ("Service4", "dpright"),
        ("UIDecrease", "dpleft"), ("UINext", "dpdown"), ("UIPrev", "dpup"), ("UIIncrease", "dpright"),
    ];

    /// <summary>
    /// Fills in a gamepad the way Visual Pinball itself lays one out: the triggers flip, the right stick is the plunger, the
    /// left one nudges. What the player has put on this controller already stays.
    /// </summary>
    public void AddUsualLayout(Controller controller)
    {
        foreach (var (action, role) in Usual)
        {
            if (CanChange(action) && !Bindings(action).Any(binding => binding.Uses(controller.Id)) && controller.ByRole(role) is { } element)
            {
                Add(action, new ControlPart(controller.Id, element.Number, element.IsTrigger ? -SecondStage : 0));
            }
        }

        if (PlungerAxis(controller.Id) is null && controller.ByRole("righty") is { } plunger)
        {
            SetPlungerAxis(controller.Id, plunger.Number);
        }

        if (NudgeAxes(controller.Id) is null && controller.ByRole("leftx") is { } side && controller.ByRole("lefty") is { } front)
        {
            SetNudgeAxes(controller.Id, (side.Number, front.Number));
        }
    }

    /// <summary>Takes everything off a controller. The keyboard stays as it is.</summary>
    public void Clear(string controller)
    {
        foreach (var action in ControlAction.All.Where(action => CanChange(action.Id)))
        {
            RemoveWhere(action.Id, binding => binding.Uses(controller));
        }

        SetPlungerAxis(controller, null);
        SetNudgeAxes(controller, null);
    }

    public void Undo()
    {
        _values.Clear();
        foreach (var (key, value) in _loaded)
        {
            _values[key] = value;
        }
    }

    /// <summary>
    /// Writes the changes, after a copy of the file as it was. Throws <see cref="InvalidOperationException"/>, with words for
    /// the player, when the same settings were changed by something else in the meantime.
    /// </summary>
    /// <param name="connected">The controllers that are plugged in, whose names go into the settings.</param>
    /// <param name="now">The time, for the name of the copy.</param>
    public void Save(IEnumerable<Controller> connected, DateTimeOffset now)
    {
        var changed = Changed().ToList();
        if (changed.Count == 0)
        {
            return;
        }

        var (lines, ending, mark) = ReadLines(_path);
        var current = Read(lines);
        if (changed.Any(key => ValueIn(current, key) != ValueIn(_loaded, key)))
        {
            throw new InvalidOperationException("Visual Pinball's controls were changed in the meantime, so nothing was saved. Close this window and open it again.");
        }

        var write = changed.ToDictionary(key => key, Value, StringComparer.OrdinalIgnoreCase);
        var used = KnownControllers().Select(known => known.Id).ToHashSet(StringComparer.Ordinal);
        var devices = ValueIn(current, "Devices").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        if (devices.Count == 0)
        {
            devices.Add(ControlPart.Keyboard);
        }

        foreach (var controller in connected.Where(controller => used.Contains(controller.Id)))
        {
            if (!devices.Contains(controller.Id))
            {
                devices.Add(controller.Id);
            }

            write[$"Device.{controller.Id}.Name"] = controller.SettingsName;
            write[$"Device.{controller.Id}.Type"] = "2";

            // Visual Pinball offers to lay out a gamepad it has not seen, which would replace what was chosen here.
            if (HasUsualLayout(controller))
            {
                write[$"Device.{controller.Id}.NoAutoLayout"] = "1";
            }

            var index = 0;
            foreach (var element in controller.Elements.OrderBy(element => element.Number))
            {
                write[$"Device.{controller.Id}.Element{index++.ToString(CultureInfo.InvariantCulture)}"] = string.Create(CultureInfo.InvariantCulture, $"{element.Number};{(element.IsAxis ? 'A' : 'B')};{element.SettingsName}");
            }

            while (ValueIn(current, $"Device.{controller.Id}.Element{index.ToString(CultureInfo.InvariantCulture)}").Length > 0)
            {
                write[$"Device.{controller.Id}.Element{index++.ToString(CultureInfo.InvariantCulture)}"] = "";
            }
        }

        write["Devices"] = string.Join(';', devices);
        var folder = Path.Combine(Path.GetDirectoryName(_path)!, "before-changes");
        Directory.CreateDirectory(folder);
        File.Copy(_path, Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(_path)} {now.ToString("yyyy-MM-dd HH.mm.ss", CultureInfo.InvariantCulture)}.ini"), overwrite: true);
        MachineSettings.Replace(_path, part => File.WriteAllText(part, string.Join(ending, Written(lines, write)), new UTF8Encoding(mark)));

        _loaded.Clear();
        foreach (var (key, value) in Read(ReadLines(_path).Lines))
        {
            _loaded[key] = value;
        }

        Undo();
    }

    private void AddOne(string action, ControlPart part)
    {
        if (CanChange(action) && !Bindings(action).Any(binding => binding.Parts is [var one] && one.IsSameInput(part)))
        {
            // An empty line means the default keys, so those are written out as soon as something joins them.
            SetBindings(action, [.. Bindings(action), new ControlBinding(part)]);
        }
    }

    private void RemoveWhere(string action, Predicate<ControlBinding> unwanted)
    {
        var left = Bindings(action).Where(binding => !unwanted(binding)).ToList();
        if (CanChange(action) && left.Count < Bindings(action).Count)
        {
            SetBindings(action, left);
        }
    }

    private void SetBindings(string action, IReadOnlyList<ControlBinding> bindings)
    {
        var text = ControlBinding.Format(bindings);
        _values["Mapping." + action] = text == ControlAction.Find(action)?.Default ? "" : text;
    }

    private string Mapping(string action) => Value("Mapping." + action) is { Length: > 0 } own ? own : ControlAction.Find(action)?.Default ?? "";

    private string Value(string key) => ValueIn(_values, key);

    private static string ValueIn(Dictionary<string, string> values, string key) => values.TryGetValue(key, out var value) ? value : "";

    private IEnumerable<string> Changed() => _values.Keys.Union(_loaded.Keys, _values.Comparer).Where(key => ValueIn(_values, key) != ValueIn(_loaded, key));

    private List<ControllerElement> ElementsOf(string id)
    {
        var elements = new List<ControllerElement>();
        for (var index = 0; Value($"Device.{id}.Element{index.ToString(CultureInfo.InvariantCulture)}") is { Length: > 0 } text; index++)
        {
            if (text.Split(';', 3) is [var number, _, var name] && int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
            {
                elements.Add(ControllerElement.FromSettings(parsed, name.Trim()));
            }
        }

        return elements;
    }

    // A sensor is an axis that moves the plunger or the machine as far as it is moved itself. They are numbered from 0,
    // with a count of their own, and each has a few lines.
    private List<Dictionary<string, string>> Sensors(string kind)
    {
        _ = int.TryParse(Value(kind + "SensorCount"), NumberStyles.None, CultureInfo.InvariantCulture, out var count);
        return Enumerable.Range(0, Math.Min(count, 100)).Select(index =>
        {
            var start = $"Mapping.{kind}{index.ToString(CultureInfo.InvariantCulture)}.";
            return _values.Where(pair => pair.Key.StartsWith(start, StringComparison.OrdinalIgnoreCase) && pair.Value.Length > 0).ToDictionary(pair => pair.Key[start.Length..], pair => pair.Value, StringComparer.OrdinalIgnoreCase);
        }).ToList();
    }

    private void SetSensors(string kind, List<Dictionary<string, string>> sensors)
    {
        if (sensors.Count == 0 && Sensors(kind).Count == 0)
        {
            return;
        }

        foreach (var key in _values.Keys.Where(key => key.StartsWith($"Mapping.{kind}", StringComparison.OrdinalIgnoreCase) && key.Length > 8 + kind.Length && char.IsAsciiDigit(key[8 + kind.Length])).ToList())
        {
            _values[key] = "";
        }

        for (var index = 0; index < sensors.Count; index++)
        {
            foreach (var (name, value) in sensors[index])
            {
                _values[$"Mapping.{kind}{index.ToString(CultureInfo.InvariantCulture)}.{name}"] = value;
            }
        }

        _values[kind + "SensorCount"] = sensors.Count == 0 ? "" : sensors.Count.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The axis' position as it is: no dead zone, not scaled, not limited.</summary>
    private static string Sensor(string controller, int axis) => string.Create(CultureInfo.InvariantCulture, $"{controller};{axis};P;0.000000;1.000000;1.000000");

    private static string DeviceOf(string sensor) => sensor[..sensor.IndexOf(';', StringComparison.Ordinal)].Trim();

    private static int? AxisOf(Dictionary<string, string> sensor, string name, string controller) =>
        sensor.TryGetValue(name, out var text) && text.Split(';', StringSplitOptions.TrimEntries) is [var device, var number, ..] && device == controller
            && int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var axis) ? axis : null;

    private static (List<string> Lines, string Ending, bool Mark) ReadLines(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var mark = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble);
        var text = Encoding.UTF8.GetString(bytes, mark ? 3 : 0, bytes.Length - (mark ? 3 : 0));
        var ending = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        return ([.. text.Split(ending)], ending, mark);
    }

    private static Dictionary<string, string> Read(List<string> lines)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value, _) in Entries(lines))
        {
            values[key] = value;
        }

        return values;
    }

    private static IEnumerable<(string Key, string Value, int Line)> Entries(List<string> lines)
    {
        var inside = false;
        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index].Trim();
            if (line.StartsWith('['))
            {
                inside = line.Equals(Section, StringComparison.OrdinalIgnoreCase);
            }
            else if (inside && !line.StartsWith(';') && line.IndexOf('=', StringComparison.Ordinal) is > 0 and var equals)
            {
                yield return (line[..equals].Trim(), line[(equals + 1)..].Trim(), index);
            }
        }
    }

    private static List<string> Written(List<string> lines, Dictionary<string, string> write)
    {
        var result = new List<string>(lines);
        var left = new Dictionary<string, string>(write, StringComparer.OrdinalIgnoreCase);
        var last = -1;
        foreach (var (key, _, line) in Entries(lines))
        {
            last = line;
            if (left.Remove(key, out var value))
            {
                result[line] = $"{key} = {value}";
            }
        }

        // What the file has no line for goes under the section's last one.
        var added = left.Where(pair => pair.Value.Length > 0).Select(pair => $"{pair.Key} = {pair.Value}").ToList();
        if (added.Count > 0 && last < 0)
        {
            last = lines.FindIndex(line => line.Trim().Equals(Section, StringComparison.OrdinalIgnoreCase));
            if (last < 0)
            {
                added.Insert(0, Section);
                last = result.Count - 1;
            }
        }

        result.InsertRange(last + 1, added);
        return result;
    }

    [GeneratedRegex(@" #1$")]
    private static partial Regex NumberAtEnd();
}
