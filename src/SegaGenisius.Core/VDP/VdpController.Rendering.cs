namespace SegaGenisius.Core.VDP;

public sealed partial class VdpController
{
    private const int TileIndexMask = 0x07FF;
    private const int HorizontalFlip = 0x0800;
    private const int VerticalFlip = 0x1000;
    private const int PixelColorMask = 0x0F;
    private const int PixelPriority = 0x40;
    private const int PaletteIndexMask = 0x3F;

    public void RenderFrame(int width = 320, int height = 224)
    {
        if (width is < 1 or > 320 || height is < 1 or > 240)
            throw new ArgumentOutOfRangeException(nameof(width), "Frame dimensions must fit the 320 × 240 buffer.");
        FrameWidth = width;
        FrameHeight = height;
        for (int y = 0; y < height; y++)
            RenderLine(y, width);
        _frameComplete?.Invoke(_frame, width, height);
    }

    private void RenderLine(int y, int width)
    {
        if (DisplayEnabled)
            RenderSpriteLine(y, width);
        int backdrop = _registers[7] & PaletteIndexMask;
        int mapWidth = PlaneSize(_registers[16] & 3);
        int mapHeight = PlaneSize((_registers[16] >> 4) & 3);
        int scrollAddress = (_registers[13] & 63) << 10;
        scrollAddress += (_registers[11] & 3) switch { 2 => (y & ~7) * 4, 3 => y * 4, _ => 0 };
        int scrollA = ReadWord((uint)scrollAddress) & 0x3FF;
        int scrollB = ReadWord((uint)(scrollAddress + 2)) & 0x3FF;
        int planeA = (_registers[2] & 0x38) << 10;
        int planeB = (_registers[4] & 7) << 13;
        int windowTable = (_registers[3] & (width == 320 ? 0x3C : 0x3E)) << 10;
        int windowWidth = width == 320 ? 64 : 32;
        bool columnScroll = (_registers[11] & 4) != 0;
        int rowOffset = y * width * 4;

        for (int x = 0; x < width; x++)
        {
            int color = backdrop;
            if (DisplayEnabled)
            {
                int column = columnScroll ? (x >> 4) * 2 : 0;
                int planeBPixel = PlanePixel(planeB, mapWidth, mapHeight, x - scrollB, y + _verticalScroll[column + 1]);
                int planeAPixel = WindowActive(x, y)
                    ? PlanePixel(windowTable, windowWidth, 32, x, y)
                    : PlanePixel(planeA, mapWidth, mapHeight, x - scrollA, y + _verticalScroll[column]);
                int sprite = _spriteLine[x];

                // At equal priority, sprites cover plane A and plane A covers plane B.
                if (HasColor(planeBPixel)) color = planeBPixel;
                if (Covers(planeAPixel, color)) color = planeAPixel;
                if (Covers(sprite, color)) color = sprite;
            }
            ushort rgb = _colors[color & PaletteIndexMask];
            int offset = rowOffset + x * 4;
            _frame[offset] = (byte)(((rgb >> 1) & 7) * 255 / 7);
            _frame[offset + 1] = (byte)(((rgb >> 5) & 7) * 255 / 7);
            _frame[offset + 2] = (byte)(((rgb >> 9) & 7) * 255 / 7);
            _frame[offset + 3] = 255;
        }
    }

    private static bool HasColor(int pixel) => (pixel & PixelColorMask) != 0;

    private static bool Covers(int pixel, int underneath) =>
        HasColor(pixel) && ((underneath & PixelPriority) == 0 || (pixel & PixelPriority) != 0);

    private static int PlaneSize(int code) => code == 3 ? 128 : code == 1 ? 64 : 32;

    private bool WindowActive(int x, int y)
    {
        int horizontal = (_registers[17] & 31) * 16;
        int vertical = (_registers[18] & 31) * 8;
        return ((_registers[17] & 0x80) != 0 ? x >= horizontal : x < horizontal) ||
               ((_registers[18] & 0x80) != 0 ? y >= vertical : y < vertical);
    }

    private int PlanePixel(int plane, int width, int height, int x, int y)
    {
        int tableX = (x >> 3) & (width - 1);
        int tableY = (y >> 3) & (height - 1);
        ushort attributes = ReadWord((uint)(plane + (tableY * width + tableX) * 2));
        int column = x & 7;
        int row = y & 7;
        if ((attributes & HorizontalFlip) != 0) column ^= 7;
        if ((attributes & VerticalFlip) != 0) row ^= 7;
        return TilePixel(attributes, attributes & TileIndexMask, column, row);
    }

    private int TilePixel(ushort attributes, int tile, int column, int row)
    {
        byte packed = Vram[((tile & TileIndexMask) << 5) + row * 4 + (column >> 1)];
        int index = (column & 1) == 0 ? packed >> 4 : packed & PixelColorMask;
        return ((attributes >> 9) & 0x70) | index;
    }

    private void RenderSpriteLine(int y, int width)
    {
        Array.Clear(_spriteLine);
        int table = (_registers[5] & (width == 320 ? 0x7E : 0x7F)) << 9;
        int tableLimit = width == 320 ? 80 : 64;
        int spriteLimitPerLine = width == 320 ? 20 : 16;
        int spritesOnLine = 0;
        int pixelsUsed = 0;
        int link = 0;
        bool seenNonMaskingSprite = false;
        for (int i = 0; i < tableLimit; i++)
        {
            uint entry = (uint)(table + link * 8);
            int top = (ReadWord(entry) & 0x1FF) - 128;
            ushort sizeAndLink = ReadWord(entry + 2);
            int heightInTiles = ((sizeAndLink >> 8) & 3) + 1;
            int widthInPixels = (((sizeAndLink >> 10) & 3) + 1) * 8;
            int row = y - top;
            if (row >= 0 && row < heightInTiles * 8)
            {
                int x = (ReadWord(entry + 6) & 0x1FF) - 128;
                if (x == -128 && seenNonMaskingSprite)
                    break;
                seenNonMaskingSprite |= x != -128;
                if (++spritesOnLine > spriteLimitPerLine || pixelsUsed >= width)
                {
                    _overflow = true;
                    break;
                }
                ushort attributes = ReadWord(entry + 4);
                int remainingPixels = width - pixelsUsed;
                DrawSpriteRow(x, row, widthInPixels, heightInTiles, attributes, width, remainingPixels);
                pixelsUsed += widthInPixels;
            }

            link = sizeAndLink & 0x7F;
            if (link == 0 || link >= tableLimit)
                break;
        }
    }

    private void DrawSpriteRow(int x, int row, int widthInPixels, int heightInTiles, ushort attributes,
        int screenWidth, int remainingPixels)
    {
        if ((attributes & VerticalFlip) != 0)
            row = heightInTiles * 8 - 1 - row;
        int pixelsToDraw = Math.Min(widthInPixels, remainingPixels);
        for (int dx = 0; dx < pixelsToDraw; dx++)
        {
            int screenX = x + dx;
            if ((uint)screenX >= screenWidth)
                continue;
            int column = (attributes & HorizontalFlip) != 0 ? widthInPixels - 1 - dx : dx;
            int tile = (attributes & TileIndexMask) + (column >> 3) * heightInTiles + (row >> 3);
            int pixel = TilePixel(attributes, tile, column & 7, row & 7);
            if (!HasColor(pixel))
                continue;
            if (HasColor(_spriteLine[screenX]))
                _collision = true;
            else
                _spriteLine[screenX] = (byte)pixel;
        }
    }
}
