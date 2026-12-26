using System.Text.Json;

namespace VpxStudio.Tests.Shared;

/// <summary>
/// A made-up machine with a map in the published format and a memory file to go with it: 64 bytes of memory at
/// 1000 hex, then what the emulator adds. Its settings sit under sums and copies, as the real ones do.
/// </summary>
internal static class StandInMachine
{
    public const string Rom = "smpl_100";

    /// <summary>Writes the maps into a stand-in Visual Pinball install.</summary>
    public static void WriteMaps(string program, params string[] roms)
    {
        var folder = Path.Combine(Path.GetDirectoryName(program)!, "plugins", "pinmame", "memmaps");
        Directory.CreateDirectory(Path.Combine(folder, "maps"));
        Directory.CreateDirectory(Path.Combine(folder, "platforms"));
        var index = new Dictionary<string, string> { ["_note"] = "made up" };
        foreach (var rom in roms.Length == 0 ? [Rom] : roms)
        {
            index[rom] = "maps/sample.map.json";
        }

        File.WriteAllText(Path.Combine(folder, "index.json"), JsonSerializer.Serialize(index));
        File.WriteAllText(Path.Combine(folder, "platforms", "sample.json"), Platform);
        File.WriteAllText(Path.Combine(folder, "maps", "sample.map.json"), Map);
    }

    public const string Platform = """
        { "endian": "big", "memory_layout": [
          { "label": "RAM", "address": "0x0000", "size": "0x0800", "type": "ram" },
          { "label": "NVRAM", "address": "0x1000", "size": 64, "type": "nvram" } ] }
        """;

    /// <summary>
    /// Records of a value and its check byte from 1000, a 16-bit sum over 1010 to 101F, three copies of 8 bytes
    /// from 1020, and a setting at 1038 that nothing guards.
    /// </summary>
    public const string Map = """
        { "_fileformat": 0.9,
          "_metadata": { "platform": "sample",
            "values": { "no_yes": [ "NO", "YES" ] },
            "validation": {
              "checksum": [
                { "label": "Records {#}", "start": "0x1000", "length": 2, "complement": true, "repeat": { "count": 4, "step": 2 } },
                { "label": "Block", "start": "0x1010", "end": "0x101F", "bits": 16, "complement": true } ],
              "mirror": [ { "length": 8, "offsets": [ "0x1020", "0x1028", "0x1030" ] } ] } },
          "game_state": { "volume": { "label": "Master Volume", "encoding": "int", "start": "0x1000", "min": 0, "max": 63, "default": 40 },
            "scores": [
              { "label": "Player 1", "start": "0x1039", "length": 3, "encoding": "bcd", "scale": 10 },
              { "label": "Player 2", "start": "0x103C", "encoding": "bcd", "scale": 10 } ],
            "game_over": { "label": "Game Over", "start": "0x103D", "encoding": "bool" } },
          "high_scores": [
            { "label": "First", "initials": { "start": "0x100C", "length": 3, "encoding": "ch" }, "score": { "start": "0x1008", "length": 2, "encoding": "bcd", "scale": 1000 } },
            { "label": "Second", "score": { "start": "0x100A", "length": 2, "encoding": "bcd", "scale": 1000 } },
            { "label": "Buy-In Score #1", "score": { "start": "0x1008", "length": 2, "encoding": "bcd", "scale": 7 } } ],
          "audits": {
            "B.3 Standard Audits": { "01": { "label": "Games Started", "start": "0x103E", "encoding": "int" } },
            "B.4 Feature Audits": { "01": { "label": "WOZZLE LANES", "start": "0x103F", "encoding": "int" } } },
          "adjustments": {
            "_notes": "made up",
            "A.1 Standard Adjustments": {
              "01": { "label": "Balls Per Game", "encoding": "int", "start": "0x1002", "min": 1, "max": 10, "default": 3 },
              "02": { "label": "Free Play", "encoding": "enum", "start": "0x1004", "values": "no_yes", "default": 0 },
              "03": { "label": "Max E.B. Per B.I.P.", "encoding": "int", "start": "0x1010", "length": 2, "min": 0, "max": 10, "default": 0, "special_values": { "0": "OFF" } },
              "04": { "label": "Grand Champion Score", "encoding": "int", "start": 4114, "length": 4, "min": 1000000, "max": 900000000, "multiple_of": 1000000, "default": 75000000 },
              "05": { "label": "GI Power Saver", "encoding": "int", "start": "0x1016", "min": 1, "max": 60, "units": "minutes", "default": 15 },
              "06": { "label": "???", "encoding": "int", "start": "0x1017", "min": 0, "max": 5 } },
            "A.2 Feature Adjustments": {
              "01": { "label": "Wozzle Kick Style", "encoding": "enum", "start": "0x1018", "values": [ "EXTRA EASY", "HARD" ], "default": 1 },
              "02": { "label": "First Replay Level", "encoding": "bcd", "start": "0x1020", "length": 2, "scale": 100000 },
              "03": { "label": "Loose Setting", "encoding": "int", "start": "0x1038", "min": 0, "max": 5 },
              "04": { "label": "Working Memory", "encoding": "int", "start": "0x0010", "min": 0, "max": 5 } } } }
        """;

