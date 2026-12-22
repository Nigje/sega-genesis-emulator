using System.Buffers.Binary;
using SegaGenisius.GenisiusEngine.Compression;

namespace SegaGenisius.GenisiusEngine.Formats;

public sealed class GenisiusBmp
{
    private const int HeaderSize = 12;
    public int Width { get; }
    public int Height { get; }
    public int BitDepth { get; }
    public byte[] Pixels { get; }
    public byte[] Palette { get; }

    public GenisiusBmp(int width, int height, byte[] pixels, byte[]? palette = null)
        : this(width, height, palette == null ? 4 : 8, pixels, palette ?? Array.Empty<byte>())
    {
    }

    private GenisiusBmp(int width, int height, int bitDepth, byte[] pixels, byte[] palette)
    {
        int count = PixelCount(width, height);
        if (pixels.Length != (bitDepth == 4 ? (count + 1) / 2 : count))
            throw new ArgumentException("Pixel data does not match the bitmap dimensions.", nameof(pixels));
        Width = width;
        Height = height;
        BitDepth = bitDepth;
        Pixels = pixels;
        Palette = palette;
    }

    private static int PixelCount(int width, int height)
    {
        if (width is < 1 or > ushort.MaxValue || height is < 1 or > ushort.MaxValue || (long)width * height > 16_777_216)
            throw new ArgumentException("Invalid bitmap dimensions.");
        return width * height;
    }

    public static GenisiusBmp Load(ReadOnlySpan<byte> data)
    {
        if (data.Length < HeaderSize || !(data[..2].SequenceEqual("BM"u8) || data[..2].SequenceEqual("BG"u8) || data[..2].SequenceEqual("GB"u8)))
            throw new ArgumentException("Invalid Genisius bitmap header.", nameof(data));

        int width = BinaryPrimitives.ReadUInt16LittleEndian(data[2..]);
        int height = BinaryPrimitives.ReadUInt16LittleEndian(data[4..]);
        int count = PixelCount(width, height);
        int bitDepth = data[6];
        int paletteSize = BinaryPrimitives.ReadUInt16LittleEndian(data[8..]);
        int offset = BinaryPrimitives.ReadUInt16LittleEndian(data[10..]);
        if (bitDepth is not (4 or 8) || offset < HeaderSize + paletteSize || offset > data.Length)
            throw new ArgumentException("Invalid Genisius bitmap layout.", nameof(data));

        byte[] palette = data.Slice(HeaderSize, paletteSize).ToArray();
        int planeSize = (count + 7) / 8;
        int expected = bitDepth == 4 ? planeSize * 4 : count;
        ReadOnlySpan<byte> payload = data[offset..];
        byte[] decoded = data[7] switch
        {
            0 when payload.Length >= expected => payload[..expected].ToArray(),
            1 => GenisiusLz77.Decompress(payload, expected),
            2 => GenisiusLz77.DecompressRle(payload, expected),
            _ => throw new ArgumentException("Invalid Genisius bitmap payload.", nameof(data))
        };
        if (decoded.Length != expected)
            throw new ArgumentException("Truncated Genisius pixel data.", nameof(data));

        byte[] pixels = decoded;
        if (bitDepth == 4)
        {
            pixels = new byte[(count + 1) / 2];
            for (int i = 0; i < count; i++)
            {
                int value = 0;
                for (int plane = 0; plane < 4; plane++)
                    value |= ((decoded[plane * planeSize + i / 8] >> (7 - (i & 7))) & 1) << plane;
                pixels[i / 2] |= (byte)(value << ((i & 1) == 0 ? 4 : 0));
            }
        }
        return new GenisiusBmp(width, height, bitDepth, pixels, palette);
    }

    public void Save(Span<byte> buffer)
    {
        int count = Width * Height;
        int planeSize = (count + 7) / 8;
        int offset = HeaderSize + Palette.Length;
        int length = BitDepth == 4 ? planeSize * 4 : Pixels.Length;
        if (offset > ushort.MaxValue || buffer.Length < offset + length)
            throw new ArgumentException("Buffer too small for the bitmap.", nameof(buffer));

        "GB"u8.CopyTo(buffer);
        BinaryPrimitives.WriteUInt16LittleEndian(buffer[2..], (ushort)Width);
        BinaryPrimitives.WriteUInt16LittleEndian(buffer[4..], (ushort)Height);
        buffer[6] = (byte)BitDepth;
        buffer[7] = 0;
        BinaryPrimitives.WriteUInt16LittleEndian(buffer[8..], (ushort)Palette.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(buffer[10..], (ushort)offset);
        Palette.CopyTo(buffer[HeaderSize..]);
        Span<byte> payload = buffer.Slice(offset, length);
        if (BitDepth == 8)
        {
            Pixels.CopyTo(payload);
            return;
        }

        payload.Clear();
        for (int i = 0; i < count; i++)
        {
            int value = ColorIndex(i);
            for (int plane = 0; plane < 4; plane++)
                payload[plane * planeSize + i / 8] |= (byte)(((value >> plane) & 1) << (7 - (i & 7)));
        }
    }

    private int ColorIndex(int pixel) => BitDepth == 8 ? Pixels[pixel] :
        (Pixels[pixel / 2] >> ((pixel & 1) == 0 ? 4 : 0)) & 15;

    public uint[] ToColorArray()
    {
        uint[] colors = new uint[Width * Height];
        for (int i = 0; i < colors.Length; i++)
        {
            int offset = ColorIndex(i) * 2;
            if (offset + 1 >= Palette.Length)
            {
                colors[i] = 0xFF000000;
                continue;
            }

            ushort color = BinaryPrimitives.ReadUInt16LittleEndian(Palette.AsSpan(offset));
            uint r = (uint)((color >> 10) & 31) * 255 / 31;
            uint g = (uint)((color >> 5) & 31) * 255 / 31;
            uint b = (uint)(color & 31) * 255 / 31;
            colors[i] = 0xFF000000 | (b << 16) | (g << 8) | r;
        }
        return colors;
    }
}
