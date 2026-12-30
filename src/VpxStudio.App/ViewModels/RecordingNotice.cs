using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using VpxStudio.Core.Recording;

namespace VpxStudio.App.ViewModels;

/// <summary>Says over the table that a recording has started or ended, for a moment. Nothing stays on the screen while it goes on.</summary>
public sealed partial class RecordingNotice : ObservableObject
{
    private readonly DispatcherTimer _timer = new();

    public RecordingNotice()
    {
        _timer.Tick += (_, _) => Clear();
    }

    [ObservableProperty]
    public partial bool IsShowing { get; private set; }

    [ObservableProperty]
    public partial string Text { get; private set; } = "";

    /// <summary>True for the red dot of a recording that is going on.</summary>
    [ObservableProperty]
    public partial bool IsRecording { get; private set; }

    public void Show(RecordingNews news)
    {
        IsRecording = news.State == RecordingState.Started;
        Text = news.State switch
        {
            RecordingState.Started => "Recording started",
            RecordingState.Stopped => "Recording stopped",
            RecordingState.Saved => "Recording stopped and saved",
            _ => news.Text ?? "The recording failed.",
        };
        IsShowing = true;
        _timer.Stop();
        _timer.Interval = TimeSpan.FromSeconds(news.State == RecordingState.Failed ? 8 : 4);
        _timer.Start();
    }

    public void Clear()
    {
        _timer.Stop();
        IsShowing = false;
    }
}
