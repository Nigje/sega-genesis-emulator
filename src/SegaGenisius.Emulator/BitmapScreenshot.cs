namespace SegaGenisius.Emulator;

internal static class BitmapScreenshot
{
    private const int FileHeaderSize = 14;
    private const int BitmapInfoHeaderSize = 40;
    private const int PixelDataOffset = FileHeaderSize + BitmapInfoHeaderSize;

    public static void Write(string path, ReadOnlySpan<byte> rgba, int width, int height)
    {
        using var writer = new BinaryWriter(File.Create(path));
        int stride = (width * 3 + 3) & ~3;
        writer.Write((ushort)0x4D42);
        writer.Write(PixelDataOffset + stride * height);
        writer.Write(0);
        writer.Write(PixelDataOffset);
        writer.Write(BitmapInfoHeaderSize);
        writer.Write(width);
        writer.Write(-height); // A negative height stores the top scanline first.
        writer.Write((ushort)1);
        writer.Write((ushort)24);
        for (int i = 0; i < 6; i++)
            writer.Write(0);
        byte[] row = new byte[stride];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int offset = (y * width + x) * 4;
                row[x * 3] = rgba[offset + 2];
                row[x * 3 + 1] = rgba[offset + 1];
                row[x * 3 + 2] = rgba[offset];
            }
            writer.Write(row);
        }
    }
}
