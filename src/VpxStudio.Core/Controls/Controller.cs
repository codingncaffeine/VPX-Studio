using System.Globalization;

namespace VpxStudio.Core.Controls;

/// <summary>A button, a hat's direction or an axis of a controller.</summary>
/// <param name="Number">Its number in Visual Pinball's settings.</param>
/// <param name="Name">What is printed on it, or a name with its number when that is not known.</param>
/// <param name="Role">What it is on a gamepad ("south", "leftx", "lefttrigger"…), or null when that is not known.</param>
public sealed record ControllerElement(int Number, string Name, string? Role = null)
{
    public bool IsAxis => Number >= ControlPart.FirstAxis;

    /// <summary>A trigger rests at the end of its way, a stick in the middle.</summary>
    public bool IsTrigger => Role is "lefttrigger" or "righttrigger";

    private static readonly (string Role, string Settings, string Name)[] Axes =
    [
        ("leftx", "Left Stick X", "Left stick"), ("lefty", "Left Stick Y", "Left stick"), ("rightx", "Right Stick X", "Right stick"), ("righty", "Right Stick Y", "Right stick"),
        ("lefttrigger", "Left Trigger", "Left trigger"), ("righttrigger", "Right Trigger", "Right trigger"),
    ];

    /// <summary>The name Visual Pinball gives it, which tells a stick's two axes apart.</summary>
    public string SettingsName => Axes.FirstOrDefault(axis => axis.Role == Role).Settings ?? Name;

    /// <summary>Reads such a name back. Visual Pinball uses little pictures from a font of its own for some buttons; those go by their number here.</summary>
    public static ControllerElement FromSettings(int number, string name)
    {
        var (role, _, plain) = number >= ControlPart.FirstAxis ? Axes.FirstOrDefault(axis => axis.Settings == name) : default;
        return new ControllerElement(number, plain ?? (name.Any(char.IsControl) || name.Any(letter => char.GetUnicodeCategory(letter) == UnicodeCategory.PrivateUse) ? Controller.Generic(number) : name), role);
    }
}

/// <summary>A controller that is plugged in.</summary>
/// <param name="Id">Its name in Visual Pinball's settings, the same each time it is plugged in.</param>
/// <param name="Name">The controller's own name.</param>
/// <param name="Count">1, or 2 for the second one with the same name.</param>
/// <param name="Elements">Everything on it that can be pressed or moved.</param>
public sealed record Controller(string Id, string Name, int Count, IReadOnlyList<ControllerElement> Elements)
{
    public string DisplayName => Count > 1 ? $"{Name} ({Count.ToString(CultureInfo.InvariantCulture)})" : Name;

    /// <summary>The name Visual Pinball gives it.</summary>
    public string SettingsName => $"{Name} #{Count.ToString(CultureInfo.InvariantCulture)}";

    public ControllerElement? ByRole(string role) => Elements.FirstOrDefault(element => element.Role == role);

    /// <summary>What a button or a direction of a stick is called on this controller.</summary>
    public string NameOf(ControlPart part) => NameOf(part, Elements.FirstOrDefault(element => element.Number == part.Number));

    /// <summary>The same for a controller that is not plugged in, whose names are only known if the settings kept them.</summary>
    public static string NameOf(ControlPart part, ControllerElement? element)
    {
        if (!part.IsAxis)
        {
            return element?.Name ?? Generic(part.Number);
        }

        return element switch
        {
            { IsTrigger: true } => element.Name,
            { Role: "leftx" or "rightx" } => $"{element.Name} {(part.Below ? "left" : "right")}",
            { Role: "lefty" or "righty" } => $"{element.Name} {(part.Below ? "up" : "down")}",
            _ => $"{element?.Name ?? Generic(part.Number)} {(part.Below ? "-" : "+")}",
        };
    }

    public static string Generic(int number)
    {
        var text = CultureInfo.InvariantCulture;
        if (number >= ControlPart.FirstAxis)
        {
            return "Axis " + (number - ControlPart.FirstAxis + 1).ToString(text);
        }

        if (number < ControlPart.FirstHat)
        {
            return "Button " + (number + 1).ToString(text);
        }

        var hat = number - ControlPart.FirstHat;
        var direction = (hat % 4) switch { 0 => "left", 1 => "right", 2 => "up", _ => "down" };
        return hat < 4 ? "D-pad " + direction : $"Hat {((hat / 4) + 1).ToString(text)} {direction}";
    }
}

/// <summary>A button pressed or let go (0 or 1), or an axis moved (-1 to 1).</summary>
public sealed record ControllerInput(string Controller, int Number, float Value);

/// <summary>
/// Waits for the player to press something, and says what it was. A stick or trigger counts once it has been moved a
/// good way from where it rested, so that one that drifts, or one that rests at an end, is not taken for a press.
/// </summary>
public sealed class PressCapture(IReadOnlyList<Controller> controllers)
{
    private const float Moved = 0.6f, TriggerPressed = -0.3f, StickPressed = 0.5f;
    private readonly Dictionary<(string, int), float> _rest = [];

    /// <summary>The state of things before the player was asked: what is held then does not count.</summary>
    public void SetRest(IEnumerable<ControllerInput> now)
    {
        foreach (var input in now)
        {
            _rest[(input.Controller, input.Number)] = input.Value;
        }
    }

    /// <summary>What was pressed, or null when this was not a press.</summary>
    public ControlPart? Take(ControllerInput input)
    {
        var key = (input.Controller, input.Number);
        if (input.Number < ControlPart.FirstAxis)
        {
            var held = _rest.TryGetValue(key, out var before) && before > 0;
            _rest[key] = input.Value;
            return input.Value > 0 && !held ? new ControlPart(input.Controller, input.Number) : null;
        }

        var element = controllers.FirstOrDefault(one => one.Id == input.Controller)?.Elements.FirstOrDefault(one => one.Number == input.Number);
        if (!_rest.TryGetValue(key, out var rest))
        {
            // Nothing is known of where it rests. Triggers rest at the low end; for anything else this is the first look.
            rest = element is { IsTrigger: true } ? -1 : Math.Abs(input.Value) < 0.9f ? 0 : input.Value;
            _rest[key] = rest;
        }

        if (Math.Abs(input.Value - rest) < Moved)
        {
            return null;
        }

        return rest switch
        {
            < -0.7f => new ControlPart(input.Controller, input.Number, TriggerPressed),
            > 0.7f => new ControlPart(input.Controller, input.Number, -TriggerPressed, Below: true),
            _ => input.Value > rest ? new ControlPart(input.Controller, input.Number, StickPressed) : new ControlPart(input.Controller, input.Number, -StickPressed, Below: true),
        };
    }
}
