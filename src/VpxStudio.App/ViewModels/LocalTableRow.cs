using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.App.Services;
using VpxStudio.Core.Library;
using VpxStudio.Core.Settings;

namespace VpxStudio.App.ViewModels;

/// <summary>A table on this computer, with the button that plays it.</summary>
public sealed partial class LocalTableRow : ObservableObject
{
    private readonly AppServices _services;
    private readonly LocalTable _table;

    public LocalTableRow(AppServices services, LocalTable table)
    {
        _services = services;
        _table = table;
        PlayCommand = new AsyncRelayCommand(PlayAsync);
        FixCommand = new AsyncRelayCommand(() => _services.OpenSettings(SettingsTab.VisualPinball));
        ShowFolderCommand = new AsyncRelayCommand(() => _services.ShowFolder(_table.Folder));
    }

    public string TablePath => _table.TablePath;
    public string Name => _table.Name;
    public string Folder => "In \"" + Path.GetFileName(_table.Folder) + "\"";

    /// <summary>What the table's own script says about its ROM, and whether that ROM is in the folder.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRomText))]
    public partial string? RomText { get; set; }

    public bool HasRomText => !string.IsNullOrEmpty(RomText);

    /// <summary>True when the table asks for a ROM that is not in its folder.</summary>
    [ObservableProperty]
    public partial bool RomMissing { get; set; }

    /// <summary>Says which ROM the table asks for. Called again when the folder has been read again.</summary>
    public void ShowRom(LocalTable table, IReadOnlyCollection<string> listed)
    {
        if (table.RequiredRom is not { } rom)
        {
            RomText = null;
            RomMissing = false;
            return;
        }

        RomMissing = !table.HasRequiredRom;
        RomText = table.HasRequiredRom
            ? $"Asks for the ROM {rom}, which is in its folder."
            : $"Asks for the ROM {rom}, which is not in its folder."
              + (table.RomNames.Count > 0 ? $" The folder has {string.Join(", ", table.RomNames)}." : "")
              + (listed.Contains(rom, StringComparer.OrdinalIgnoreCase) ? "" : " It is not among the ROMs listed below.");
    }
    public IAsyncRelayCommand PlayCommand { get; }
    public IAsyncRelayCommand FixCommand { get; }
    public IAsyncRelayCommand ShowFolderCommand { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string? Status { get; set; }

    public bool HasStatus => !string.IsNullOrEmpty(Status);

    [ObservableProperty]
    public partial bool IsError { get; set; }

    /// <summary>True when the settings need the Visual Pinball program before anything can be played.</summary>
    [ObservableProperty]
    public partial bool NeedsProgram { get; set; }

    private async Task PlayAsync()
    {
        IsError = false;
        NeedsProgram = false;
        var program = _services.Settings.Read(settings => settings.VisualPinballPath);
        if (!await Task.Run(() => program is not null && VpxInstall.IsProgram(program)))
        {
            IsError = true;
            NeedsProgram = true;
            Status = string.IsNullOrWhiteSpace(program)
                ? "Choose your Visual Pinball program first."
                : "The Visual Pinball program set in the settings is not there anymore.";
            return;
        }

        if (!_services.TryBeginPlaying())
        {
            IsError = true;
            Status = "Visual Pinball is already running. Close it to play another table.";
            return;
        }

        Status = "Playing. Close Visual Pinball to come back here.";
        var started = DateTime.UtcNow;
        try
        {
            var exitCode = await Task.Run(() => _services.PlayTable(program!, _table.TablePath));

            // A program that is gone again within moments did not get as far as the table.
            var failed = exitCode != 0 && DateTime.UtcNow - started < TimeSpan.FromSeconds(5);
            IsError = failed;
            Status = failed ? $"Visual Pinball closed right away (exit code {exitCode})." : null;
        }
        catch (InvalidOperationException error)
        {
            IsError = true;
            Status = error.Message;
        }
        finally
        {
            _services.EndPlaying();
        }
    }
}
