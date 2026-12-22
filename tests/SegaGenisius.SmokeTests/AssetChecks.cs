using SegaGenisius.GenisiusEngine;
using SegaGenisius.GenisiusEngine.Formats;
using static SmokeAssert;

internal static class AssetChecks
{
    public static void CheckBitmap()
    {
        var picture = new GenisiusBmp(3, 1, [0x12, 0x30]);
        byte[] file = new byte[16];
        picture.Save(file);
        GenisiusBmp decoded = GenisiusBmp.Load(file);
        Equal(4, decoded.BitDepth, "Bitmap depth survives round trip");
        Equal(true, decoded.Pixels.SequenceEqual(picture.Pixels), "Odd-width bitmap round trip");
    }

    public static void CheckCartridgeHeader()
    {
        using var loader = new GameLoader();
        byte[] rom = new byte[0x200];
        "SEGA"u8.CopyTo(rom.AsSpan(0x100));
        " Domestic "u8.CopyTo(rom.AsSpan(0x120));
        " Overseas "u8.CopyTo(rom.AsSpan(0x150));
        "GM SAMPLE-12"u8.CopyTo(rom.AsSpan(0x180));
        "JUE"u8.CopyTo(rom.AsSpan(0x1F0));
        loader.LoadRom(rom);
        Equal("Overseas", loader.GameTitle, "Overseas title is preferred and trimmed");
        Equal("USA", loader.Region, "Combined region favors USA");
        Equal(1, loader.VersionMajor, "Header version major");
        Equal(2, loader.VersionMinor, "Header version minor");

        rom.AsSpan(0x150, 48).Clear();
        rom.AsSpan(0x1F0, 16).Clear();
        "E"u8.CopyTo(rom.AsSpan(0x1F0));
        loader.LoadRom(rom);
        Equal("Domestic", loader.GameTitle, "Missing overseas title falls back to domestic title");
        Equal("Europe", loader.Region, "Letter E selects Europe");

        loader.LoadRom([]);
        Equal("Unknown", loader.GameTitle, "Short cartridge clears the previous title");
        Equal("Unknown", loader.Region, "Short cartridge clears the previous region");
        Equal(0, loader.VersionMajor, "Short cartridge clears the previous version");
    }
}
