using Avalonia.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.App.Services;
using VpxStudio.Core.Controls;
using VpxStudio.Core.Recording;

namespace VpxStudio.App.ViewModels;

/// <summary>The settings for recording games: the key, the folder, and how the picture is kept.</summary>
public sealed partial class RecordingSettingsViewModel : ObservableObject
{
    private static readonly int[] Sizes = [4320, 1440, 1080, 720];

    private readonly AppServices _services;
    private int? _key;
    private int _check;

    public RecordingSettingsViewModel(AppServices services)
    {
        _services = services;
        IsAvailable = services.FindRecorder() is not null;
        _key = services.Settings.Read(settings => settings.RecordingKey);
        Folder = services.Settings.Read(settings => settings.RecordingFolder) ?? "";
        Size = Math.Max(0, Array.IndexOf(Sizes, services.Settings.Read(settings => settings.RecordingLines)));
        Quality = (int)services.Settings.Read(settings => settings.RecordingQuality);
        ListenCommand = new RelayCommand(() => IsListening = !IsListening);
        RemoveCommand = new RelayCommand(() => SetKey(null));
        BrowseCommand = new AsyncRelayCommand(async () =>
        {
            if (await PickFolder() is { Length: > 0 } picked)
            {
                Folder = picked;
            }
        });
        if (IsAvailable)
        {
            _ = CheckAsync();
        }
    }

    /// <summary>False where games can't be recorded.</summary>
    public bool IsAvailable { get; }

    public IRelayCommand ListenCommand { get; }
    public IRelayCommand RemoveCommand { get; }
    public IAsyncRelayCommand BrowseCommand { get; }

    /// <summary>Asks the user for a folder. The window sets it.</summary>
    public Func<Task<string?>> PickFolder { get; set; } = () => Task.FromResult<string?>(null);

    public string DefaultFolder => AppServices.DefaultRecordingFolder;
    public IReadOnlyList<string> SizeChoices { get; } = ["Same as the table", "1440 lines", "1080 lines", "720 lines"];
    public IReadOnlyList<string> QualityChoices { get; } = ["High", "Smaller files"];

    /// <summary>True while the next key that is pressed becomes the one to record with.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(KeyText))]
    public partial bool IsListening { get; set; }

    public bool HasKey => _key is not null;
    public string KeyText => IsListening ? "Press a key, or Esc to cancel" : _key is { } key ? KeyNames.Of(key) : "Choose a key";

    /// <summary>What else the key does in Visual Pinball.</summary>
    [ObservableProperty]
    public partial string? KeyNote { get; private set; }

    /// <summary>What this computer lacks.</summary>
    [ObservableProperty]
    public partial string? ToolsNote { get; private set; }

    [ObservableProperty]
    public partial string Folder { get; set; }

    [ObservableProperty]
    public partial int Size { get; set; }

    [ObservableProperty]
    public partial int Quality { get; set; }

    public void Choose(PhysicalKey key)
    {
        if (key == PhysicalKey.Escape)
        {
            IsListening = false;
        }
        else if (NumberOf(key) is { } number)
        {
            IsListening = false;
            SetKey(number);
        }
    }

    partial void OnFolderChanged(string value) => _ = Task.Run(() =>
    {
        // Another letter can have been typed before this has been written, so what counts is what is there now.
        var folder = Folder.Trim() is { Length: > 0 } typed ? typed : null;
        if (_services.Settings.Read(settings => settings.RecordingFolder) != folder)
        {
            _services.Settings.Update(settings => settings.RecordingFolder = folder);
        }
    });

    partial void OnSizeChanged(int value) => _ = Task.Run(() =>
    {
        // The box says -1 while it is being filled.
        if (value >= 0 && value < Sizes.Length && _services.Settings.Read(settings => settings.RecordingLines) != Sizes[value])
        {
            _services.Settings.Update(settings => settings.RecordingLines = Sizes[value]);
        }
    });

    partial void OnQualityChanged(int value) => _ = Task.Run(() =>
    {
        if (Enum.IsDefined((RecordingQuality)value) && _services.Settings.Read(settings => settings.RecordingQuality) != (RecordingQuality)value)
        {
            _services.Settings.Update(settings => settings.RecordingQuality = (RecordingQuality)value);
        }
    });

