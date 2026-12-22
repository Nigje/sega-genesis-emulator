using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.RegularExpressions;
using SegaGenisius.GenisiusEngine;

namespace SegaGenisius.Emulator;

internal sealed record CartridgeImage(byte[] Rom, string Title, bool IsPal)
{
    private const int MaxRomSize = 0x400000;

    public static CartridgeImage Load(string? path)
    {
        byte[] rom = path is null ? CreateDemo() : ReadCartridgeFile(path);
        uint reset = BinaryPrimitives.ReadUInt32BigEndian(rom.AsSpan(4)) & 0xFFFFFF;
        if (reset < 8 || reset >= rom.Length - 1 || (reset & 1) != 0)
            throw new InvalidDataException($"Invalid 68000 reset vector: ${reset:X6}.");

        using var loader = new GameLoader();
        loader.LoadRom(rom, loadAssets: false);
        string title = path is null ? "Built-in demo" : Regex.Replace(loader.GameTitle, @"\s+", " ");
        return new CartridgeImage(rom, title, loader.Region == "Europe");
    }

    private static byte[] ReadCartridgeFile(string path)
    {
        if (!Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var file = File.OpenRead(path);
            return ReadRom(file, file.Length);
        }

        using ZipArchive archive = ZipFile.OpenRead(path);
        ZipArchiveEntry[] entries = archive.Entries.Where(entry =>
            Path.GetExtension(entry.Name).ToLowerInvariant() is ".bin" or ".md" or ".gen").ToArray();
        if (entries.Length != 1)
            throw new InvalidDataException("A ROM ZIP must contain exactly one .bin, .md, or .gen cartridge.");
        using Stream data = entries[0].Open();
        return ReadRom(data, entries[0].Length);
    }

    private static byte[] ReadRom(Stream stream, long length)
    {
        if (length is < 8 or > MaxRomSize)
            throw new InvalidDataException("The cartridge must contain between 8 bytes and 4 MiB.");
        var rom = new byte[(int)length];
        stream.ReadExactly(rom);
        return rom;
    }

    private static byte[] CreateDemo()
    {
        const int resetAddress = 0x200;
        var rom = new byte[0x300];
        BinaryPrimitives.WriteUInt32BigEndian(rom, 0x00FFFF00);
        BinaryPrimitives.WriteUInt32BigEndian(rom.AsSpan(4), resetAddress);

        ushort[] program =
        [
            0x33FC, 0x8144, 0x00C0, 0x0004,         // Enable the display.
            0x23FC, 0xC000, 0x0000, 0x00C0, 0x0004, // Select CRAM entry zero.
            0x33FC, 0x0800, 0x00C0, 0x0000,         // Set the backdrop color.
            0x5280, 0x60FC                          // Increment D0 in a loop.
        ];
        for (int i = 0; i < program.Length; i++)
            BinaryPrimitives.WriteUInt16BigEndian(rom.AsSpan(resetAddress + i * 2), program[i]);
        return rom;
    }
}
