using SegaGenisius.Core.IO;
using SegaGenisius.Core.PSG;
using SegaGenisius.Core.VDP;
using SegaGenisius.Core.Z80;

namespace SegaGenisius.Core.Memory;

public sealed partial class MemoryManager
{
    private const uint AddressMask = 0xFFFFFF;
    private const uint WorkRamStart = 0xE00000;
    private const uint Z80WindowStart = 0xA00000;
    private const uint IoWindowStart = 0xA10000;
    private const uint IoWindowEnd = 0xA1001F;
    private const uint Z80BusRequestRegister = 0xA11100;
    private const uint Z80ResetRegister = 0xA11200;
    private const uint SaveControlRegister = 0xA130F1;

    private readonly byte[] _ram = new byte[0x10000];
    private readonly byte[] _unattachedVram = new byte[0x10000];
    private VdpController? _vdp;
    private IoController? _io;
    private PsgController? _sound;

    public MemoryManager()
    {
        _z80 = new Z80Processor(readMemory: ReadZ80Bus, writeMemory: WriteZ80Bus);
    }

    public byte Version { get; set; } = 0xA0;

    public byte ReadByte(uint address)
    {
        address &= AddressMask;
        if (TryGetSaveIndex(address, out uint saveIndex))
            return _sram[saveIndex];
        if (address < _rom.Length)
            return address < _romLength ? _rom[address] : (byte)0xFF;
        if (address >= WorkRamStart)
            return _ram[address & 0xFFFF];
        if (address is >= Z80WindowStart and < IoWindowStart)
            return Z80BusGranted ? ReadZ80Bus((ushort)address) : (byte)0xFF;
        if (address is >= IoWindowStart and <= IoWindowEnd)
            return (address & 1) != 0 ? ReadIo(address) : (byte)0xFF;
        if (address == Z80BusRequestRegister)
            return Z80BusGranted ? (byte)0 : (byte)1;
        if (IsVdpPort(address))
        {
            ushort value = ReadVdp(address);
            return (address & 1) == 0 ? (byte)(value >> 8) : (byte)value;
        }
        return 0xFF;
    }

    public ushort ReadWord(uint address)
    {
        address &= AddressMask;
        if (IsVdpPort(address))
            return ReadVdp(address);
        if (address is >= Z80WindowStart and < IoWindowStart)
        {
            byte value = ReadByte(address);
            return (ushort)((value << 8) | value);
        }
        if (address == Z80BusRequestRegister)
            return Z80BusGranted ? (ushort)0 : (ushort)0x0100;
        return (ushort)((ReadByte(address) << 8) | ReadByte(address + 1));
    }

    public uint ReadLong(uint address) => ((uint)ReadWord(address) << 16) | ReadWord(address + 2);

    public void WriteByte(uint address, byte value)
    {
        address &= AddressMask;
        if (TryGetSaveIndex(address, out uint saveIndex))
        {
            if (!_saveWriteProtected)
                _sram[saveIndex] = value;
        }
        else if (address >= WorkRamStart)
            _ram[address & 0xFFFF] = value;
        else if (address is >= Z80WindowStart and < IoWindowStart && Z80BusGranted)
            WriteZ80Bus((ushort)address, value);
        else if (address is >= IoWindowStart and <= IoWindowEnd && (address & 1) != 0)
            _io?.WriteRegister((int)((address & 31) >> 1), value);
        else if (address == Z80BusRequestRegister)
            Z80BusGranted = (value & 1) != 0;
        else if (address == Z80ResetRegister)
            SetZ80Reset((value & 1) == 0);
        else if (address == SaveControlRegister)
        {
            _saveEnabled = (value & 1) != 0;
            _saveWriteProtected = (value & 2) != 0;
        }
        else if (IsVdpPort(address))
            WriteVdp(address, (ushort)((value << 8) | value));
    }

    public void WriteWord(uint address, ushort value)
    {
        address &= AddressMask;
        if (IsVdpPort(address))
        {
            WriteVdp((address & 0x1C) is 0x10 or 0x14 ? address | 1 : address, value);
            return;
        }

        WriteByte(address, (byte)(value >> 8));
        if (address is not (>= Z80WindowStart and < IoWindowStart))
            WriteByte(address + 1, (byte)value);
    }

    public void WriteLong(uint address, uint value)
    {
        WriteWord(address, (ushort)(value >> 16));
        WriteWord(address + 2, (ushort)value);
    }

    public ushort ReadIoRegister(uint address) => ReadWord(address);
    public void WriteIoRegister(uint address, ushort value) => WriteWord(address, value);

    private byte ReadIo(uint address)
    {
        int register = (int)((address & 31) >> 1);
        return register == 0 ? Version : _io?.ReadRegister(register) ?? (byte)0xFF;
    }

    private static bool IsVdpPort(uint address) => (address & 0xE700E0) == 0xC00000;

    private ushort ReadVdp(uint address) => (address & 0x1C) switch
    {
        0 => _vdp?.ReadData() ?? 0,
        4 => _vdp?.ReadStatus() ?? 0,
        8 or 12 => _vdp?.ReadCounters() ?? 0,
        _ => 0xFFFF
    };

    private void WriteVdp(uint address, ushort value)
    {
        switch (address & 0x1C)
        {
            case 0: _vdp?.WriteData(value); break;
            case 4: _vdp?.WriteControl(value); break;
            case 0x10:
            case 0x14:
                if ((address & 1) != 0) _sound?.WritePsg((byte)value);
                break;
        }
    }

    public void ResetDevices()
    {
        Z80BusGranted = false;
        _z80Reset = true;
        _z80Bank = 0;
        _z80Cycles = 0;
        _z80.Reset();
        _vdp?.Reset();
        _io?.Reset();
        _sound?.Reset();
    }

    public byte ReadByte(int address) => ReadByte((uint)address);
    public ushort ReadWord(int address) => ReadWord((uint)address);
    public uint ReadLong(int address) => ReadLong((uint)address);
    public void WriteByte(int address, byte value) => WriteByte((uint)address, value);
    public void WriteWord(int address, ushort value) => WriteWord((uint)address, value);
    public void WriteLong(int address, uint value) => WriteLong((uint)address, value);

    public bool Z80BusGranted { get; private set; }
    public VdpController? Vdp => _vdp;
    public void SetVdp(VdpController vdp)
    {
        _vdp = vdp;
        vdp.SetDmaReader(ReadWord);
    }
    public void SetIo(IoController io) => _io = io;
    public void SetSound(PsgController sound) => _sound = sound;
    public int RomSize => _romLength;
    public int RamSize => _ram.Length;
    public int VramSize => VramData.Length;
    public int SramSize => _sram.Length;
    public byte[] RomData => _rom;
    public byte[] RamData => _ram;
    public byte[] VramData => _vdp?.Vram ?? _unattachedVram;
    public byte[] SramData => _sram;
    public bool HasSaveRam => _saveStart != 0 && _saveEnd >= _saveStart;

    public void Dispose() { }
}
