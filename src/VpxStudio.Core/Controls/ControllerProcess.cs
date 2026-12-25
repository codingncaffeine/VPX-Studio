using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace VpxStudio.Core.Controls;

/// <summary>Tells which controllers are plugged in and what is pressed on them, until it is disposed.</summary>
public interface IControllerSource : IDisposable
{
    /// <summary>The controllers changed. Raised on a worker, first of all with those there are at the start.</summary>
    event Action<IReadOnlyList<Controller>>? Changed;

    /// <summary>Something was pressed, let go or moved. Raised on a worker.</summary>
    event Action<ControllerInput>? Input;

    void Start();
}

/// <summary>
/// Reads the controllers through the same library as Visual Pinball, the one in its own folder, so that a controller has the same
/// name and its buttons the same numbers as in there. It runs in a process of its own: this program, started again
/// with a word only it knows. The library is never loaded by the window, and an update of Visual Pinball can replace it.
/// </summary>
public sealed class ControllerProcess(string library) : IControllerSource
{
    private const string Word = "--watch-controllers";
    private Process? _process;

    public event Action<IReadOnlyList<Controller>>? Changed;
    public event Action<ControllerInput>? Input;

    /// <summary>The library in a Visual Pinball install, or null when it has none.</summary>
    public static string? LibraryFor(string? program)
    {
        if (string.IsNullOrWhiteSpace(program) || !Environment.Is64BitProcess)
        {
            return null;
        }

        var folder = Path.GetDirectoryName(Path.GetFullPath(program))!;
        string[] names = OperatingSystem.IsWindows() ? ["SDL364.dll", "SDL3.dll"] : OperatingSystem.IsMacOS() ? ["libSDL3.dylib", "libSDL3.0.dylib"] : ["libSDL3.so.0", "libSDL3.so"];
        return names.Select(name => Path.Combine(folder, name)).FirstOrDefault(File.Exists);
    }

    public void Start()
    {
        var start = new ProcessStartInfo(Environment.ProcessPath ?? throw new InvalidOperationException("This program's own file could not be found."))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
        };
        start.ArgumentList.Add(Word);
        start.ArgumentList.Add(library);
        var process = Process.Start(start);
        _process = process;
        if (process is not null)
        {
            _ = Task.Run(() => ListenAsync(process.StandardOutput));
        }
    }

    internal async Task ListenAsync(TextReader output)
    {
        try
        {
            while (await output.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                if (line.StartsWith('['))
                {
                    Changed?.Invoke(JsonSerializer.Deserialize<List<Controller>>(line) ?? []);
                }
                else if (line.Split('\t') is [var id, var number, var value])
                {
                    Input?.Invoke(new ControllerInput(id, int.Parse(number, CultureInfo.InvariantCulture), float.Parse(value, CultureInfo.InvariantCulture)));
                }
            }
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException or JsonException or FormatException or InvalidOperationException)
        {
            // The other side is gone. There is nothing left to listen to.
        }
    }

    public void Dispose()
    {
        // It ends by itself when its input is closed.
        try
        {
            _process?.StandardInput.Close();
        }
        catch (IOException)
        {
        }

        _process?.Dispose();
        _process = null;
    }

    /// <summary>The other side: when the program was started to watch controllers, does so until nobody listens. Null when it was started for anything else.</summary>
    public static int? Main(string[] args)
    {
        if (args is not [Word, var library])
        {
            return null;
        }

        var ended = new ManualResetEventSlim();
        new Thread(() =>
        {
            while (Console.In.Read() >= 0)
            {
            }

            ended.Set();
        }) { IsBackground = true }.Start();

        try
        {
            using var reader = new ControllerReader(library);
            using var output = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = false };
            while (!ended.Wait(4))
            {
                reader.Read(
                    all => output.WriteLine(JsonSerializer.Serialize(all)),
                    input => output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{input.Controller}\t{input.Number}\t{input.Value:F3}")));
                output.Flush();
            }

            return 0;
        }
        catch (IOException)
        {
            return 0;
        }
        catch (Exception error) when (error is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException or InvalidOperationException)
        {
            Console.Error.WriteLine(error.Message);
            return 3;
        }
    }
}

/// <summary>Finds and reads the controllers. Everything happens on the thread that calls it.</summary>
internal sealed class ControllerReader : IDisposable
{
    private const uint JoysticksAndGamepads = 0x200 | 0x2000;
    private const int ButtonBinding = 1, AxisBinding = 2, HatBinding = 3;
    private const float Worthwhile = 0.03f;

