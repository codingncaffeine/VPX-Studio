namespace VpxStudio.Core.Media;

/// <summary>
/// The login ScreenScraper gives to a program, next to the one each user has. It is filled in by a file that is not in the
/// repository (ScreenScraperKey.Local.cs, see the README). Without it the app builds and works, and leaves ScreenScraper out.
/// </summary>
internal static partial class ScreenScraperKey
{
    static partial void Fill(ref string id, ref string password);

    public static (string Id, string Password) Read()
    {
        var (id, password) = ("", "");
        Fill(ref id, ref password);
        return (id, password);
    }
}
