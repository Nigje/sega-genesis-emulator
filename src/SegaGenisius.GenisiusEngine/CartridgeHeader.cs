using System.Globalization;
using System.Text;

namespace SegaGenisius.GenisiusEngine;

internal sealed record CartridgeHeader(string Title, string Region, int VersionMajor, int VersionMinor)
{
    private const int MinimumRomSize = 0x200;
    private const int TitleLength = 48;
    private const int Japan = 1;
    private const int Usa = 4;
    private const int Europe = 8;

    public static CartridgeHeader Read(ReadOnlySpan<byte> rom)
    {
        if (rom.Length < MinimumRomSize || !rom.Slice(0x100, 4).SequenceEqual("SEGA"u8))
            return new CartridgeHeader("Unknown", "Unknown", 0, 0);

        string overseas = ReadField(rom, 0x150, TitleLength);
        string domestic = ReadField(rom, 0x120, TitleLength);
        string title = overseas.Length != 0 ? overseas : domestic.Length != 0 ? domestic : "Unknown";
        string region = ReadRegion(ReadField(rom, 0x1F0, 16).ToUpperInvariant());

        string serial = ReadField(rom, 0x180, 14);
        if (serial.Length >= 3 && serial[^3] == '-')
        {
            int.TryParse(serial.AsSpan(serial.Length - 2, 1), out int major);
            int.TryParse(serial.AsSpan(serial.Length - 1, 1), out int minor);
            return new CartridgeHeader(title, region, major, minor);
        }
        return new CartridgeHeader(title, region, 0, 0);
    }

    private static string ReadField(ReadOnlySpan<byte> rom, int offset, int width)
    {
        ReadOnlySpan<byte> field = rom.Slice(offset, width);
        int terminator = field.IndexOf((byte)0);
        if (terminator >= 0)
            field = field[..terminator];
        return Encoding.ASCII.GetString(field).Trim();
    }

    private static string ReadRegion(string region)
    {
        // A single E represents the letter-coded European region.
        int mask;
        if (region.Length == 1 && region != "E" &&
            int.TryParse(region, NumberStyles.HexNumber, null, out int encoded))
        {
            mask = encoded;
        }
        else
        {
            mask = (region.Contains('J') ? Japan : 0) |
                   (region.Contains('U') ? Usa : 0) |
                   (region.Contains('E') ? Europe : 0);
        }

        if ((mask & Usa) != 0) return "USA";
        if ((mask & Japan) != 0) return "Japan";
        if ((mask & Europe) != 0) return "Europe";
        return "Unknown";
    }
}
