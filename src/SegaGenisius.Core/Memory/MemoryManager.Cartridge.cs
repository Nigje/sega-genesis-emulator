using System.Buffers.Binary;

namespace SegaGenisius.Core.Memory;

public sealed partial class MemoryManager
{
    private readonly byte[] _rom = new byte[0x400000];
    private readonly byte[] _sram = new byte[0x10000];
    private int _romLength;
    private uint _saveStart;
    private uint _saveEnd;
    private bool _saveEnabled;
    private bool _saveWriteProtected;
    private bool _saveOneLane;

    public void LoadRom(byte[] data, int offset = 0)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (offset < 0 || data.Length > _rom.Length - offset)
            throw new ArgumentOutOfRangeException(nameof(data), "The cartridge exceeds the 4 MiB ROM window.");
        if (offset == 0)
        {
            Array.Clear(_rom);
            Array.Clear(_sram);
            _romLength = 0;
        }
        data.CopyTo(_rom, offset);
        _romLength = Math.Max(_romLength, offset + data.Length);
        _saveStart = _saveEnd = 0;
        if (_romLength >= 0x1BC && _rom[0x1B0] == 'R' && _rom[0x1B1] == 'A')
        {
            _saveStart = BinaryPrimitives.ReadUInt32BigEndian(_rom.AsSpan(0x1B4));
            _saveEnd = BinaryPrimitives.ReadUInt32BigEndian(_rom.AsSpan(0x1B8));
        }
        _saveOneLane = (_saveStart & 1) == (_saveEnd & 1);
        _saveEnabled = _saveStart >= _romLength;
        _saveWriteProtected = false;
    }

    private bool TryGetSaveIndex(uint address, out uint index)
    {
        index = 0;
        if (!_saveEnabled || _saveStart == 0 || address < _saveStart || address > _saveEnd)
            return false;
        index = address - _saveStart;
        if (_saveOneLane)
        {
            if ((index & 1) != 0)
                return false;
            index >>= 1;
        }
        return index < _sram.Length;
    }

    public void SaveSRam(string filePath) => File.WriteAllBytes(filePath, _sram);

    public void LoadSRam(string filePath)
    {
        byte[] data = File.ReadAllBytes(filePath);
        Array.Clear(_sram);
        data.AsSpan(0, Math.Min(data.Length, _sram.Length)).CopyTo(_sram);
    }
}
