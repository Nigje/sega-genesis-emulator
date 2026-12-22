namespace SegaGenisius.Core.VDP;

public sealed partial class VdpController
{
    private const int DmaFillMode = 2;
    private const int DmaVramCopyMode = 3;

    private enum DataPortAccess
    {
        ReadVram = 0,
        WriteVram = 1,
        WriteColorRam = 3,
        ReadVerticalScrollRam = 4,
        WriteVerticalScrollRam = 5,
        ReadColorRam = 8
    }

    private DataPortAccess PortAccess => (DataPortAccess)(_accessCode & 15);

    public void SetDmaReader(Func<uint, ushort> readWord) => _dmaReader = readWord;

    public void WriteControl(ushort value)
    {
        if (_awaitingSecondControlWord)
        {
            // The first word supplies address bits 0–13 and access bits 0–1.
            // The second supplies the remaining bits, including the DMA request.
            _awaitingSecondControlWord = false;
            _portAddress = (ushort)((_firstControlWord & 0x3FFF) | ((value & 3) << 14));
            _accessCode = (_firstControlWord >> 14) | ((value >> 2) & 0x3C);
            if ((_accessCode & 0x20) != 0 && (_registers[1] & 0x10) != 0)
                StartDma();
        }
        else if ((value & 0xC000) == 0x8000)
        {
            WriteControlRegister((byte)((value >> 8) & 31), (byte)value);
        }
        else
        {
            _firstControlWord = value;
            _accessCode = (_accessCode & ~3) | (value >> 14);
            _portAddress = (ushort)((_portAddress & 0xC000) | (value & 0x3FFF));
            _awaitingSecondControlWord = true;
        }
    }

    public void WriteControlRegister(byte register, byte value) => _registers[register & 31] = value;

    public ushort ReadStatus()
    {
        ushort status = 0x3400;
        status |= 0x0200; // FIFO empty
        if (Pal) status |= 1;
        if (_awaitingDmaFillValue) status |= 2;
        if (_hBlank) status |= 4;
        if (_vBlank || !DisplayEnabled) status |= 8;
        if (_collision) status |= 0x20;
        if (_overflow) status |= 0x40;
        if (VIntPending) status |= 0x80;
        _awaitingSecondControlWord = _collision = _overflow = false;
        return status;
    }

    public byte ReadStatusRegister() => (byte)ReadStatus();

    public void WriteData(ushort value)
    {
        _awaitingSecondControlWord = false;
        WriteDataWord(value);
        // A fill command waits for this data-port write before copying its high byte.
        if (_awaitingDmaFillValue)
        {
            _awaitingDmaFillValue = false;
            int length = DmaLength;
            for (int i = 0; i < length; i++)
            {
                Vram[_portAddress ^ 1] = (byte)(value >> 8);
                IncrementAddress();
            }
            ClearDmaLength();
        }
    }

    private void WriteDataWord(ushort value)
    {
        switch (PortAccess)
        {
            case DataPortAccess.WriteVram:
                Vram[_portAddress] = (byte)(value >> 8);
                Vram[_portAddress ^ 1] = (byte)value;
                break;
            case DataPortAccess.WriteColorRam:
                _colors[(_portAddress >> 1) & 63] = (ushort)(value & 0x0EEE);
                break;
            case DataPortAccess.WriteVerticalScrollRam:
                int index = (_portAddress >> 1) & 63;
                if (index < _verticalScroll.Length)
                    _verticalScroll[index] = (ushort)(value & 0x07FF);
                break;
        }
        IncrementAddress();
    }

    public ushort ReadData()
    {
        _awaitingSecondControlWord = false;
        int index = (_portAddress >> 1) & 63;
        ushort value = PortAccess switch
        {
            DataPortAccess.ReadVram => ReadWord((uint)(_portAddress & ~1)),
            DataPortAccess.ReadVerticalScrollRam => index < _verticalScroll.Length ? _verticalScroll[index] : (ushort)0,
            DataPortAccess.ReadColorRam => _colors[index],
            _ => 0
        };
        IncrementAddress();
        return value;
    }

    private void IncrementAddress() => _portAddress += _registers[15];

    private int DmaLength
    {
        get
        {
            int length = _registers[19] | (_registers[20] << 8);
            return length == 0 ? 0x10000 : length;
        }
    }

    private void ClearDmaLength() => _registers[19] = _registers[20] = 0;

    private void StartDma()
    {
        int mode = _registers[23] >> 6;
        int length = DmaLength;
        uint source = (uint)(_registers[21] | (_registers[22] << 8));
        if (mode == DmaFillMode)
        {
            _awaitingDmaFillValue = PortAccess == DataPortAccess.WriteVram;
            return;
        }
        if (mode == DmaVramCopyMode)
        {
            for (int i = 0; i < length; i++)
            {
                Vram[_portAddress ^ 1] = Vram[(source++ & 0xFFFF) ^ 1];
                IncrementAddress();
            }
        }
        else if (_dmaReader != null)
        {
            uint bank = (uint)(_registers[23] & 0x7F) << 17;
            for (int i = 0; i < length; i++)
                WriteDataWord(_dmaReader(bank | ((source++ & 0xFFFF) << 1)));
        }
        _registers[21] = (byte)source;
        _registers[22] = (byte)(source >> 8);
        ClearDmaLength();
    }

    public byte ReadByte(uint address) => Vram[address & 0xFFFF];
    public void WriteByte(uint address, byte value) => Vram[address & 0xFFFF] = value;
    public ushort ReadWord(uint address) => (ushort)((ReadByte(address) << 8) | ReadByte(address + 1));
    public void WriteWord(uint address, ushort value)
    {
        WriteByte(address, (byte)(value >> 8));
        WriteByte(address + 1, (byte)value);
    }

    public byte ReadDataPort(ushort address) => ReadByte(address);
    public void WriteDataPort(ushort address, byte value) => WriteByte(address, value);
    public void ReadDataPort(ushort address, Span<byte> buffer)
    {
        for (int i = 0; i < buffer.Length; i++)
            buffer[i] = ReadByte((uint)(address + i));
    }
    public void WriteDataPort(ushort address, ReadOnlySpan<ushort> data)
    {
        for (int i = 0; i < data.Length; i++)
            WriteWord((uint)(address + i * 2), data[i]);
    }

    public byte this[int register]
    {
        get => _registers[register & 31];
        set => WriteControlRegister((byte)register, value);
    }

    public byte this[uint address]
    {
        get => ReadByte(address);
        set => WriteByte(address, value);
    }
}
