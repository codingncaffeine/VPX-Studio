using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

[assembly: AssemblyFixture(typeof(VpxStudio.App.Tests.UiSessionFixture))]

namespace VpxStudio.App.Tests;

/// <summary>Starts the headless app session once, before the first test of the assembly.</summary>
public sealed class UiSessionFixture : IAsyncLifetime
{
    public ValueTask InitializeAsync() => new(Ui.Run(() => 0));

    public ValueTask DisposeAsync() => default;
}

/// <summary>The headless platform's app: the real styles and resources, no window opened by the app itself.</summary>
public sealed class HeadlessApp : App
{
    public override void OnFrameworkInitializationCompleted()
    {
    }
}

public static class HeadlessEntry
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<HeadlessApp>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

/// <summary>The app on Avalonia's headless platform: the real window, drawn for real, nothing on anybody's desktop.</summary>
internal static class Ui
{
    private static readonly Lazy<HeadlessUnitTestSession> Session = new(() =>
        HeadlessUnitTestSession.StartNew(typeof(HeadlessEntry), AvaloniaTestIsolationLevel.PerAssembly));

    private static readonly List<Window> Opened = [];

    /// <summary>Runs a test's body on the session's thread and closes the windows it leaves open.</summary>
    public static Task<T> Run<T>(Func<T> body) => Session.Value.Dispatch(() =>
    {
        try
        {
            return body();
        }
        finally
        {
            foreach (var window in Opened.ToList())
            {
                window.Close();
            }

            Opened.Clear();
            Pump(0.05);
        }
    }, TestContext.Current.CancellationToken);

    public static Task Run(Action body) => Run(() =>
    {
        body();
        return 0;
    });

    public static T Show<T>(T window)
        where T : Window
    {
        Opened.Add(window);
        window.Show();
        window.Activate();
        Pump(0.1);
        return window;
    }

    /// <summary>Lets the app work (its dispatcher and render timer) for a while.</summary>
    public static void Pump(double seconds)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        do
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Thread.Sleep(10);
        }
        while (DateTime.UtcNow < until);
    }

    /// <summary>Pumps until <paramref name="done"/> holds or <paramref name="seconds"/> pass; returns whether it held.</summary>
    public static bool PumpUntil(Func<bool> done, double seconds = 5)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < until)
        {
            if (done())
            {
                return true;
            }

            Pump(0.03);
        }

        return done();
    }

    /// <summary>Clicks the middle of a control the way a mouse would.</summary>
    public static void Click(Window window, Control control)
    {
        // The app works between the press and the release too, and a button that moves away then is not clicked. Then it
        // is clicked where it is now. One that can't be pressed is left alone.
        var clicked = false;
        void Note(object? sender, RoutedEventArgs e) => clicked = true;
        control.AddHandler(Button.ClickEvent, Note, RoutingStrategies.Direct | RoutingStrategies.Bubble, handledEventsToo: true);
        try
        {
            for (var tries = 0; tries < 5 && !clicked; tries++)
            {
                var point = ClickOnce(window, control);
                if (clicked || control is not Button button || MiddleOf(window, control) is not { } now)
                {
                    break;
                }

                // A button that can be pressed and was not has had something in the way for a moment, a tip that came up
                // under the pointer for one. The pointer goes away and comes back, and the press is made again.
                if (now == point)
                {
                    if (!button.IsEffectivelyEnabled)
                    {
                        break;
                    }

                    window.MouseMove(new Point(1, 1));
                    Pump(0.1);
                }
            }
        }
        finally
        {
            control.RemoveHandler(Button.ClickEvent, Note);
        }
    }

    private static Point? MiddleOf(Window window, Control control) => control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window);

    private static Point ClickOnce(Window window, Control control)
    {
        // Something the app shows meanwhile can move the control, so the click waits until it has stayed where it is.
        Point? before;
        var tries = 0;
        do
        {
            control.BringIntoView();
            Pump(0.03);
            before = MiddleOf(window, control);
            Pump(0.03);
        }
        while (before != MiddleOf(window, control) && ++tries < 50);

        var point = before ?? throw new InvalidOperationException("The control is not in the window.");
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Pump(0.05);
        return point;
    }

    /// <summary>Waits for work running off the window's thread, keeping the window alive meanwhile.</summary>
    public static T Wait<T>(Task<T> task, double seconds = 10)
    {
        Assert.True(PumpUntil(() => task.IsCompleted, seconds), "The work did not finish in time.");
        return task.GetAwaiter().GetResult();
    }

    public static void Wait(Task task, double seconds = 10)
    {
        Assert.True(PumpUntil(() => task.IsCompleted, seconds), "The work did not finish in time.");
        task.GetAwaiter().GetResult();
    }

    /// <summary>The controls of a kind that the user can see.</summary>
    public static List<T> Shown<T>(this Visual root, string? withClass = null)
        where T : Control =>
        root.All<T>(withClass).Where(control => control.IsEffectivelyVisible).ToList();

    public static List<string?> ShownTexts(this Visual root) =>
        root.Shown<TextBlock>().Select(text => text.Text).ToList();

    public static IEnumerable<T> All<T>(this Visual root, string? withClass = null)
        where T : Control =>
        root.GetVisualDescendants().OfType<T>().Where(control => withClass is null || control.Classes.Contains(withClass));
}
