using SegaGenisius.Core.Z80;

namespace SegaGenisius.Core.Memory;

public sealed partial class MemoryManager
{
    private readonly byte[] _z80Ram = new byte[0x2000];
    private readonly Z80Processor _z80;
    private uint _z80Bank;
    private bool _z80Reset = true;
    private int _z80Cycles;

    private byte ReadZ80Bus(uint address)
    {
        if (address < 0x4000)
            return _z80Ram[address & 0x1FFF];
        if (address is >= 0x4000 and <= 0x4003)
            return _sound?.Status ?? 0;
        if (address >= 0x8000)
        {
            uint bankAddress = _z80Bank | (address & 0x7FFF);
            if (bankAddress < _romLength || bankAddress >= WorkRamStart)
                return ReadByte(bankAddress);
        }
        return 0xFF;
    }

    private void WriteZ80Bus(uint address, byte value)
    {
        if (address < 0x4000)
            _z80Ram[address & 0x1FFF] = value;
        else if (address is >= 0x4000 and <= 0x4003)
        {
            if ((address & 1) == 0)
                _sound?.WriteAddressPort((int)((address >> 1) & 1), value);
            else
                _sound?.WriteDataPort((int)((address >> 1) & 1), value);
        }
        else if (address == 0x7F11)
            _sound?.WritePsg(value);
        else if (address == 0x6000)
            _z80Bank = (_z80Bank >> 1) | ((uint)(value & 1) << 23);
        else if (address >= 0x8000 && (_z80Bank | (address & 0x7FFF)) >= WorkRamStart)
            WriteByte(_z80Bank | (address & 0x7FFF), value);
    }

    private void SetZ80Reset(bool asserted)
    {
        if (asserted && !_z80Reset)
            _z80.Reset();
        _z80Reset = asserted;
    }

    public void RunZ80(int cycles)
    {
        if (_z80Reset || Z80BusGranted)
            return;
        _z80Cycles += cycles;
        while (_z80Cycles >= 4 && !_z80.IsHalted)
            _z80Cycles -= _z80.ExecuteCycle();
        if (_z80.IsHalted)
            _z80Cycles = 0;
    }

    public void InterruptZ80()
    {
        if (!_z80Reset && !Z80BusGranted)
            _z80.RequestIrq();
    }
}
