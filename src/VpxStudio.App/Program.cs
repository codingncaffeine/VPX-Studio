using Avalonia;

namespace VpxStudio.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Any(arg => arg is "--version" or "-V"))
        {
            Console.WriteLine($"VPX Studio {typeof(Program).Assembly.GetName().Version?.ToString(3)}");
            return 0;
        }

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
