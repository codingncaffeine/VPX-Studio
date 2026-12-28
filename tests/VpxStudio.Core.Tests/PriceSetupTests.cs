using VpxStudio.Core.Firmware;
using VpxStudio.Core.Library;
using VpxStudio.Tests.Shared;

namespace VpxStudio.Core.Tests;

/// <summary>The first setup of machines that have no menu for it: the prices of their coin slots are written into their memory.</summary>
public sealed class PriceSetupTests : IDisposable
{
    private const string Rom = "strngsci";
    private const int Size = 2094, PricesAt = 0x6BA;
    private static readonly byte[] Prices = [1, 1, 1, 1, 1, 1, 0, 0, 0];
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 9, 30, 0, TimeSpan.Zero);
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-test-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Program => Path.Combine(_root, "install", "VPinballX_BGFX");
    private string Pinmame => Path.Combine(_root, "Tables", "Sample", "pinmame");
    private string MemoryPath => Path.Combine(Pinmame, "nvram", Rom + ".nv");
    private string Work => Path.Combine(_root, "work");

    /// <summary>A memory the way the emulator leaves it when nobody has set the machine up: the prices are blank.</summary>
    private static byte[] Blank(byte with = 0xFF)
    {
        var memory = new byte[Size];
        memory.AsSpan(PricesAt - 40, 120).Fill(with);
        memory[7] = 9;
        return memory;
    }

    private LocalTable Table(byte[]? memory, string rom = Rom)
    {
        var plugin = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(Program)!, "plugins", "pinmame")).FullName;
        foreach (var library in new[] { "libpinmame.so", "pinmame64.dll", "libpinmame.dylib" })
        {
            File.WriteAllBytes(Path.Combine(plugin, library), []);
        }

        Directory.CreateDirectory(Path.Combine(Pinmame, "roms"));
        File.WriteAllBytes(Path.Combine(Pinmame, "roms", rom + ".zip"), []);
        TableFile.Write(Path.Combine(_root, "Tables", "Sample", "Sample v1.vpx"), $"LoadVPM \"01560000\", \"6803.vbs\", 3.02\r\nConst cGameName = \"{rom}\"\r\n");
        if (memory is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(MemoryPath)!);
            File.WriteAllBytes(MemoryPath, memory);
        }

        return TableScanner.Scan(Path.Combine(_root, "Tables")).Single();
    }

    /// <summary>Stands in for the machine: it makes a blank memory when it has none, and changes a little of it every time it runs.</summary>
    private sealed class Machine
    {
        /// <summary>What the machine does to its memory while it runs, besides counting the start.</summary>
        public Action<byte[]> Does { get; set; } = _ => { };
        public Action Meanwhile { get; set; } = () => { };
        public bool Starts { get; set; } = true;
        public int Runs { get; private set; }

        public async Task<IReadOnlyList<int>?> RunAsync(string library, string rom, string folder, IReadOnlyList<MachineStep> steps, CancellationToken cancel)
        {
            await Task.Yield();
            cancel.ThrowIfCancellationRequested();
            Runs++;
            Assert.True(File.Exists(Path.Combine(folder, "roms", rom + ".zip")));
            if (!Starts)
            {
                return null;
            }

            var path = Path.Combine(folder, "nvram", rom + ".nv");
            var memory = File.Exists(path) ? File.ReadAllBytes(path) : Blank();
            memory[3]++;
            Does(memory);
            File.WriteAllBytes(path, memory);
            Meanwhile();
            return [];
        }
    }

    private Task SetUp(LocalTable table, Machine machine, CancellationToken? cancel = null) =>
        FirstSetup.RunAsync(Program, table, Work, Now, machine.RunAsync, cancel ?? TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(0xFF)]
    [InlineData(0)]
    public async Task BlankPricesAreFilledInAndNothingElseIsTouched(byte blank)
    {
        var before = Blank(blank);
        var table = Table(before);
        Assert.True(FirstSetup.IsNeeded(Program, table));

        var machine = new Machine();
        await SetUp(table, machine);

        var after = File.ReadAllBytes(MemoryPath);
        Assert.Equal(Prices, after[PricesAt..(PricesAt + 9)]);
        Assert.Equal(before[..PricesAt], after[..PricesAt]);
        Assert.Equal(before[(PricesAt + 9)..], after[(PricesAt + 9)..]);
        Assert.False(FirstSetup.IsNeeded(Program, table));

        // The memory as it was is kept, and the copy the machine ran on is gone.
        Assert.Equal(before, File.ReadAllBytes(Directory.GetFiles(Path.Combine(Pinmame, "nvram", "before-changes")).Single()));
        Assert.Empty(Directory.GetFileSystemEntries(Work));
        Assert.Equal(1, machine.Runs);

        await Assert.ThrowsAsync<InvalidOperationException>(() => SetUp(table, machine));
    }

    [Fact]
    public async Task ATableThatWasNeverPlayedGetsAMemoryOfTheMachinesOwnMaking()
    {
        var table = Table(null);
        Assert.True(FirstSetup.IsNeeded(Program, table));

        var machine = new Machine();
        await SetUp(table, machine);

        var after = File.ReadAllBytes(MemoryPath);
        Assert.Equal(Prices, after[PricesAt..(PricesAt + 9)]);
        Assert.Equal(1, after[3]);
        Assert.Equal(2, machine.Runs);
        Assert.False(Directory.Exists(Path.Combine(Pinmame, "nvram", "before-changes")));
        Assert.False(FirstSetup.IsNeeded(Program, table));
    }

    [Fact]
    public async Task NothingChangesWhenTheMachineDoesNotKeepThePrices()
    {
        var before = Blank();
        var table = Table(before);

        var wiped = await Assert.ThrowsAsync<InvalidOperationException>(() => SetUp(table, new Machine { Does = memory => memory.AsSpan(PricesAt, 9).Fill(0xFF) }));
        Assert.Contains("nothing was changed", wiped.Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => SetUp(table, new Machine { Starts = false }));
        Assert.Equal(before, File.ReadAllBytes(MemoryPath));
        Assert.False(Directory.Exists(Path.Combine(Pinmame, "nvram", "before-changes")));
        Assert.Empty(Directory.GetFileSystemEntries(Work));
    }

    [Fact]
    public async Task ATablePlayedInTheMeantimeIsLeftAlone()
    {
        var table = Table(Blank());
        var played = Blank();
        played[5] = 1;
        await Assert.ThrowsAsync<InvalidOperationException>(() => SetUp(table, new Machine { Meanwhile = () => File.WriteAllBytes(MemoryPath, played) }));
        Assert.Equal(played, File.ReadAllBytes(MemoryPath));
    }

    [Fact]
    public async Task StoppingLeavesTheTableAsItWas()
    {
        var table = Table(Blank());
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SetUp(table, new Machine { Meanwhile = cancel.Cancel }, cancel.Token));
        Assert.Equal(Blank(), File.ReadAllBytes(MemoryPath));
        Assert.Empty(Directory.GetFileSystemEntries(Work));
    }

    [Fact]
    public void AMachineWithPricesOrOfAnotherSizeOrKindIsNotOfferedIt()
    {
        var priced = Blank();
        Prices.CopyTo(priced, PricesAt);
        Assert.False(FirstSetup.IsNeeded(Program, Table(priced)));

        // Prices of the owner's own choosing count as set up too.
        priced[PricesAt] = 2;
        priced[PricesAt + 2] = 0;
        Assert.False(FirstSetup.IsNeeded(Program, Table(priced)));
        Assert.False(FirstSetup.IsNeeded(Program, Table(new byte[Size - 1])));
    }

    [Fact]
    public void AnotherMachineIsNotOfferedIt()
    {
        Assert.False(FirstSetup.IsNeeded(Program, Table(null, "smpl_100")));
    }
}
