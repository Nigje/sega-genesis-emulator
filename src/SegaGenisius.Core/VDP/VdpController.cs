namespace SegaGenisius.Core.VDP;

/// <summary>Mode 5 video ports and scanline renderer.</summary>
public sealed partial class VdpController
{
    private readonly byte[] _registers = new byte[32];
    private readonly ushort[] _colors = new ushort[64];
    private readonly ushort[] _verticalScroll = new ushort[40];
    private readonly byte[] _frame = new byte[320 * 240 * 4];
    private readonly byte[] _spriteLine = new byte[320];
    private readonly Action? _hInt;
    private readonly Action? _vInt;
    private readonly Action<byte[], int, int>? _frameComplete;
    private Func<uint, ushort>? _dmaReader;
    private ushort _portAddress;
    private ushort _firstControlWord;
    private int _accessCode;
    private int _line;
    private int _hCounter;
    private bool _awaitingSecondControlWord;
    private bool _awaitingDmaFillValue;
    private bool _vBlank;
    private bool _collision;
    private bool _overflow;
    private bool _hBlank;
    private byte _horizontalPosition;

    public VdpController(Action? hIntCallback = null, Action? vIntCallback = null, Action<byte[], int, int>? frameComplete = null)
    {
        _hInt = hIntCallback;
        _vInt = vIntCallback;
        _frameComplete = frameComplete;
        Reset();
    }

    internal byte[] Vram { get; } = new byte[0x10000];
    public bool Pal { get; set; }
    public int Width => (_registers[12] & 0x80) != 0 ? 320 : 256;
    public int Height => Pal && (_registers[1] & 8) != 0 ? 240 : 224;
    public int FrameWidth { get; private set; }
    public int FrameHeight { get; private set; }
    public bool DisplayEnabled => (_registers[1] & 0x40) != 0;
    public bool SpriteEnabled => DisplayEnabled;
    public bool HIntEnabled => (_registers[0] & 0x10) != 0;
    public bool VIntEnabled => (_registers[1] & 0x20) != 0;
    public bool VIntPending { get; private set; }
    public bool HIntPending { get; private set; }
    public ReadOnlySpan<byte> FrameBuffer => _frame;

    public void Reset()
    {
        Array.Clear(_registers);
        Array.Clear(Vram);
        Array.Clear(_colors);
        Array.Clear(_verticalScroll);
        Array.Clear(_frame);
        FrameWidth = Width;
        FrameHeight = Height;
        _portAddress = _firstControlWord = 0;
        _line = _accessCode = _hCounter = 0;
        _awaitingSecondControlWord = _awaitingDmaFillValue = _vBlank = _hBlank = _collision = _overflow = false;
        _horizontalPosition = 0;
        ClearIntPending();
    }

    public ushort ReadCounters()
    {
        int counter = _line;
        if (!Pal && counter > 0xEA)
            counter -= 6;
        else if (Pal && counter > (Height == 240 ? 0x10A : 0x102))
            counter -= 57;
        return (ushort)(((counter & 255) << 8) | _horizontalPosition);
    }

    public void SetHorizontalPosition(int cycles)
    {
        int dot = Math.Clamp(cycles, 0, 487) * (Width == 320 ? 211 : 171) / 488;
        _hBlank = Width == 320 ? dot < 6 || dot >= 0xB3 : dot < 5 || dot >= 0x93;
        int jump = Width == 320 ? 0xB7 : 0x94;
        _horizontalPosition = (byte)(dot < jump ? dot : dot + 256 - (Width == 320 ? 211 : 171));
    }

    public void BeginScanline(int line)
    {
        _line = line;
        SetHorizontalPosition(0);
        if (line == 0)
        {
            FrameWidth = Width;
            FrameHeight = Height;
            _vBlank = false;
            _hCounter = _registers[10];
        }
        if (line == FrameHeight)
        {
            _vBlank = true;
            GenerateVInt();
            _frameComplete?.Invoke(_frame, FrameWidth, FrameHeight);
        }
    }

    public void EndScanline()
    {
        if (_line >= FrameHeight)
            return;
        RenderLine(_line, FrameWidth);
        if (_hCounter-- == 0)
        {
            _hCounter = _registers[10];
            GenerateHInt();
        }
    }

    public void GenerateHInt()
    {
        HIntPending = true;
        if (HIntEnabled) _hInt?.Invoke();
    }

    public void GenerateVInt()
    {
        VIntPending = true;
        if (VIntEnabled) _vInt?.Invoke();
    }

    public void AcknowledgeInterrupt(int level)
    {
        if (level == 4) HIntPending = false;
        if (level == 6) VIntPending = false;
    }

    public void ClearIntPending() => HIntPending = VIntPending = false;
}
