using System.Net;
using Avalonia.Controls;
using VpxStudio.App.Services;
using VpxStudio.App.ViewModels;
using VpxStudio.App.Views;
using VpxStudio.Core.Catalog;
using VpxStudio.Tests.Shared;

namespace VpxStudio.App.Tests;

public sealed class ArtKeeperTests
{
    private static readonly byte[] Png = [0x89, .. "PNG\r\n"u8, 0x1A, 0x0A, 1, 2, 3, 4];

    private static string Name(int number) => $"Sample Table {number:0000} ({(number % 2 == 0 ? "Northwind" : "Eastwick")} {1970 + number})";

    private static Rig Start()
    {
        var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        rig.Host.Answer = uri => uri.Host != "art.example" ? null
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(uri.AbsolutePath.EndsWith(".mp4", StringComparison.Ordinal) ? StandInVideo.Clip : Png) };
        rig.Services.LoadMedia = cancel => MediaIndex.LoadAsync(new MemoryStream("""
            { "g1": { "wheel": "https://art.example/w.png", "1k": { "table_video": "https://art.example/t.mp4" } }, "g2": { "wheel": "https://art.example/w.png" } }
            """u8.ToArray()), cancel);
        Add(rig, 1);
        return rig;
    }

    private static void Add(Rig rig, int number) => rig.AddTable($"table {number}", Name(number) + ".vpx", "Sub Table_Init\r\nEnd Sub\r\n");

    private static List<string> Media(Rig rig) => rig.Installed().Where(file => file.Contains("medias", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList();

    [Fact]
    public Task TheyArriveWhenTheAppStartsAndWhenATableIsAdded() => Ui.Run(() =>
    {
        using var rig = Start();
        rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => Media(rig).Count == 2, 20));
        Assert.Equal([$"table 1/medias/(Playfield) {Name(1)}.mp4", $"table 1/medias/(Wheel) {Name(1)}.png"], Media(rig));

        Add(rig, 2);
        Ui.Wait(rig.Services.RefreshLibrary());
        Assert.True(Ui.PumpUntil(() => Media(rig).Contains($"table 2/medias/(Wheel) {Name(2)}.png"), 20));
        Assert.True(Ui.PumpUntil(() => rig.Services.Pictures.Text is null));
    });

    [Fact]
    public Task VideosAreLeftOutWhenNothingCanPlayThem() => Ui.Run(() =>
    {
        using var rig = Start();
        rig.PlaysVideos = false;
        rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => Media(rig).Count > 0, 20));
        Ui.Pump(0.5);
        Assert.Equal([$"table 1/medias/(Wheel) {Name(1)}.png"], Media(rig));
    });

    [Fact]
    public Task NothingIsDownloadedOntoAFullDrive() => Ui.Run(() =>
    {
        using var rig = Start();
        rig.HasRoom = false;
        rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => rig.Services.Library.GameCount == 1));
        Ui.Pump(0.8);
        Assert.Empty(Media(rig));
    });

    [Fact]
    public Task TheyCanBeTurnedOffAndOnInTheSettings() => Ui.Run(() =>
    {
        using var rig = Start();
        rig.Settings.Update(settings => settings.SkipPictures = true);
        rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => rig.Services.Library.GameCount == 1));
        Ui.Pump(0.8);
        Assert.Empty(Media(rig));

        var window = Ui.Show(new SettingsWindow { DataContext = new SettingsViewModel(rig.Services, SettingsTab.VisualPinball), Width = 620, Height = 760 });
        Ui.Pump(0.2);
        MachineSettingsWindowTests.Picture(window, "settings-pictures");
        var box = window.FindControl<CheckBox>("GetPicturesBox")!;
        Assert.False(box.IsChecked);
        Ui.Click(window, box);
        Assert.True(Ui.PumpUntil(() => Media(rig).Count == 2, 20));
        Assert.False(rig.Settings.Read(settings => settings.SkipPictures));
        Ui.Click(window, box);
        Assert.True(Ui.PumpUntil(() => rig.Settings.Read(settings => settings.SkipPictures)));
    });
}