    /// <summary>The machine's memory as it left the factory, with every sum right.</summary>
    public static byte[] Memory()
    {
        var data = new byte[64 + 46];
        (data[0], data[2], data[4], data[6]) = (40, 3, 0, 9);
        for (var record = 0; record < 8; record += 2)
        {
            data[record + 1] = (byte)~data[record];
        }

        (data[0x12], data[0x13], data[0x14], data[0x15]) = (0x04, 0x78, 0x68, 0xC0);
        (data[0x16], data[0x18]) = (15, 1);
        var sum = 0;
        for (var at = 0x10; at < 0x1E; at++)
        {
            sum += data[at];
        }

        (data[0x1E], data[0x1F]) = ((byte)(~sum >> 8), (byte)~sum);
        foreach (var copy in new[] { 0x20, 0x28, 0x30 })
        {
            (data[copy], data[copy + 1]) = (0x01, 0x50);
        }

        return data;
    }

    /// <summary>The machine's memory after some games: the last one's score in tens, and what was counted since it left the factory.</summary>
    public static byte[] MemoryAfter(int tens, byte games, byte lanes = 0, bool over = true, byte secondInTens = 0)
    {
        var data = Memory();
        static byte Digits(int two) => (byte)((two / 10 * 16) + (two % 10));
        (data[0x39], data[0x3A], data[0x3B]) = (Digits(tens / 10000 % 100), Digits(tens / 100 % 100), Digits(tens % 100));
        (data[0x3C], data[0x3D], data[0x3E], data[0x3F]) = (Digits(secondInTens), over ? (byte)1 : (byte)0, games, lanes);
        return data;
    }

    /// <summary>Puts two scores on the machine's own list, in thousands.</summary>
    public static byte[] WithList(byte[] memory, int first, int second, string leader = "")
    {
        System.Text.Encoding.ASCII.GetBytes(leader).CopyTo(memory, 12);
        static byte Digits(int two) => (byte)((two / 10 * 16) + (two % 10));
        (memory[8], memory[9], memory[10], memory[11]) = (Digits(first / 100), Digits(first % 100), Digits(second / 100), Digits(second % 100));
        return memory;
    }

    /// <summary>A script for a table with the machine's ROM and, when asked for, a form for the switches on its board.</summary>
    public static string Script(bool withForm = false, string hardware = "de.vbs") =>
        $"LoadVPM \"01560000\", \"{hardware}\", 3.02\r\nConst cGameName = \"{Rom}\"\r\n" + (withForm ? Form : "");

    public const string Form = """
        ' the switches
        Set vpmShowDips = GetRef("editDips")
        Sub editDips
          Dim vpmDips : Set vpmDips = New cvpmDips
          With vpmDips
            .AddForm 700,400,"Sample - DIP switches"
            .AddFrame 2,4,190,"Left Coin Chute (Coins/Credit)",&H0000001F,Array("4/1",&H0000000D,"2/1",&H0000000A,"1/1",&H00000000,"1/2",&H00000010) 'Dip 1-5
            .AddFrame 2,80,190,"Maximum credits",49152,Array("8 credits",0,"10 credits",32768,_
              "15 credits",&H00004000,"20 credits",49152)
            .AddFrame 2,90,190,"Attract tune",&H00000040,Array("On",&H00000040,"Off",0)
            .AddFrameExtra 2,99,190,"Left Coin Chute (Coins/Credit)",&H0c,Array("Off",0,"10s",&H4)
            '.AddFrame 2,90,190,"Commented out",&H00000020,Array("a",0,"b",&H00000020)
            .AddFrame 2,95,190,"Worked out",&H00000080,Array("a",0,"b",2^7)
            .AddChk 2,316,100,Array("Match feature",&H02000000)
            .ViewDips
          End With
        End Sub
        """;
}
