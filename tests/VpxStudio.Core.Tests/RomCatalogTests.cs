using VpxStudio.Core.Catalog;
using VpxStudio.Core.Library;

namespace VpxStudio.Core.Tests;

public sealed class RomCatalogTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-test-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Program => Path.Combine(_root, "install", "VPinballX_BGFX");

    private RomCatalog Load(string json)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(RomCatalog.PathFor(Program))!);
        File.WriteAllText(RomCatalog.PathFor(Program), json);
        return RomCatalog.Load(Program);
    }

    private RomCatalog Sample() => Load("""
        { "format": "pinmame-driver-catalog", "drivers": [
          { "id": "comet_l4", "description": "Comet Chasers (L-4)", "manufacturer": "Northwind", "year": "1987", "root_driver": "comet_l4" },
          { "id": "comet_l3", "description": "Comet Chasers (L-3)", "manufacturer": "Northwind", "year": "1987", "clone_of": "comet_l4", "root_driver": "comet_l4" },
          { "id": "COMET_P1", "description": "Comet Chasers (Prototype 1)", "manufacturer": "Northwind", "year": "1986", "clone_of": "comet_l4", "root_driver": "comet_l4" },
          { "id": "harbor_320", "description": "Adventures of Harbor and Lighthouse, The (3.20)", "manufacturer": "Eastwick Games", "year": "1993", "root_driver": "harbor_320" },
          { "id": "harbor_130", "description": "Adventures of Harbor and Lighthouse, The (1.30)", "manufacturer": "Eastwick Games", "year": "1993", "clone_of": "harbor_320", "root_driver": "harbor_320" },
          { "id": "orch_170h", "description": "Orchard Fever (V1.70.0)", "manufacturer": "Original", "year": "2026", "root_driver": "orch_170h" },
          { "id": "orch_170hc", "description": "Orchard Fever (V1.70.0) (Colored MOD)", "manufacturer": "Original", "year": "2026", "clone_of": "orch_170h", "root_driver": "orch_170h" },
          { "id": "comet_x", "description": "Comet Chasers (1.0)", "manufacturer": "Somebody Else", "year": "1999", "root_driver": "comet_x" },
          { "description": "an entry with no name is passed over" }
        ] }
        """);

    [Fact]
    public async Task ARomTheGameIsKnownToUseBringsTheWholeFamilyParentFirstThenNewestNames()
    {
        var emulator = Sample();
        var game = (await Tests.Sample.CatalogAsync()).Find("g-comet")!;

        Assert.Equal(8, emulator.Count);
        Assert.Equal("Comet Chasers (L-3)", emulator.Find("COMET_L3")!.Description);
        Assert.Null(emulator.Find("missing"));
        Assert.Equal(["comet_l4", "comet_p1", "comet_l3"], emulator.For(game, ["comet_l3"]).Select(set => set.Id));
    }

    [Fact]
    public async Task WithoutAKnownRomTheMachineIsFoundByItsNameAndMaker()
    {
        var emulator = Sample();
        var catalog = await Tests.Sample.CatalogAsync();

        // The other maker's machine of the same name is not this game.
        Assert.Equal(["comet_l4", "comet_p1", "comet_l3"], emulator.For(catalog.Find("g-comet")!, []).Select(set => set.Id));

        // "…, The" at the end of the emulator's name, and a note after the version, do not get in the way.
        Assert.Equal(["harbor_320", "harbor_130"], emulator.For(catalog.Find("g-harbor")!, []).Select(set => set.Id));
        Assert.Equal(["orch_170h", "orch_170hc"], emulator.For(catalog.Find("g-orchard")!, []).Select(set => set.Id));

        // The sequel is another machine, and the emulator has none of it.
        Assert.Empty(emulator.For(catalog.Find("g-comet2")!, []));
        Assert.Empty(emulator.For(new CatalogGame { Id = "x", Name = "Comet Chaser", Manufacturer = "Northwind" }, []));

        // An edition the list adds in brackets is set aside when the full name finds nothing.
        Assert.Equal(["comet_l4", "comet_p1", "comet_l3"], emulator.For(new CatalogGame { Id = "x", Name = "Comet Chasers (Pro)", Manufacturer = "Northwind" }, []).Select(set => set.Id));
        Assert.Empty(emulator.For(new CatalogGame { Id = "x", Name = "Comet Chasers", Manufacturer = "" }, []));
    }

    [Fact]
    public void AShortNameFindsTheRomsWhoseNamesBeginWithIt()
    {
        var emulator = Sample();

        Assert.Equal(["harbor_320", "harbor_130"], emulator.NamedLike("Harbor").Select(set => set.Id));
        Assert.Empty(emulator.NamedLike("harb"));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("[]")]
    [InlineData("""{ "drivers": "none" }""")]
    [InlineData("""{ "drivers": [ 5, "text", [], { "id": 7 } ] }""")]
    public void AnInstallWithoutAReadableListGivesAnEmptyOne(string content)
    {
        Assert.Equal(0, Load(content).Count);
        Assert.Equal(0, RomCatalog.Load(Path.Combine(_root, "nowhere", "VPinballX_BGFX")).Count);
        Assert.Equal(0, RomCatalog.Load(null).Count);
    }

    [Theory]
    [InlineData("LoadVPM \"1\", \"de.vbs\", 3\nConst cGameName = \"abc\"", "VPinMAME")]
    [InlineData("Set Controller = CreateObject(\"VPinMAME.Controller\")", "VPinMAME")]
    [InlineData("Set Controller = CreateObject( \"Other.Controller\" )", "Other")]
    [InlineData("' Set Controller = CreateObject(\"Other.Controller\")\nSet B2S = CreateObject(\"B2S.Server\")", null)]
    [InlineData("Sub Table_Init\nEnd Sub", null)]
    public void TheEmulatorATableUsesIsReadFromItsScript(string script, string? emulator)
    {
        Assert.Equal(emulator, VpxFile.EmulatorIn(script));
    }
}
