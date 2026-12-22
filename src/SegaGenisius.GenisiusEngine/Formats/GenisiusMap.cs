using System.Buffers.Binary;

namespace SegaGenisius.GenisiusEngine.Formats;

/// <summary>
/// Sega Genisius map format handler.
/// Maps define the level layout, tile data, collision, and object placement.
/// </summary>
public sealed class GenisiusMap
{
    public string Name { get; }
    public int Width { get; }
    public int Height { get; }
    public ushort[] Tiles { get; }
    public List<MapObject> Objects { get; }
    public int CollisionDataOffset { get; }
    public byte[] CollisionData { get; }

    public GenisiusMap(string name, int width, int height, ushort[] tiles, List<MapObject>? objects = null, byte[]? collisionData = null)
    {
        Name = name;
        Width = width;
        Height = height;
        Tiles = tiles;
        Objects = objects ?? new List<MapObject>();
        CollisionData = collisionData ?? Array.Empty<byte>();
    }

    /// <summary>
    /// Loads a Genisius map file.
    /// Format: Header + Tile data + Object list + Collision data.
    /// </summary>
    public static GenisiusMap Load(ReadOnlySpan<byte> data, string name = "Map")
    {
        if (data.Length < 16)
            throw new ArgumentException("Invalid Genisius map: too short", nameof(data));

        // Header (16 bytes):
        // 0x00-0x03: Magic ("GMAP")
        // 0x04-0x05: Map width (tiles, 8px each)
        // 0x06-0x07: Map height (tiles, 8px each)
        // 0x08-0x0B: Tile data offset
        // 0x0C-0x0F: Object list offset

        string? magic = System.Text.Encoding.ASCII.GetString(data[0..4]);
        if (magic != "GMAP")
            throw new ArgumentException("Not a valid Genisius map file", nameof(data));

        int mapWidth = BinaryPrimitives.ReadUInt16LittleEndian(data[4..6]);
        int mapHeight = BinaryPrimitives.ReadUInt16LittleEndian(data[6..8]);
        uint tileOffset = BinaryPrimitives.ReadUInt32LittleEndian(data[8..12]);
        uint objectOffset = BinaryPrimitives.ReadUInt32LittleEndian(data[12..16]);

        // Parse tile data
        int numTiles = mapWidth * mapHeight;
        ushort[] tiles = new ushort[numTiles];

        int tilePos = (int)tileOffset;
        for (int i = 0; i < numTiles; i++)
        {
            if (tilePos + 1 >= data.Length) break;
            tiles[i] = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(tilePos, 2));
            tilePos += 2;
        }

        // Parse object list
        List<MapObject> objects = new();
        int objPos = (int)objectOffset;

        while (objPos + 8 <= data.Length)
        {
            byte objType = data[objPos];
            byte objFlags = data[objPos + 1];
            int objX = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(objPos + 2, 2));
            int objY = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(objPos + 4, 2));

            objects.Add(new MapObject(objType, objFlags, objX, objY));
            objPos += 8;
        }

        // Collision data (optional)
        byte[] collisionData = Array.Empty<byte>();
        if (tilePos < data.Length)
            collisionData = data.Slice(tilePos).ToArray();

        return new GenisiusMap(name, mapWidth, mapHeight, tiles, objects, collisionData);
    }

    /// <summary>
    /// Gets the tile at a specific screen position.
    /// </summary>
    public ushort GetTile(int screenX, int screenY)
    {
        int tileX = screenX / 8;
        int tileY = screenY / 8;

        if (tileX < 0 || tileX >= Width || tileY < 0 || tileY >= Height)
            return 0;

        return Tiles[tileY * Width + tileX];
    }

    /// <summary>
    /// Checks collision at screen coordinates.
    /// </summary>
    public bool IsSolid(int screenX, int screenY)
    {
        ushort tile = GetTile(screenX, screenY);
        if (CollisionData.Length > 0)
        {
            int tileX = screenX / 8;
            int tileY = screenY / 8;
            int idx = tileY * Width + tileX;
            return idx < CollisionData.Length && CollisionData[idx] != 0;
        }
        return false;
    }

    /// <summary>
    /// Gets objects near a screen position.
    /// </summary>
    public List<MapObject> GetObjectsNear(int x, int y, int radius)
    {
        return Objects.FindAll(o =>
            Math.Abs(o.X - x) < radius && Math.Abs(o.Y - y) < radius);
    }
}

/// <summary>
/// A map object (enemy, item, NPC, etc.).
/// </summary>
public sealed class MapObject
{
    public byte Type { get; }
    public byte Flags { get; }
    public int X { get; }
    public int Y { get; }
    public int Width { get; }
    public int Height { get; }

    public MapObject(byte type, byte flags, int x, int y, int? width = null, int? height = null)
    {
        Type = type;
        Flags = flags;
        X = x;
        Y = y;
        Width = width ?? 8;
        Height = height ?? 8;
    }

    public bool IsActive => (Flags & 0x80) != 0;
    public bool IsCollidable => (Flags & 0x40) != 0;
    public bool IsAnimated => (Flags & 0x20) != 0;

    public override string ToString() => $"MapObject(Type={Type}, X={X}, Y={Y}, Active={IsActive})";
}
