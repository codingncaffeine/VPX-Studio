using System.Runtime.InteropServices;
using VpxStudio.Core.Controls;
using VpxStudio.Core.Settings;
using VpxStudio.Tests.Shared;

namespace VpxStudio.Core.Tests;

public sealed class ControlSettingsTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-test-").FullName;

    private const string Fresh = """
        [Player]
        ; Volume: how loud [Default: 100]
        Volume = 70

        [Input]
        ; Devices: List of known devices [Default: '']
        Devices = Key

        PlungerSensorCount = 
        NudgeSensorCount = 
        Device.Key.Type = 1
        Mapping.LeftFlipper = 
        Mapping.LeftStagedFlipper = 
        Mapping.Start = 
        Mapping.Custom1 = Key;12 & Key;13



        [PlayerVR]
        Mapping.Start = not this one

        """;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Write(string text)
    {
        var path = Path.Combine(_root, "VPinballX.ini");
        File.WriteAllText(path, text);
        return path;
    }

    private static string Line(string path, string key)
    {
        var lines = File.ReadAllLines(path);
        return lines.Skip(Array.IndexOf(lines, "[Input]")).First(line => line.StartsWith(key + " =", StringComparison.Ordinal))[(key.Length + 2)..].Trim();
    }

    [Theory]
    [InlineData("Key;225")]
    [InlineData("Key;226 & Key;30")]
    [InlineData("Key;225 | SDLJoy_ab_1;514;o;-0.300000 | SDLJoy_ab_1;513;x;-0.500000")]
    [InlineData("SDLJoy_ab_1;258 & SDLJoy_ab_1;3 | Key;4")]
    public void WhatVisualPinballWritesIsReadAndWrittenTheSame(string text) => Assert.Equal(text, ControlBinding.Format(ControlBinding.ParseAll(text)!));

    [Theory]
    [InlineData("Key")]
    [InlineData("Key;a")]
    [InlineData("Key;1;z;0.5")]
    [InlineData("Key;1 | something else")]
    [InlineData("Key;70000")]
    public void WhatIsNotUnderstoodIsLeftAlone(string text)
    {
        Assert.Null(ControlBinding.ParseAll(text));
        var path = Write($"[Input]\nMapping.Start = {text}\n");
        var settings = ControlSettings.Load(path);
        Assert.False(settings.CanChange("Start"));
        settings.Add("Start", new ControlPart(StandInPad.Id, 1));
        settings.Clear(StandInPad.Id);
        Assert.False(settings.HasChanges);
    }

    [Fact]
    public void AButtonJoinsTheKeyboardAndNothingElseInTheFileChanges()
    {
        var path = Write(Fresh);
        var settings = ControlSettings.Load(path);
        Assert.Equal(["Key;225"], settings.Bindings("LeftFlipper").Select(binding => binding.ToString()));
        Assert.False(settings.HasChanges);

        settings.Add("LeftFlipper", new ControlPart(StandInPad.Id, 4));
        settings.Add("LeftFlipper", new ControlPart(StandInPad.Id, 4));
        settings.Add("Pause", new ControlPart(StandInPad.Id, 7));
        Assert.True(settings.HasChanges);
        settings.Save([StandInPad.Gamepad(), StandInPad.Plain()], Now);

        Assert.Equal($"Key;225 | {StandInPad.Id};4", Line(path, "Mapping.LeftFlipper"));
        Assert.Equal($"Key;225 | {StandInPad.Id};4", Line(path, "Mapping.LeftStagedFlipper"));
        Assert.Equal($"Key;19 | {StandInPad.Id};7", Line(path, "Mapping.Pause"));
        Assert.Equal("", Line(path, "Mapping.Start"));

        // Visual Pinball learns of the controller that is used, and doesn't offer to lay it out again.
        Assert.Equal($"Key;{StandInPad.Id}", Line(path, "Devices"));
        Assert.Equal("Sample Pad #1", Line(path, $"Device.{StandInPad.Id}.Name"));
        Assert.Equal("2", Line(path, $"Device.{StandInPad.Id}.Type"));
        Assert.Equal("1", Line(path, $"Device.{StandInPad.Id}.NoAutoLayout"));
        Assert.Equal("0;B;A", Line(path, $"Device.{StandInPad.Id}.Element0"));
        Assert.Equal("517;A;Right Trigger", Line(path, $"Device.{StandInPad.Id}.Element17"));
        Assert.DoesNotContain(StandInPad.PlainId, File.ReadAllText(path), StringComparison.Ordinal);

        // Taking out what was added gives the old file back, line for line, and the old one was kept.
        var before = Fresh.Split('\n');
        var after = File.ReadAllLines(path);
        Assert.Equal(before.Where(line => !line.StartsWith("Devices", StringComparison.Ordinal) && !line.Contains("Flipper", StringComparison.Ordinal)),
            after.Append("").Where(line => !line.Contains("SDLJoy", StringComparison.Ordinal)));
        Assert.Equal(Fresh, File.ReadAllText(Path.Combine(_root, "before-changes", "VPinballX 2026-01-02 03.04.05.ini")));

        // Read again, everything is there, also with the controller unplugged.
        var again = ControlSettings.Load(path);
        Assert.False(settings.HasChanges || again.HasChanges);
        var known = Assert.Single(again.KnownControllers());
        Assert.Equal((StandInPad.Id, "Sample Pad", 18), (known.Id, known.Name, known.Elements.Count));
        Assert.Equal(StandInPad.Gamepad().Elements.Where(element => element.IsAxis), known.Elements.Where(element => element.IsAxis));
        Assert.Equal("Button 3", ControllerElement.FromSettings(2, "\uE1B2").Name);

        // Taking the buttons off again leaves the lines empty, which is how the file came.
        again.Clear(StandInPad.Id);
        again.Save([], Now.AddMinutes(1));
        Assert.Equal("", Line(path, "Mapping.LeftFlipper"));
        Assert.Equal("", Line(path, "Mapping.LeftStagedFlipper"));
        Assert.Equal("Key;12 & Key;13", Line(path, "Mapping.Custom1"));
    }

    [Fact]
    public void TheUsualLayoutFillsInWhatIsFreeAndKeepsWhatIsThere()
    {
        var path = Write(Fresh.ReplaceLineEndings("\r\n"));
        var pad = StandInPad.Gamepad();
        var settings = ControlSettings.Load(path);
        Assert.True(ControlSettings.HasUsualLayout(pad));
        Assert.False(ControlSettings.HasUsualLayout(StandInPad.Plain()));
        settings.Add("Start", new ControlPart(pad.Id, 7));
        settings.AddUsualLayout(pad);
        settings.Save([pad], Now);

        Assert.Equal($"Key;225 | {pad.Id};514;o;-0.300000", Line(path, "Mapping.LeftFlipper"));
        Assert.Equal($"Key;225 | {pad.Id};514;o;0.300000", Line(path, "Mapping.LeftStagedFlipper"));
        Assert.Equal($"Key;30 | {pad.Id};7", Line(path, "Mapping.Start"));
        Assert.Equal($"Key;34 | {pad.Id};3", Line(path, "Mapping.Credit1"));
        Assert.Equal($"{pad.Id};258", Line(path, "Mapping.UIPrev"));
        Assert.Equal("1", Line(path, "PlungerSensorCount"));
        Assert.Equal($"{pad.Id};516;P;0.000000;1.000000;1.000000", Line(path, "Mapping.Plunger0.Position"));
        Assert.Equal("1", Line(path, "NudgeSensorCount"));
        Assert.Equal($"{pad.Id};512;P;0.000000;1.000000;1.000000", Line(path, "Mapping.Nudge0.X"));
        Assert.Equal($"{pad.Id};513;P;0.000000;1.000000;1.000000", Line(path, "Mapping.Nudge0.Y"));
        Assert.DoesNotContain('\n', File.ReadAllText(path).Replace("\r\n", "", StringComparison.Ordinal));

        // Twice is the same as once.
        settings.AddUsualLayout(pad);
        Assert.False(settings.HasChanges);
    }

    [Fact]
    public void ASensorOfAnotherDeviceStaysWhenOneIsTakenAway()
    {
        var path = Write($"""
            [Input]
            Devices = Key;{StandInPad.Id};Board
            PlungerSensorCount = 2
            Mapping.Plunger0.Position = {StandInPad.Id};516;P;0.000000;1.000000;1.000000
            Mapping.Plunger0.Velocity = 
            Mapping.Plunger1.Position = Board;514;P;0.100000;2.000000;1.000000
            Mapping.Plunger1.Velocity = Board;517;V;0.000000;1.000000;1.000000
            """);
        var settings = ControlSettings.Load(path);
        Assert.Equal(516, settings.PlungerAxis(StandInPad.Id));
        settings.SetPlungerAxis(StandInPad.Id, null);
        settings.Save([], Now);
        Assert.Equal("1", Line(path, "PlungerSensorCount"));
        Assert.Equal("Board;514;P;0.100000;2.000000;1.000000", Line(path, "Mapping.Plunger0.Position"));
        Assert.Equal("Board;517;V;0.000000;1.000000;1.000000", Line(path, "Mapping.Plunger0.Velocity"));
        Assert.Equal("", Line(path, "Mapping.Plunger1.Position"));
        Assert.Equal(["Board"], settings.KnownControllers().Select(known => known.Id));
    }

    [Fact]
    public void ControlsChangedByVisualPinballInTheMeantimeAreNotOverwritten()
    {
        var path = Write(Fresh);
        var settings = ControlSettings.Load(path);
        settings.Add("Start", new ControlPart(StandInPad.Id, 1));

        // Something else in the file is no reason to refuse.
        File.WriteAllText(path, Fresh.Replace("Volume = 70", "Volume = 50", StringComparison.Ordinal));
        settings.Save([], Now);
        Assert.Contains("Volume = 50", File.ReadAllText(path), StringComparison.Ordinal);

        settings.Add("Start", new ControlPart(StandInPad.Id, 2));
        File.WriteAllText(path, Fresh.Replace("Mapping.Start = \n", "Mapping.Start = Key;9\n", StringComparison.Ordinal));
        Assert.Contains("nothing was saved", Assert.Throws<InvalidOperationException>(() => settings.Save([], Now)).Message, StringComparison.Ordinal);
        Assert.Equal("Key;9", Line(path, "Mapping.Start"));
    }

    [Fact]
    public void AFileWithoutTheSectionGetsIt()
    {
        var path = Write("[Player]\nVolume = 70\n");
        var settings = ControlSettings.Load(path);
        settings.Add("Start", new ControlPart(StandInPad.Id, 1));
        settings.Save([], Now);
        Assert.Equal($"Key;30 | {StandInPad.Id};1", ControlSettings.Load(path).Bindings("Start") is var bindings ? ControlBinding.Format(bindings) : "");
        Assert.StartsWith("[Player]\nVolume = 70\n", File.ReadAllText(path), StringComparison.Ordinal);
    }

    [Fact]
    public void TheNewestVersionsSettingsAreTheOnesUsed()
    {
        Assert.Null(VpxInstall.SettingsFile(Path.Combine(_root, "nothing")));
        foreach (var version in new[] { "10.8", "10.10", "10.9" })
        {
            Directory.CreateDirectory(Path.Combine(_root, version));
        }

        File.WriteAllText(Path.Combine(_root, "10.8", "VPinballX.ini"), "");
        File.WriteAllText(Path.Combine(_root, "10.9", "VPinballX.ini"), "");
        Assert.Equal(Path.Combine(_root, "10.9", "VPinballX.ini"), VpxInstall.SettingsFile(_root));
    }

    [Fact]
    public void APressIsToldFromWhatOnlyRestsOrDrifts()
    {
        var pad = StandInPad.Gamepad();
        ControlPart? Take(PressCapture capture, int number, params float[] values) => values.Select(value => capture.Take(new ControllerInput(pad.Id, number, value))).FirstOrDefault(part => part is not null);

        // A button held before the question has to be let go first.
        var capture = new PressCapture([pad]);
        capture.SetRest([new ControllerInput(pad.Id, 0, 1), new ControllerInput(pad.Id, 0x200, 0.1f), new ControllerInput(pad.Id, 0x202, -1)]);
        Assert.Null(Take(capture, 0, 1, 0));
        Assert.Equal(new ControlPart(pad.Id, 0), Take(capture, 0, 1));
        Assert.Null(Take(capture, 0x200, 0.15f, 0.2f, -0.1f));
        Assert.Equal(new ControlPart(pad.Id, 0x200, -0.5f, Below: true), Take(capture, 0x200, -0.3f, -0.9f));
        Assert.Equal(new ControlPart(pad.Id, 0x202, -0.3f), Take(capture, 0x202, -0.8f, 0.2f));

        // With nothing known of the rest: a trigger at its end and a stick in its middle are not presses.
        capture = new PressCapture([pad]);
        Assert.Null(Take(capture, 0x205, -1));
        Assert.Null(Take(capture, 0x204, 0.02f));
        Assert.Equal(new ControlPart(pad.Id, 0x204, 0.5f), Take(capture, 0x204, 0.8f));

        // A pedal that rests at the upper end counts when it comes down.
        capture.SetRest([new ControllerInput(StandInPad.PlainId, 0x200, 1)]);
        Assert.Equal(new ControlPart(StandInPad.PlainId, 0x200, 0.3f, Below: true), capture.Take(new ControllerInput(StandInPad.PlainId, 0x200, 0)));
    }

    [Fact]
    public void ButtonsAndKeysAreCalledWhatIsPrintedOnThem()
    {
        var pad = StandInPad.Gamepad(count: 2);
        Assert.Equal("Sample Pad (2)", pad.DisplayName);
        Assert.Equal("Sample Pad #2", pad.SettingsName);
        Assert.Equal(["Y", "D-pad up", "Left trigger", "Left stick left", "Right stick down"],
            new[] { new ControlPart(pad.Id, 3), new(pad.Id, 0x102), new(pad.Id, 0x202, -0.3f), new(pad.Id, 0x200, -0.5f, true), new(pad.Id, 0x204, 0.5f) }.Select(pad.NameOf));
        Assert.Equal(["Button 12", "Hat 2 down", "Axis 1 -"],
            new[] { new ControlPart(pad.Id, 11), new(pad.Id, 0x107), new(pad.Id, 0x200, 0, true) }.Select(part => Controller.NameOf(part, null)));
        Assert.Equal(["Left Shift", "Enter", "1", "0", "A", "F12", "End", "Key 200"], new[] { 225, 40, 30, 39, 4, 69, 77, 200 }.Select(KeyNames.Of));
        Assert.All(ControlAction.All.Where(action => action.Default.Length > 0), action => Assert.DoesNotContain("Key ", KeyNames.Of(ControlBinding.ParseAll(action.Default)![0].Parts[0].Number), StringComparison.Ordinal));
        Assert.Equal(ControlAction.All.Count, ControlAction.All.Select(action => action.Id).Distinct().Count());
    }

    [Fact]
    public async Task WhatTheOtherProcessSaysIsHeard()
    {
        using var source = new ControllerProcess("none");
        var (pads, inputs) = (new List<IReadOnlyList<Controller>>(), new List<ControllerInput>());
        source.Changed += pads.Add;
        source.Input += inputs.Add;
        var line = System.Text.Json.JsonSerializer.Serialize(new[] { StandInPad.Gamepad("Pad \"with\" ümlauts") });
        await source.ListenAsync(new StringReader($"[]\n{line}\nnonsense\n{StandInPad.Id}\t513\t-0.250\n"));
        Assert.Equal([0, 1], pads.Select(all => all.Count));
        Assert.Equal("Pad \"with\" ümlauts", pads[1][0].Name);
        Assert.Equal(new ControllerElement(0x202, "Left trigger", "lefttrigger"), pads[1][0].Elements[14]);
        Assert.Equal([new ControllerInput(StandInPad.Id, 513, -0.25f)], inputs);
        Assert.Null(ControllerProcess.Main(["--version"]));
    }

    /// <summary>
    /// Reads a controller the library makes up itself, through the library of a real Visual Pinball. Runs only when
    /// VPXSTUDIO_PROGRAM names one; no controller of the computer's is needed or touched.
    /// </summary>
    [Fact]
    public void ARealLibraryIsReadCorrectly()
    {
        var library = ControllerProcess.LibraryFor(Environment.GetEnvironmentVariable("VPXSTUDIO_PROGRAM"));
        Assert.SkipWhen(library is null, "VPXSTUDIO_PROGRAM names no Visual Pinball.");
        using var reader = new ControllerReader(library);
        var (pads, inputs) = (new List<IReadOnlyList<Controller>>(), new List<ControllerInput>());
        void Look() => reader.Read(pads.Add, inputs.Add);
        Look();
        var there = pads.Single().Count;

        var name = Marshal.StringToCoTaskMemUTF8("Made-up pad");
        var description = new VirtualPad { Version = (uint)Marshal.SizeOf<VirtualPad>(), Type = 1, Axes = 6, Buttons = 15, Hats = 0, ButtonMask = 0x7FFF, AxisMask = 0x3F, Name = name };
        var attach = reader.Sdl.Routine<Attach>("SDL_AttachVirtualJoystick");
        var (one, two) = (attach(ref description), attach(ref description));
        Assert.True(one != 0 && two != 0);
        Look();
        var made = pads[^1].Skip(there).ToList();
        Assert.Equal(["Made-up pad", "Made-up pad (2)"], made.Select(pad => pad.DisplayName));
        Assert.EndsWith("_1", made[0].Id, StringComparison.Ordinal);
        Assert.Equal(made[0].Id[..^1] + "2", made[1].Id);
        Assert.Matches("^SDLJoy_[0-9a-f]{32}_1$", made[0].Id);
        Assert.True(ControlSettings.HasUsualLayout(made[0]) || made[0].ByRole("dpup") is null, string.Join(", ", made[0].Elements));
        Assert.Equal("Left trigger", made[0].ByRole("lefttrigger")!.Name);

        // Presses arrive with the numbers of the joystick, for the pad they were made on.
        var get = reader.Sdl.Routine<FromInstance>("SDL_GetJoystickFromID");
        var press = reader.Sdl.Routine<Press>("SDL_SetJoystickVirtualButton");
        var move = reader.Sdl.Routine<Move>("SDL_SetJoystickVirtualAxis");
        inputs.Clear();
        press(get(two), 3, 1);
        move(get(one), 1, -32768);
        Look();
        Assert.Contains(new ControllerInput(made[1].Id, 3, 1), inputs);
        Assert.Contains(new ControllerInput(made[0].Id, 0x201, -1), inputs);
        Assert.Equal(2, inputs.Count);
        inputs.Clear();
        Look();
        Assert.Empty(inputs);

        // With the first unplugged, the second takes its number, as it does in Visual Pinball.
        reader.Sdl.Routine<Detach>("SDL_DetachVirtualJoystick")(one);
        Look();
        Assert.Equal(made[0].Id, Assert.Single(pads[^1].Skip(there)).Id);
        Marshal.FreeCoTaskMem(name);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct VirtualPad
    {
        public uint Version;
        public ushort Type, Padding, Vendor, Product, Axes, Buttons, Balls, Hats, Touchpads, Sensors, Padding2, Padding3;
        public uint ButtonMask, AxisMask;
        public IntPtr Name, TouchpadList, SensorList, User, Update, SetPlayer, Rumble, RumbleTriggers, SetLed, SendEffect, SetSensors, Cleanup;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate uint Attach(ref VirtualPad description);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte Detach(uint instance);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr FromInstance(uint instance);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte Press(IntPtr joystick, int button, byte down);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte Move(IntPtr joystick, int axis, short value);
}