    /// <summary>Gamepad buttons and axes in the library's order.</summary>
    private static readonly string[] ButtonRoles = ["south", "east", "west", "north", "back", "guide", "start", "leftstick", "rightstick", "leftshoulder", "rightshoulder", "dpup", "dpdown", "dpleft", "dpright"];
    private static readonly string[] AxisRoles = ["leftx", "lefty", "rightx", "righty", "lefttrigger", "righttrigger"];
    private static readonly string[] AxisNames = ["Left stick", "Left stick", "Right stick", "Right stick", "Left trigger", "Right trigger"];
    private static readonly string[] Labels = ["", "A", "B", "X", "Y", "Cross", "Circle", "Square", "Triangle"];

    private readonly Library _sdl;
    private readonly List<Open> _open = [];
    private bool _first = true;

    public ControllerReader(string library)
    {
        _sdl = new Library(library);

        // There is no window here whose focus could count, and the states are asked for, so nothing has to queue up.
        _sdl.SetHint("SDL_JOYSTICK_ALLOW_BACKGROUND_EVENTS", "1");
        _sdl.SetHint("SDL_NO_SIGNAL_HANDLERS", "1");
        if (_sdl.InitSubSystem(JoysticksAndGamepads) == 0)
        {
            throw new InvalidOperationException("The controllers could not be read.");
        }

        _sdl.SetJoystickEventsEnabled(0);
    }

    internal Library Sdl => _sdl;

    /// <summary>One look at everything: tells what is plugged in when that changed, and what moved since the last look.</summary>
    public void Read(Action<IReadOnlyList<Controller>> changed, Action<ControllerInput> moved)
    {
        _sdl.UpdateJoysticks();
        if (Refresh() || _first)
        {
            _first = false;
            changed(_open.Select(one => one.Controller).ToList());
        }

        foreach (var one in _open)
        {
            foreach (var element in one.Controller.Elements)
            {
                var value = Value(one.Handle, element.Number);
                var before = one.Values.TryGetValue(element.Number, out var known) ? known : element.IsAxis ? float.NaN : 0;
                if (element.IsAxis ? float.IsNaN(before) || Math.Abs(value - before) >= Worthwhile || (value != before && value is 0 or 1 or -1) : value != before)
                {
                    one.Values[element.Number] = value;
                    moved(new ControllerInput(one.Controller.Id, element.Number, value));
                }
            }
        }
    }

    private float Value(IntPtr joystick, int number)
    {
        if (number >= ControlPart.FirstAxis)
        {
            return Math.Max(-1, _sdl.GetJoystickAxis(joystick, number - ControlPart.FirstAxis) / 32767f);
        }

        if (number < ControlPart.FirstHat)
        {
            return _sdl.GetJoystickButton(joystick, number) == 0 ? 0 : 1;
        }

        // Up 1, right 2, down 4, left 8; Visual Pinball counts left, right, up, down.
        var mask = ((number - ControlPart.FirstHat) % 4) switch { 0 => 8, 1 => 2, 2 => 1, _ => 4 };
        return (_sdl.GetJoystickHat(joystick, (number - ControlPart.FirstHat) / 4) & mask) == 0 ? 0 : 1;
    }

    private bool Refresh()
    {
        var present = new List<uint>();
        var list = _sdl.GetJoysticks(out var count);
        for (var index = 0; index < count && list != IntPtr.Zero; index++)
        {
            present.Add((uint)Marshal.ReadInt32(list, index * 4));
        }

        _sdl.Free(list);
        if (present.SequenceEqual(_open.Select(one => one.Instance)))
        {
            return false;
        }

        foreach (var gone in _open.Where(one => !present.Contains(one.Instance)).ToList())
        {
            _sdl.CloseJoystick(gone.Handle);
            _open.Remove(gone);
        }

        // One that stayed keeps its handle, but its count among identical ones may be another now.
        var handles = _open.ToDictionary(one => one.Instance, one => one.Handle);
        _open.Clear();
        var before = new List<(string Guid, string Name)>();
        foreach (var instance in present)
        {
            var guid = Convert.ToHexStringLower(_sdl.GetJoystickGUIDForID(instance).ToBytes());
            var name = Marshal.PtrToStringUTF8(_sdl.GetJoystickNameForID(instance)) ?? "";
            var same = before.Count(one => one.Guid == guid) + 1;
            var named = before.Count(one => one.Name == name) + 1;
            before.Add((guid, name));
            var handle = handles.TryGetValue(instance, out var open) ? open : _sdl.OpenJoystick(instance);
            if (handle != IntPtr.Zero)
            {
                var id = string.Create(CultureInfo.InvariantCulture, $"SDLJoy_{guid}_{same}");
                _open.Add(new Open(instance, handle, new Controller(id, name.Length > 0 ? name : "Controller", named, ElementsOf(instance, handle))));
            }
        }

        return true;
    }

