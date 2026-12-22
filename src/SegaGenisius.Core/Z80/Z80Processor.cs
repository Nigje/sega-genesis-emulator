namespace SegaGenisius.Core.Z80;

public sealed partial class Z80Processor
{
    private const byte Sign = 0x80, Zero = 0x40, Half = 0x10, Parity = 4, Negative = 2, Carry = 1;
    private readonly byte[] _localMemory = new byte[0x10000];
    private readonly Func<uint, byte>? _read;
    private readonly Action<uint, byte>? _write;
    private readonly Action? _onHalt;
    private readonly Action? _onNmi;
    private readonly Action? _onIrq;
    private ushort _pc, _sp, _af, _bc, _de, _hl, _ix, _iy;
    private ushort _alternateAf, _alternateBc, _alternateDe, _alternateHl;
    private byte _i, _r;
    private bool _iff2;
    private int _interruptDelay;

    public Z80Processor(Action? onHalt = null, Action? onNmi = null, Action? onIrq = null,
        Func<uint, byte>? readMemory = null, Action<uint, byte>? writeMemory = null)
    {
        _onHalt = onHalt;
        _onNmi = onNmi;
        _onIrq = onIrq;
        _read = readMemory;
        _write = writeMemory;
        Reset();
    }

    public void Reset()
    {
        _pc = _af = _bc = _de = _hl = _ix = _iy = 0;
        _alternateAf = _alternateBc = _alternateDe = _alternateHl = 0;
        _sp = 0xFFFF;
        _i = _r = 0;
        _interruptDelay = 0;
        InterruptMode = 0;
        InterruptMasterEnabled = _iff2 = IsHalted = false;
    }

    public void Reset(bool setReset)
    {
        if (setReset)
            Reset();
    }

    public byte A => (byte)(_af >> 8);
    public byte F => (byte)_af;
    public byte B => (byte)(_bc >> 8);
    public byte C => (byte)_bc;
    public byte D => (byte)(_de >> 8);
    public byte E => (byte)_de;
    public byte H => (byte)(_hl >> 8);
    public byte L => (byte)_hl;
    public uint PC => _pc;
    public uint SP => _sp;
    public bool FlagZ => (F & Zero) != 0;
    public bool FlagN => (F & Negative) != 0;
    public bool FlagH => (F & Half) != 0;
    public bool FlagC => (F & Carry) != 0;
    public bool IsHalted { get; private set; }
    public bool InterruptMasterEnabled { get; private set; }
    public byte InterruptMode { get; private set; }
    public byte IRegister => _i;
    public byte RRegister => _r;

    public byte ReadByte(uint address) => _read?.Invoke((ushort)address) ?? _localMemory[(ushort)address];
    public void WriteByte(uint address, byte value)
    {
        if (_write is null)
            _localMemory[(ushort)address] = value;
        else
            _write((ushort)address, value);
    }
    public ushort ReadWord(uint address) => (ushort)(ReadByte(address) | (ReadByte(address + 1) << 8));
    public void WriteWord(uint address, ushort value)
    {
        WriteByte(address, (byte)value);
        WriteByte(address + 1, (byte)(value >> 8));
    }

    private byte Fetch() => ReadByte(_pc++);
    private ushort FetchWord()
    {
        ushort value = ReadWord(_pc);
        _pc += 2;
        return value;
    }
    private byte FetchOpcode()
    {
        _r = (byte)((_r & 0x80) | ((_r + 1) & 0x7F));
        return Fetch();
    }
    private void Push(ushort value)
    {
        _sp -= 2;
        WriteWord(_sp, value);
    }

    private ushort Pop()
    {
        ushort value = ReadWord(_sp);
        _sp += 2;
        return value;
    }

    public int ExecuteCycle()
    {
        if (IsHalted)
            return 4;
        if (_interruptDelay != 0)
            _interruptDelay--;
        return ExecuteOpcode(FetchOpcode());
    }

    public void RequestNmi()
    {
        IsHalted = false;
        _iff2 = InterruptMasterEnabled;
        InterruptMasterEnabled = false;
        Push(_pc);
        _pc = 0x66;
        _onNmi?.Invoke();
    }

    public void RequestIrq()
    {
        if (!InterruptMasterEnabled || _interruptDelay != 0)
            return;
        IsHalted = false;
        SetInterruptMasterEnable(false);
        Push(_pc);
        _pc = InterruptMode == 2 ? ReadWord((uint)((_i << 8) | 0xFF)) : (ushort)0x38;
        _onIrq?.Invoke();
    }

    public void SetInterruptMode(byte mode)
    {
        if (mode > 2)
            throw new ArgumentOutOfRangeException(nameof(mode));
        InterruptMode = mode;
    }

    public void SetInterruptMasterEnable(bool enable)
    {
        InterruptMasterEnabled = _iff2 = enable;
        _interruptDelay = 0;
    }
}