    private void SetKey(int? key)
    {
        _key = key;
        OnPropertyChanged(nameof(HasKey));
        OnPropertyChanged(nameof(KeyText));
        _ = Task.Run(() => _services.Settings.Update(settings => settings.RecordingKey = key));
        _ = CheckAsync();
    }

    private async Task CheckAsync()
    {
        var check = ++_check;
        var key = _key;
        var (uses, tools) = await Task.Run(() =>
        {
            var file = _services.FindControlsFile();
            IReadOnlyList<string> others = [];
            if (key is { } number && file is not null)
            {
                try
                {
                    var controls = ControlSettings.Load(file);
                    others = ControlAction.All.Where(action => controls.Bindings(action.Id).Any(binding => binding.Parts is [{ IsKey: true } part] && part.Number == number)).Select(action => action.Name).ToList();
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    // Then nothing is known about it.
                }
            }

            // Windows has everything of its own.
            return (others, OperatingSystem.IsWindows() ? null : VideoEncoder.Find("ffmpeg") is null ? "Recording needs ffmpeg, which isn't installed on this computer."
                : VideoEncoder.Find("parec") is null || VideoEncoder.Find("pactl") is null ? "Recordings will have no sound, because the PulseAudio tools (pactl and parec) aren't installed on this computer." : null);
        });
        if (check == _check)
        {
            KeyNote = uses.Count > 0 ? $"Visual Pinball already uses this key for: {string.Join(", ", uses)}. It would do both." : null;
            ToolsNote = tools;
        }
    }

    /// <summary>The number a key has on every USB keyboard, or null for one that has no name here.</summary>
    internal static int? NumberOf(PhysicalKey key) => key switch
    {
        >= PhysicalKey.A and <= PhysicalKey.Z => 4 + (key - PhysicalKey.A),
        PhysicalKey.Digit0 => 39,
        >= PhysicalKey.Digit1 and <= PhysicalKey.Digit9 => 30 + (key - PhysicalKey.Digit1),
        >= PhysicalKey.F1 and <= PhysicalKey.F12 => 58 + (key - PhysicalKey.F1),
        PhysicalKey.NumPad0 => 98,
        >= PhysicalKey.NumPad1 and <= PhysicalKey.NumPad9 => 89 + (key - PhysicalKey.NumPad1),
        PhysicalKey.Enter => 40, PhysicalKey.Backspace => 42, PhysicalKey.Tab => 43, PhysicalKey.Space => 44, PhysicalKey.Minus => 45, PhysicalKey.Equal => 46,
        PhysicalKey.BracketLeft => 47, PhysicalKey.BracketRight => 48, PhysicalKey.Backslash => 49, PhysicalKey.Semicolon => 51, PhysicalKey.Quote => 52,
        PhysicalKey.Backquote => 53, PhysicalKey.Comma => 54, PhysicalKey.Period => 55, PhysicalKey.Slash => 56, PhysicalKey.CapsLock => 57,
        PhysicalKey.PrintScreen => 70, PhysicalKey.ScrollLock => 71, PhysicalKey.Pause => 72, PhysicalKey.Insert => 73, PhysicalKey.Home => 74, PhysicalKey.PageUp => 75,
        PhysicalKey.Delete => 76, PhysicalKey.End => 77, PhysicalKey.PageDown => 78, PhysicalKey.ArrowRight => 79, PhysicalKey.ArrowLeft => 80,
        PhysicalKey.ArrowDown => 81, PhysicalKey.ArrowUp => 82, PhysicalKey.NumLock => 83, PhysicalKey.NumPadDivide => 84, PhysicalKey.NumPadMultiply => 85,
        PhysicalKey.NumPadSubtract => 86, PhysicalKey.NumPadAdd => 87, PhysicalKey.NumPadEnter => 88, PhysicalKey.NumPadDecimal => 99,
        PhysicalKey.ControlLeft => 224, PhysicalKey.ShiftLeft => 225, PhysicalKey.AltLeft => 226, PhysicalKey.ControlRight => 228, PhysicalKey.ShiftRight => 229, PhysicalKey.AltRight => 230,
        _ => null,
    };
}
