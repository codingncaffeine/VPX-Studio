namespace VpxStudio.Core.Controls;

/// <summary>What a controller can do in a menu.</summary>
public enum MenuAction
{
    Left,
    Right,
    PageLeft,
    PageRight,
    Accept,
    Back,
    More,
}

/// <summary>An action that begins or ends: a button held down is one press.</summary>
public sealed record MenuPress(MenuAction Action, bool Down);

/// <summary>
/// Turns what happens on the controllers into menu actions. On a gamepad the usual buttons do the usual things, and the triggers
/// go left and right like the flippers they are in a game. Any other controller uses the buttons it has in Visual Pinball.
/// </summary>
public sealed class MenuInput(ControlSettings? settings)
{
    private const float Pressed = 0.55f, Released = 0.35f;

    private static readonly Dictionary<string, MenuAction> Roles = new(StringComparer.Ordinal)
    {
        ["dpleft"] = MenuAction.Left, ["dpright"] = MenuAction.Right, ["lefttrigger"] = MenuAction.Left, ["righttrigger"] = MenuAction.Right,
        ["leftshoulder"] = MenuAction.PageLeft, ["rightshoulder"] = MenuAction.PageRight,
        ["south"] = MenuAction.Accept, ["start"] = MenuAction.Accept, ["east"] = MenuAction.Back, ["back"] = MenuAction.Back, ["north"] = MenuAction.More,
    };

    private static readonly (string Id, MenuAction Action)[] InGame =
    [
        ("LeftFlipper", MenuAction.Left), ("RightFlipper", MenuAction.Right), ("LeftMagna", MenuAction.PageLeft), ("RightMagna", MenuAction.PageRight),
        ("Start", MenuAction.Accept), ("LaunchBall", MenuAction.Accept), ("ExitGame", MenuAction.Back), ("Credit1", MenuAction.More),
    ];

    private readonly HashSet<(string Device, int Number, MenuAction Action)> _held = [];
    private IReadOnlyList<Controller> _controllers = [];

    /// <summary>The controllers changed: what was held on them is forgotten.</summary>
    public void SetControllers(IReadOnlyList<Controller> controllers)
    {
        _controllers = controllers;
        _held.Clear();
    }

    /// <summary>What an input means, or nothing when it begins and ends no press.</summary>
    public IReadOnlyList<MenuPress> Take(ControllerInput input)
    {
        if (_controllers.FirstOrDefault(one => one.Id == input.Controller) is not { } controller)
        {
            return [];
        }

        var element = controller.Elements.FirstOrDefault(one => one.Number == input.Number);
        var presses = new List<MenuPress>();
        if (element?.Role == "leftx")
        {
            Note(MenuAction.Left, -input.Value);
            Note(MenuAction.Right, input.Value);
        }
        else if (element?.Role is { } role)
        {
            if (Roles.TryGetValue(role, out var action))
            {
                Note(action, input.Value);
            }
        }
        else
        {
            foreach (var (id, action) in InGame)
            {
                foreach (var binding in settings?.Bindings(id) ?? [])
                {
                    if (binding.Parts is [var part] && part.Device == input.Controller && part.Number == input.Number)
                    {
                        Note(action, part.Below ? -input.Value : input.Value);
                    }
                }
            }
        }

        return presses;

        void Note(MenuAction action, float value)
        {
            var key = (input.Controller, input.Number, action);
            if (value >= Pressed ? _held.Add(key) : value <= Released && _held.Remove(key))
            {
                presses.Add(new MenuPress(action, value >= Pressed));
            }
        }
    }
}
