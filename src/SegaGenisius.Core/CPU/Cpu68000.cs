using SegaGenisius.Core.Memory;

namespace SegaGenisius.Core.CPU;

public sealed partial class Cpu68000 : IDisposable
{
    private readonly MemoryManager _memory;
    private readonly Action<ExceptionType, uint>? _exceptionHandler;
    private readonly Action<int>? _cycleCallback;
    private int _cycleTarget;
    private int _pendingInterrupts;
    private uint _instructionAddress;
    private uint _supervisorStackPointer;
    private uint _userStackPointer;

    public Registers Registers { get; } = new();
    public int Cycles { get; private set; }
    public bool Running { get; private set; }
    public bool Stopped { get; private set; }
    public bool XFlag => Registers.XFlag;
    public bool NFlag => Registers.NFlag;
    public bool ZFlag => Registers.ZFlag;
    public bool CFlag => Registers.CFlag;
    public bool VFlag => Registers.VFlag;
    private bool Supervisor => (Registers.SR & 0x2000) != 0;

    public Cpu68000(MemoryManager memory, Action<ExceptionType, uint>? exceptionHandler = null, Action<int>? cycleCallback = null)
    {
        _memory = memory;
        _exceptionHandler = exceptionHandler;
        _cycleCallback = cycleCallback;
        Reset();
    }

    public void Reset()
    {
        for (int i = 0; i < 8; i++)
        {
            Registers.D(i, 0);
            Registers.A(i, 0);
        }
        Registers.SR = 0x2700;
        Registers.A7 = _memory.ReadLong(0);
        Registers.PC = _memory.ReadLong(4);
        _userStackPointer = _supervisorStackPointer = 0;
        Cycles = _cycleTarget = _pendingInterrupts = 0;
        Running = Stopped = false;
    }

    public void Start(int tc = int.MaxValue)
    {
        Running = true;
        RunToCycle(tc);
    }

    public void Stop() => Running = false;

    public void RebaseCycles()
    {
        Cycles -= _cycleTarget;
        _cycleTarget = 0;
    }

    public void RunToCycle(int tc)
    {
        _cycleTarget = tc;
        Execute();
    }

    public void RequestInterrupt(int level)
    {
        if (level is < 1 or > 7)
            throw new ArgumentOutOfRangeException(nameof(level));
        _pendingInterrupts |= 1 << level;
    }

    public void Execute()
    {
        while (Running && Cycles < _cycleTarget)
        {
            int level = System.Numerics.BitOperations.Log2((uint)_pendingInterrupts);
            if (level != 0 && (level == 7 || level > Registers.InterruptMask))
            {
                _pendingInterrupts &= ~(1 << level);
                Stopped = false;
                TakeException(24 + level, Registers.PC, level);
                Advance(44);
                continue;
            }

            if (Stopped)
            {
                Advance(_cycleTarget - Cycles);
                break;
            }

            _instructionAddress = Registers.PC;
            try
            {
                bool trace = Registers.TraceFlag;
                Advance(ExecuteOpcode(FetchWord()));
                if (trace)
                {
                    TakeException(9, Registers.PC);
                    Advance(34);
                }
            }
            catch (CpuFault fault)
            {
                TakeException(fault.Vector, fault.ReturnAddress);
                Advance(34);
            }
        }
    }

    private void Advance(int cycles)
    {
        Cycles = (int)Math.Min(int.MaxValue, (long)Cycles + cycles);
        _cycleCallback?.Invoke(Cycles);
    }

    private void SetStatus(ushort value)
    {
        if (Supervisor != ((value & 0x2000) != 0))
        {
            if (Supervisor)
            {
                _supervisorStackPointer = Registers.A7;
                Registers.A7 = _userStackPointer;
            }
            else
            {
                _userStackPointer = Registers.A7;
                Registers.A7 = _supervisorStackPointer;
            }
        }
        Registers.SR = (ushort)(value & 0xA71F);
    }

    private void TakeException(int vector, uint returnAddress, int level = 0)
    {
        ushort previousStatus = Registers.SR;
        SetStatus((ushort)((previousStatus | 0x2000) & 0x7FFF));
        if (level != 0)
            Registers.SetInterruptMask((ushort)level);
        uint handler = _memory.ReadLong(vector * 4);
        if ((Registers.A7 & 1) != 0 || handler == 0)
        {
            Running = false;
            _exceptionHandler?.Invoke((ExceptionType)vector, returnAddress);
            return;
        }

        Push(returnAddress);
        Registers.A7 -= 2;
        _memory.WriteWord(Registers.A7, previousStatus);
        Registers.PC = handler;
        _exceptionHandler?.Invoke((ExceptionType)vector, returnAddress);
    }

    private sealed class CpuFault(int vector, uint returnAddress) : Exception
    {
        public int Vector => vector;
        public uint ReturnAddress => returnAddress;
    }

    private CpuFault Illegal() => new(4, _instructionAddress);

    private void RequireSupervisor()
    {
        if (!Supervisor)
            throw new CpuFault(8, _instructionAddress);
    }

    public uint ReadByte(uint a) => _memory.ReadByte(a);
    public ushort ReadWord(uint a) => _memory.ReadWord(a);
    public uint ReadLong(uint a) => _memory.ReadLong(a);
    public void WriteByte(uint a, byte v) => _memory.WriteByte(a, v);
    public void WriteWord(uint a, ushort v) => _memory.WriteWord(a, v);
    public void WriteLong(uint a, uint v) => _memory.WriteLong(a, v);
    public void Dispose() { }
}
