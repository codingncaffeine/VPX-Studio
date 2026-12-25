using VpxStudio.Core.Controls;

namespace VpxStudio.Tests.Shared;

/// <summary>A made-up gamepad, and one with nothing but numbered buttons.</summary>
public static class StandInPad
{
    public const string Id = "SDLJoy_0300aaaa00000000bbbb000000000000_1";
    public const string PlainId = "SDLJoy_0300cccc00000000dddd000000000000_1";

    public static Controller Gamepad(string name = "Sample Pad", string id = Id, int count = 1) => new(id, name, count,
    [
        new(0, "A", "south"), new(1, "B", "east"), new(2, "X", "west"), new(3, "Y", "north"), new(4, "Left shoulder", "leftshoulder"), new(5, "Right shoulder", "rightshoulder"),
        new(6, "Back", "back"), new(7, "Start", "start"),
        new(0x100, "D-pad left", "dpleft"), new(0x101, "D-pad right", "dpright"), new(0x102, "D-pad up", "dpup"), new(0x103, "D-pad down", "dpdown"),
        new(0x200, "Left stick", "leftx"), new(0x201, "Left stick", "lefty"), new(0x202, "Left trigger", "lefttrigger"),
        new(0x203, "Right stick", "rightx"), new(0x204, "Right stick", "righty"), new(0x205, "Right trigger", "righttrigger"),
    ]);

    public static Controller Plain() => new(PlainId, "Sample Buttons", 1, [new(0, "Button 1"), new(1, "Button 2"), new(0x200, "Axis 1")]);
}

/// <summary>Controllers a test plugs in and presses.</summary>
public sealed class StandInControllers : IControllerSource
{
    public event Action<IReadOnlyList<Controller>>? Changed;
    public event Action<ControllerInput>? Input;

    public List<Controller> Plugged { get; } = [];
    public bool Started { get; private set; }
    public bool Disposed { get; private set; }

    public void Start()
    {
        Started = true;
        Tell();
    }

    public void Plug(params Controller[] controllers)
    {
        Plugged.Clear();
        Plugged.AddRange(controllers);
        Tell();
    }

    public void Move(string controller, int number, float value) => Input?.Invoke(new ControllerInput(controller, number, value));

    public void Press(string controller, int number)
    {
        Move(controller, number, 1);
        Move(controller, number, 0);
    }

    public void Dispose() => Disposed = true;

    private void Tell() => Changed?.Invoke([.. Plugged]);
}