    private List<ControllerElement> ElementsOf(uint instance, IntPtr joystick)
    {
        var numbers = Enumerable.Range(0, Math.Max(0, _sdl.GetNumJoystickButtons(joystick)))
            .Concat(Enumerable.Range(ControlPart.FirstHat, Math.Max(0, _sdl.GetNumJoystickHats(joystick)) * 4))
            .Concat(Enumerable.Range(ControlPart.FirstAxis, Math.Max(0, _sdl.GetNumJoystickAxes(joystick))));
        var elements = numbers.ToDictionary(number => number, number => new ControllerElement(number, Controller.Generic(number)));
        if (_sdl.IsGamepad(instance) == 0 || _sdl.OpenGamepad(instance) is var gamepad && gamepad == IntPtr.Zero)
        {
            return [.. elements.Values];
        }

        // The library knows which of a gamepad's buttons is which, so they can be called by what is printed on them.
        var bindings = _sdl.GetGamepadBindings(gamepad, out var count);
        for (var index = 0; index < count && bindings != IntPtr.Zero; index++)
        {
            var binding = Marshal.ReadIntPtr(bindings, index * IntPtr.Size);
            var (from, first, second) = (Marshal.ReadInt32(binding), Marshal.ReadInt32(binding, 4), Marshal.ReadInt32(binding, 8));
            var (to, target) = (Marshal.ReadInt32(binding, 16), Marshal.ReadInt32(binding, 20));
            var number = from switch
            {
                ButtonBinding => first,
                AxisBinding => ControlPart.FirstAxis + first,
                HatBinding => ControlPart.FirstHat + (first * 4) + (second switch { 8 => 0, 2 => 1, 1 => 2, _ => 3 }),
                _ => -1,
            };
            if (!elements.ContainsKey(number))
            {
                continue;
            }

            if (to == ButtonBinding && from != AxisBinding && target < ButtonRoles.Length)
            {
                elements[number] = new ControllerElement(number, ButtonName(gamepad, target), ButtonRoles[target]);
            }
            else if (to == AxisBinding && target < AxisRoles.Length)
            {
                elements[number] = new ControllerElement(number, AxisNames[target], AxisRoles[target]);
            }
        }

        _sdl.Free(bindings);
        _sdl.CloseGamepad(gamepad);
        return [.. elements.Values];
    }

    private string ButtonName(IntPtr gamepad, int button)
    {
        var label = _sdl.GetGamepadButtonLabel(gamepad, button);
        var playStation = Labels[Math.Clamp(_sdl.GetGamepadButtonLabel(gamepad, 0), 0, Labels.Length - 1)] == "Cross";
        return ButtonRoles[button] switch
        {
            _ when label > 0 && label < Labels.Length => Labels[label],
            "south" => "Bottom button",
            "east" => "Right button",
            "west" => "Left button",
            "north" => "Top button",
            "back" => playStation ? "Share" : "Back",
            "guide" => "Home",
            "start" => playStation ? "Options" : "Start",
            "leftstick" => "Left stick button",
            "rightstick" => "Right stick button",
            "leftshoulder" => "Left shoulder",
            "rightshoulder" => "Right shoulder",
            "dpup" => "D-pad up",
            "dpdown" => "D-pad down",
            "dpleft" => "D-pad left",
            _ => "D-pad right",
        };
    }

    public void Dispose()
    {
        foreach (var one in _open)
        {
            _sdl.CloseJoystick(one.Handle);
        }

        _open.Clear();
        _sdl.QuitSubSystem(JoysticksAndGamepads);
    }

    private sealed record Open(uint Instance, IntPtr Handle, Controller Controller)
    {
        public Dictionary<int, float> Values { get; } = [];
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct JoystickGuid
    {
        public ulong First, Second;

        public readonly byte[] ToBytes() => [.. BitConverter.GetBytes(First), .. BitConverter.GetBytes(Second)];
    }

