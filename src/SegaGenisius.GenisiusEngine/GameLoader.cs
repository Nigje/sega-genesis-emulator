using System.Buffers.Binary;
using SegaGenisius.GenisiusEngine.Formats;

namespace SegaGenisius.GenisiusEngine;

/// <summary>
/// Sega Genisius game loader.
/// Handles loading and organizing all game assets from Genisius game files.
/// Supports multiple file formats: BMP, scripts, maps, objects, and audio.
/// </summary>
public sealed class GameLoader : IDisposable
{
    private const int AssetTablePointerOffset = 0x200;
    private const int AssetTableHeaderSize = 4;
    private const int AssetTableEntrySize = 8;

    private readonly Dictionary<int, GenisiusBmp> _sprites = new();
    private readonly Dictionary<int, GenisiusBmp> _backgrounds = new();
    private readonly Dictionary<string, GenisiusScript> _scripts = new();
    private readonly Dictionary<string, GenisiusMap> _maps = new();
    private readonly Dictionary<int, GenisiusObject> _objects = new();
    private readonly List<byte[]> _audioData = new();

    public string GameTitle { get; private set; } = "Unknown";
    public string Region { get; private set; } = "Japan";
    public int VersionMajor { get; private set; }
    public int VersionMinor { get; private set; }

    public IReadOnlyDictionary<int, GenisiusBmp> Sprites => _sprites;
    public IReadOnlyDictionary<int, GenisiusBmp> Backgrounds => _backgrounds;
    public IReadOnlyDictionary<string, GenisiusScript> Scripts => _scripts;
    public IReadOnlyDictionary<string, GenisiusMap> Maps => _maps;
    public IReadOnlyDictionary<int, GenisiusObject> Objects => _objects;
    public IReadOnlyList<byte[]> AudioData => _audioData;

    /// <summary>
    /// Loads cartridge metadata and optionally the Genisius asset table.
    /// </summary>
    public void LoadRom(byte[] romData, bool loadAssets = true)
    {
        ArgumentNullException.ThrowIfNull(romData);
        ClearAssets();
        CartridgeHeader header = CartridgeHeader.Read(romData);
        GameTitle = header.Title;
        Region = header.Region;
        VersionMajor = header.VersionMajor;
        VersionMinor = header.VersionMinor;

        if (loadAssets)
        {
            uint tableOffset = ReadUInt32(romData, AssetTablePointerOffset);
            if (tableOffset > 0 && tableOffset < romData.Length)
                LoadAssetTable(romData, tableOffset);
        }
    }

    /// <summary>
    /// Loads individual Genisius game files.
    /// </summary>
    public void LoadFile(string fileName, ReadOnlySpan<byte> data)
    {
        string ext = System.IO.Path.GetExtension(fileName).ToUpperInvariant();

        switch (ext)
        {
            case ".BMP":
            case ".BM":
                int id = ParseFileNameToInt(fileName);
                _sprites[id] = GenisiusBmp.Load(data);
                break;
            case ".SCR":
                string scriptName = System.IO.Path.GetFileNameWithoutExtension(fileName);
                _scripts[scriptName] = GenisiusScript.Load(data);
                break;
            case ".MAP":
                string mapName = System.IO.Path.GetFileNameWithoutExtension(fileName);
                _maps[mapName] = GenisiusMap.Load(data, mapName);
                break;
            case ".OBJ":
                int objId = ParseFileNameToInt(fileName);
                _objects[objId] = GenisiusObject.Load(data, objId, System.IO.Path.GetFileNameWithoutExtension(fileName));
                break;
            case ".AUD":
            case ".SND":
                _audioData.Add(data.ToArray());
                break;
        }
    }

    private void LoadAssetTable(byte[] romData, uint tableOffset)
    {
        // Parse file entries from the game's file table
        // Each entry: 8 bytes
        // 0x00-0x03: File ID (or name hash)
        // 0x04-0x07: File offset in ROM

        uint tableSize = ReadUInt32(romData, tableOffset);
        if (tableSize == 0 || tableSize % AssetTableEntrySize != 0 ||
            (ulong)tableOffset + AssetTableHeaderSize + tableSize > (uint)romData.Length)
            return;
        uint entryCount = tableSize / AssetTableEntrySize;

        for (uint i = 0; i < entryCount; i++)
        {
            uint entryAddress = tableOffset + AssetTableHeaderSize + i * AssetTableEntrySize;
            uint fileId = ReadUInt32(romData, entryAddress);
            uint fileOffset = ReadUInt32(romData, entryAddress + 4);

            if (fileOffset >= romData.Length) continue;

            // Read file header to determine type
            string? magic = ReadString(romData, (int)fileOffset, 4);
            ReadOnlySpan<byte> asset = romData.AsSpan((int)fileOffset);

            switch (magic)
            {
                case "GBMP": // Genisius BMP
                case "GSPR": // Sprite sheet
                    _sprites[(int)fileId] = GenisiusBmp.Load(asset);
                    break;
                case "GSCR": // Script
                    _scripts[fileId.ToString()] = GenisiusScript.Load(asset);
                    break;
                case "GMAP": // Map
                    string mapName = fileId.ToString();
                    _maps[mapName] = GenisiusMap.Load(asset, mapName);
                    break;
                case "GOBJ": // Object
                    _objects[(int)fileId] = GenisiusObject.Load(asset, (int)fileId);
                    break;
                case "GAUD": // Audio
                    _audioData.Add(asset.ToArray());
                    break;
            }
        }
    }

    /// <summary>
    /// Gets a sprite by ID.
    /// </summary>
    public GenisiusBmp? GetSprite(int id) => _sprites.GetValueOrDefault(id);

    /// <summary>
    /// Gets a script by name.
    /// </summary>
    public GenisiusScript? GetScript(string name) => _scripts.GetValueOrDefault(name);

    /// <summary>
    /// Gets a map by name.
    /// </summary>
    public GenisiusMap? GetMap(string name) => _maps.GetValueOrDefault(name);

    /// <summary>
    /// Gets an object by ID.
    /// </summary>
    public GenisiusObject? GetObject(int id) => _objects.GetValueOrDefault(id);

    // ==================== Helper methods ====================

    private static string? ReadString(byte[] data, int offset, int maxLength)
    {
        int len = 0;
        while (len < maxLength && offset + len < data.Length && data[offset + len] != 0)
            len++;

        return len > 0 ? System.Text.Encoding.ASCII.GetString(data, offset, len) : null;
    }

    private static uint ReadUInt32(byte[] data, uint offset)
    {
        if ((ulong)offset + 4 > (uint)data.Length) return 0;
        return BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan((int)offset));
    }

    private static int ParseFileNameToInt(string fileName)
    {
        string numStr = new string(fileName.Where(char.IsDigit).ToArray());
        return int.TryParse(numStr, out int result) ? result : 0;
    }

    public void Dispose() => ClearAssets();

    private void ClearAssets()
    {
        _sprites.Clear();
        _backgrounds.Clear();
        _scripts.Clear();
        _maps.Clear();
        _objects.Clear();
        _audioData.Clear();
    }
}

