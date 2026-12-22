using SegaGenisius.Core.CPU;
using SegaGenisius.Core.IO;
using SegaGenisius.Core.Memory;
using SegaGenisius.Core.PSG;
using SegaGenisius.Core.VDP;

namespace SegaGenisius.Emulator;

internal sealed class EmulatorMachine
{
    private const int MasterCyclesPerScanline = 3420;
    private const int CpuClockDivider = 7;
    private const int Z80ClockDivider = 15;
    private const int UntracedExceptionLimit = 8;

    private readonly IoController _controller = new();
    private readonly PsgController _sound;
    private readonly short[] _audio;
    private readonly bool _trace;
    private readonly int _scanlinesPerFrame;
    private readonly int _masterClock;
    private readonly int _sampleClocksPerLine;
    private int _scanlineStart;
    private int _cpuClockRemainder;
    private int _z80ClockRemainder;
    private int _audioClockRemainder;
    private int _reportedExceptions;

    public MemoryManager Memory { get; }
    public Cpu68000 Cpu { get; }
    public VdpController Video { get; }
    public double FrameSeconds => (double)(_scanlinesPerFrame * MasterCyclesPerScanline) / _masterClock;

    public EmulatorMachine(CartridgeImage cartridge, bool trace)
    {
        bool pal = cartridge.IsPal;
        _trace = trace;
        _scanlinesPerFrame = pal ? 313 : 262;
        _masterClock = pal ? 53_203_424 : 53_693_175;
        _sound = new PsgController { Pal = pal };
        _sampleClocksPerLine = MasterCyclesPerScanline * _sound.SampleRate;
        _audio = new short[(int)Math.Ceiling(FrameSeconds * _sound.SampleRate)];

        Memory = new MemoryManager { Version = pal ? (byte)0xE0 : (byte)0xA0 };
        Memory.LoadRom(cartridge.Rom);
        Memory.SetIo(_controller);
        Memory.SetSound(_sound);

        Video = new VdpController(
            hIntCallback: RequestHorizontalInterrupt,
            vIntCallback: RequestVerticalInterrupt) { Pal = pal };
        Memory.SetVdp(Video);
        Cpu = new Cpu68000(Memory, HandleCpuException, UpdateHorizontalPosition);
    }

    public void SetControllerButtons(int buttons) => _controller.SetJoystick(0, buttons);

    public void Reset()
    {
        Memory.ResetDevices();
        Cpu.Reset();
        Cpu.Start(0);
    }

    public ReadOnlySpan<short> RunFrame()
    {
        Cpu.RebaseCycles();
        _scanlineStart = 0;
        int sampleCount = 0;

        // Keep the remainders between frames so the device clocks do not drift apart.
        for (int line = 0; line < _scanlinesPerFrame && Cpu.Running; line++)
        {
            Video.BeginScanline(line);
            if (line == Video.FrameHeight)
                Memory.InterruptZ80();

            _cpuClockRemainder += MasterCyclesPerScanline;
            int scanlineEnd = _scanlineStart + _cpuClockRemainder / CpuClockDivider;
            Cpu.RunToCycle(scanlineEnd);
            _scanlineStart = scanlineEnd;
            _cpuClockRemainder %= CpuClockDivider;

            _z80ClockRemainder += MasterCyclesPerScanline;
            Memory.RunZ80(_z80ClockRemainder / Z80ClockDivider);
            _z80ClockRemainder %= Z80ClockDivider;
            Video.EndScanline();

            _audioClockRemainder += _sampleClocksPerLine;
            int scanlineSamples = _audioClockRemainder / _masterClock;
            _sound.GenerateAudio(_audio, sampleCount, scanlineSamples);
            sampleCount += scanlineSamples;
            _audioClockRemainder %= _masterClock;
        }

        return _audio.AsSpan(0, sampleCount);
    }

    private void RequestHorizontalInterrupt() => Cpu.RequestInterrupt(4);
    private void RequestVerticalInterrupt() => Cpu.RequestInterrupt(6);

    private void UpdateHorizontalPosition(int cycles) => Video.SetHorizontalPosition(cycles - _scanlineStart);

    private void HandleCpuException(ExceptionType exception, uint address)
    {
        switch (exception)
        {
            case ExceptionType.InterruptLevel4:
                Video.AcknowledgeInterrupt(4);
                return;
            case ExceptionType.InterruptLevel6:
                Video.AcknowledgeInterrupt(6);
                return;
        }

        bool isFault = exception is ExceptionType.IllegalInstruction or ExceptionType.AddressError or
            ExceptionType.LineA or ExceptionType.LineF;
        if (_trace || (isFault && _reportedExceptions++ < UntracedExceptionLimit))
            Console.Error.WriteLine($"68000 {exception} at ${address:X8}");
    }
}