    /// <summary>The library's routines. Its true and false are one byte.</summary>
    internal sealed class Library
    {
        private readonly IntPtr _handle;

        public Library(string path)
        {
            _handle = NativeLibrary.Load(path);
            SetHint = Routine<SetHintRoutine>("SDL_SetHint");
            InitSubSystem = Routine<InitRoutine>("SDL_InitSubSystem");
            QuitSubSystem = Routine<QuitRoutine>("SDL_QuitSubSystem");
            SetJoystickEventsEnabled = Routine<EnableRoutine>("SDL_SetJoystickEventsEnabled");
            UpdateJoysticks = Routine<Act>("SDL_UpdateJoysticks");
            GetJoysticks = Routine<ListRoutine>("SDL_GetJoysticks");
            Free = Routine<HandleAct>("SDL_free");
            GetJoystickGUIDForID = Routine<GuidRoutine>("SDL_GetJoystickGUIDForID");
            GetJoystickNameForID = Routine<OpenRoutine>("SDL_GetJoystickNameForID");
            OpenJoystick = Routine<OpenRoutine>("SDL_OpenJoystick");
            CloseJoystick = Routine<HandleAct>("SDL_CloseJoystick");
            GetNumJoystickButtons = Routine<CountRoutine>("SDL_GetNumJoystickButtons");
            GetNumJoystickAxes = Routine<CountRoutine>("SDL_GetNumJoystickAxes");
            GetNumJoystickHats = Routine<CountRoutine>("SDL_GetNumJoystickHats");
            GetJoystickButton = Routine<ByteRoutine>("SDL_GetJoystickButton");
            GetJoystickHat = Routine<ByteRoutine>("SDL_GetJoystickHat");
            GetJoystickAxis = Routine<AxisRoutine>("SDL_GetJoystickAxis");
            IsGamepad = Routine<AskRoutine>("SDL_IsGamepad");
            OpenGamepad = Routine<OpenRoutine>("SDL_OpenGamepad");
            CloseGamepad = Routine<HandleAct>("SDL_CloseGamepad");
            GetGamepadBindings = Routine<BindingsRoutine>("SDL_GetGamepadBindings");
            GetGamepadButtonLabel = Routine<LabelRoutine>("SDL_GetGamepadButtonLabel");
        }

        public T Routine<T>(string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(_handle, name));

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate byte SetHintRoutine([MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string value);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate byte InitRoutine(uint flags);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void QuitRoutine(uint flags);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void EnableRoutine(byte enabled);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void Act();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void HandleAct(IntPtr handle);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate IntPtr ListRoutine(out int count);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate JoystickGuid GuidRoutine(uint instance);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate IntPtr OpenRoutine(uint instance);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate byte AskRoutine(uint instance);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int CountRoutine(IntPtr joystick);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate byte ByteRoutine(IntPtr joystick, int number);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate short AxisRoutine(IntPtr joystick, int axis);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate IntPtr BindingsRoutine(IntPtr gamepad, out int count);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int LabelRoutine(IntPtr gamepad, int button);

        public SetHintRoutine SetHint { get; }
        public InitRoutine InitSubSystem { get; }
        public QuitRoutine QuitSubSystem { get; }
        public EnableRoutine SetJoystickEventsEnabled { get; }
        public Act UpdateJoysticks { get; }
        public ListRoutine GetJoysticks { get; }
        public HandleAct Free { get; }
        public GuidRoutine GetJoystickGUIDForID { get; }
        public OpenRoutine GetJoystickNameForID { get; }
        public OpenRoutine OpenJoystick { get; }
        public HandleAct CloseJoystick { get; }
        public CountRoutine GetNumJoystickButtons { get; }
        public CountRoutine GetNumJoystickAxes { get; }
        public CountRoutine GetNumJoystickHats { get; }
        public ByteRoutine GetJoystickButton { get; }
        public ByteRoutine GetJoystickHat { get; }
        public AxisRoutine GetJoystickAxis { get; }
        public AskRoutine IsGamepad { get; }
        public OpenRoutine OpenGamepad { get; }
        public HandleAct CloseGamepad { get; }
        public BindingsRoutine GetGamepadBindings { get; }
        public LabelRoutine GetGamepadButtonLabel { get; }
    }
}
