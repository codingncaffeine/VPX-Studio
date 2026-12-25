namespace VpxStudio.Core.Controls;

/// <summary>Which list an action is shown in.</summary>
public enum ControlGroup
{
    /// <summary>On the picture of the machine.</summary>
    Machine,
    Playing,
    CoinDoor,
    VisualPinball,
}

/// <summary>Something a button can do while a table is played.</summary>
/// <param name="Id">Its name in Visual Pinball's settings.</param>
/// <param name="Name">What the player calls it.</param>
/// <param name="Explanation">What it does.</param>
/// <param name="Default">What sets it off when the settings say nothing.</param>
/// <param name="Group">The list it is shown in.</param>
public sealed record ControlAction(string Id, string Name, string Explanation, string Default, ControlGroup Group)
{
    /// <summary>
    /// The flippers' second stage. A few tables have a button with two stages, where pressing it all the way also
    /// moves the upper flippers. The same key does both unless the player sets them apart, and so does a button.
    /// </summary>
    public static string? SecondStageOf(string id) => id switch
    {
        "LeftFlipper" => "LeftStagedFlipper",
        "RightFlipper" => "RightStagedFlipper",
        _ => null,
    };

    /// <summary>The actions a player may want on a controller, in the order they are shown.</summary>
    public static IReadOnlyList<ControlAction> All { get; } =
    [
        new("LeftFlipper", "Left flipper", "Moves the left flippers.", Key(225), ControlGroup.Machine),
        new("RightFlipper", "Right flipper", "Moves the right flippers.", Key(229), ControlGroup.Machine),
        new("LaunchBall", "Plunger", "Pulls the plunger back while you hold it, or presses the launch button on tables that have one.", Key(40), ControlGroup.Machine),
        new("Start", "Start", "Starts a game, and adds a player before the first ball is over.", Key(30), ControlGroup.Machine),
        new("Credit1", "Coin", "Drops a coin into the first slot.", Key(34), ControlGroup.Machine),
        new("LeftNudge", "Nudge left", "Bumps the machine from the left.", Key(29), ControlGroup.Machine),
        new("CenterNudge", "Nudge forward", "Bumps the machine from the front.", Key(44), ControlGroup.Machine),
        new("RightNudge", "Nudge right", "Bumps the machine from the right.", Key(56), ControlGroup.Machine),
        new("LeftMagna", "Left second button", "The extra button beside the left flipper button. Only some tables use it.", Key(224), ControlGroup.Machine),
        new("RightMagna", "Right second button", "The extra button beside the right flipper button. Only some tables use it.", Key(228), ControlGroup.Machine),

        new("ExtraBall", "Extra ball", "Buys an extra ball on tables that offer one.", Key(31), ControlGroup.Playing),
        new("Lockbar", "Lockbar button", "The button on the bar at the front of newer machines.", Key(226), ControlGroup.Playing),
        new("LeftStagedFlipper", "Left flipper, second stage", "Moves the upper left flipper on tables that use a two-stage button.", Key(225), ControlGroup.Playing),
        new("RightStagedFlipper", "Right flipper, second stage", "Moves the upper right flipper on tables that use a two-stage button.", Key(229), ControlGroup.Playing),
        new("Tilt", "Tilt", "Tilts the machine, as if it had been bumped too hard.", Key(23), ControlGroup.Playing),

        new("Credit2", "Coin, second slot", "Drops a coin into the second slot.", Key(33), ControlGroup.CoinDoor),
        new("Credit3", "Coin, third slot", "Drops a coin into the third slot.", Key(32), ControlGroup.CoinDoor),
        new("Credit4", "Coin, fourth slot", "Drops a coin into the fourth slot.", Key(35), ControlGroup.CoinDoor),
        new("CoinDoor", "Coin door", "Opens and closes the coin door.", Key(77), ControlGroup.CoinDoor),
        new("Service1", "Service button 1", "On most machines from the 1990s on: goes back in the machine's menu.", Key(36), ControlGroup.CoinDoor),
        new("Service2", "Service button 2", "On most machines from the 1990s on: moves down in the menu, and turns the volume down outside it.", Key(37), ControlGroup.CoinDoor),
        new("Service3", "Service button 3", "On most machines from the 1990s on: moves up in the menu, and turns the volume up outside it.", Key(38), ControlGroup.CoinDoor),
        new("Service4", "Service button 4", "On most machines from the 1990s on: opens the menu and selects.", Key(39), ControlGroup.CoinDoor),
        new("SlamTilt", "Slam tilt", "The switch that ends every game when the coin door is kicked.", Key(74), ControlGroup.CoinDoor),

        new("InGameUI", "Visual Pinball's menu", "Opens Visual Pinball's own menu over the table.", Key(69), ControlGroup.VisualPinball),
        new("Pause", "Pause", "Stops the game and starts it again.", Key(19), ControlGroup.VisualPinball),
        new("ExitGame", "Leave the table", "Closes the table.", Key(41), ControlGroup.VisualPinball),
        new("VolumeUp", "Volume up", "Turns Visual Pinball's volume up.", Key(46), ControlGroup.VisualPinball),
        new("VolumeDown", "Volume down", "Turns Visual Pinball's volume down.", Key(45), ControlGroup.VisualPinball),
        new("ShowRules", "Show the rules", "Shows the table's rules, when it has any.", "", ControlGroup.VisualPinball),
        new("Reset", "Restart the machine", "Turns the machine off and on again.", Key(60), ControlGroup.VisualPinball),
        new("UIPrev", "Menu: up", "Moves up in Visual Pinball's own menu.", "", ControlGroup.VisualPinball),
        new("UINext", "Menu: down", "Moves down in Visual Pinball's own menu.", "", ControlGroup.VisualPinball),
        new("UIDecrease", "Menu: left", "Lowers a value in Visual Pinball's own menu.", "", ControlGroup.VisualPinball),
        new("UIIncrease", "Menu: right", "Raises a value in Visual Pinball's own menu.", "", ControlGroup.VisualPinball),
    ];

    public static ControlAction? Find(string id) => All.FirstOrDefault(action => action.Id == id);

    private static string Key(int number) => new ControlPart(ControlPart.Keyboard, number).ToString();
}
