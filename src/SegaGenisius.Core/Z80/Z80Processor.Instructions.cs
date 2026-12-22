using System.Numerics;

namespace SegaGenisius.Core.Z80;

public sealed partial class Z80Processor
{
    private ref ushort Pair(int index, int prefix = 0, bool stack = false)
    {
        switch (index)
        {
            case 0: return ref _bc;
            case 1: return ref _de;
            case 2:
                if (prefix == 0xDD) return ref _ix;
                if (prefix == 0xFD) return ref _iy;
                return ref _hl;
            default:
                if (stack) return ref _af;
                return ref _sp;
        }
    }

    private byte ReadRegister(int register, int prefix, ushort address) => register switch
    {
        0 => B, 1 => C, 2 => D, 3 => E, 4 => (byte)(Pair(2, prefix) >> 8),
        5 => (byte)Pair(2, prefix), 6 => ReadByte(address), _ => A
    };

    private void WriteRegister(int register, int prefix, ushort address, byte value)
    {
        switch (register)
        {
            case 0: _bc = (ushort)((value << 8) | C); break;
            case 1: _bc = (ushort)((_bc & 0xFF00) | value); break;
            case 2: _de = (ushort)((value << 8) | E); break;
            case 3: _de = (ushort)((_de & 0xFF00) | value); break;
            case 4:
                ref ushort high = ref Pair(2, prefix);
                high = (ushort)((value << 8) | (byte)high);
                break;
            case 5:
                ref ushort low = ref Pair(2, prefix);
                low = (ushort)((low & 0xFF00) | value);
                break;
            case 6: WriteByte(address, value); break;
            case 7: SetA(value); break;
        }
    }

    private void SetA(byte value) => _af = (ushort)((value << 8) | F);
    private void SetFlags(int value) => _af = (ushort)((_af & 0xFF00) | value);
    private static int SignAndZeroFlags(int value) => (value & 0xA8) | (value == 0 ? Zero : 0);
    private static int SignZeroAndParityFlags(int value) => SignAndZeroFlags(value) | ((BitOperations.PopCount((uint)value) & 1) == 0 ? Parity : 0);

    private int ExecuteOpcode(int opcode)
    {
        int prefix = 0;
        int prefixCycles = 0;
        while (opcode is 0xDD or 0xFD)
        {
            prefix = opcode;
            prefixCycles += 4;
            if (prefixCycles == 64)
                return prefixCycles;
            opcode = FetchOpcode();
        }
        if (opcode == 0xED)
            return prefixCycles + ExecuteEd(FetchOpcode());
        if (opcode == 0xCB)
        {
            ushort address = _hl;
            if (prefix != 0)
                address = Indexed(prefix);
            return prefixCycles + ExecuteCb(prefix == 0 ? FetchOpcode() : Fetch(), address, prefix != 0);
        }

        // The instruction format uses x for the group and y/z for operation or register fields.
        // Register-pair instructions split y into a pair index (p) and direction bit (q).
        int x = opcode >> 6;
        int y = (opcode >> 3) & 7;
        int z = opcode & 7;
        int p = y >> 1;
        bool q = (y & 1) != 0;
        if (x == 1)
        {
            if (opcode == 0x76)
            {
                IsHalted = true;
                _onHalt?.Invoke();
                return prefixCycles + 4;
            }
            bool memory = y == 6 || z == 6;
            ushort address = memory ? Indexed(prefix) : _hl;
            int registerPrefix = memory ? 0 : prefix;
            WriteRegister(y, registerPrefix, address, ReadRegister(z, registerPrefix, address));
            return prefixCycles + (memory ? prefix == 0 ? 7 : 15 : 4);
        }
        if (x == 2)
        {
            byte value = ReadRegister(z, prefix, z == 6 ? Indexed(prefix) : _hl);
            Alu(y, value);
            return prefixCycles + (z == 6 ? prefix == 0 ? 7 : 15 : 4);
        }
        if (x == 0)
            return prefixCycles + ExecuteGroupZero(y, z, p, q, prefix);
        return prefixCycles + ExecuteGroupThree(y, z, p, q, prefix);
    }

    private ushort Indexed(int prefix) => prefix == 0 ? _hl : (ushort)(Pair(2, prefix) + (sbyte)Fetch());

    private int ExecuteGroupZero(int y, int z, int p, bool q, int prefix)
    {
        switch (z)
        {
            case 0:
                if (y == 0) return 4;
                if (y == 1) { (_af, _alternateAf) = (_alternateAf, _af); return 4; }
                int displacement = (sbyte)Fetch();
                if (y == 2)
                {
                    _bc -= 0x0100;
                    if (B == 0) return 8;
                }
                else if (y > 3 && !Condition(y - 4))
                    return 7;
                _pc = (ushort)(_pc + displacement);
                return y == 2 ? 13 : 12;
            case 1:
                if (!q) { Pair(p, prefix) = FetchWord(); return 10; }
                ref ushort hl = ref Pair(2, prefix);
                int rhs = Pair(p, prefix);
                int sum = hl + rhs;
                SetFlags((F & (Sign | Zero | Parity)) | ((sum >> 8) & 0x28) |
                         (((hl ^ rhs ^ sum) & 0x1000) != 0 ? Half : 0) | (sum > 0xFFFF ? Carry : 0));
                hl = (ushort)sum;
                return 11;
            case 2:
                ushort location = p < 2 ? Pair(p) : FetchWord();
                if (q)
                {
                    if (p == 2) Pair(2, prefix) = ReadWord(location);
                    else SetA(ReadByte(location));
                }
                else
                {
                    if (p == 2) WriteWord(location, Pair(2, prefix));
                    else WriteByte(location, A);
                }
                return p == 2 ? 16 : p == 3 ? 13 : 7;
            case 3:
                Pair(p, prefix) = (ushort)(Pair(p, prefix) + (q ? -1 : 1));
                return 6;
            case 4:
            case 5:
                ushort address = y == 6 ? Indexed(prefix) : _hl;
                int original = ReadRegister(y, prefix, address);
                byte value = (byte)(original + (z == 4 ? 1 : -1));
                WriteRegister(y, prefix, address, value);
                SetFlags(SignAndZeroFlags(value) | (F & Carry) | (((original ^ value) & 16) != 0 ? Half : 0) |
                    (original == (z == 4 ? 0x7F : 0x80) ? Parity : 0) | (z == 5 ? Negative : 0));
                return y == 6 ? prefix == 0 ? 11 : 19 : 4;
            case 6:
                ushort destination = y == 6 ? Indexed(prefix) : _hl;
                WriteRegister(y, prefix, destination, Fetch());
                return y == 6 ? prefix == 0 ? 10 : 15 : 7;
            default:
                ExecuteAccumulator(y);
                return 4;
        }
    }

    private int ExecuteGroupThree(int y, int z, int p, bool q, int prefix)
    {
        switch (z)
        {
            case 0:
                if (!Condition(y)) return 5;
                _pc = Pop();
                return 11;
            case 1:
                if (!q) { Pair(p, prefix, stack: true) = Pop(); return 10; }
                switch (p)
                {
                    case 0: _pc = Pop(); return 10;
                    case 1:
                        (_bc, _alternateBc) = (_alternateBc, _bc);
                        (_de, _alternateDe) = (_alternateDe, _de);
                        (_hl, _alternateHl) = (_alternateHl, _hl);
                        return 4;
                    case 2: _pc = Pair(2, prefix); return 4;
                    default: _sp = Pair(2, prefix); return 6;
                }
            case 2:
                ushort jump = FetchWord();
                if (Condition(y)) _pc = jump;
                return 10;
            case 3:
                switch (y)
                {
                    case 0: _pc = FetchWord(); return 10;
                    case 2: Fetch(); return 11; // No I/O devices are attached to the Z80 port bus.
                    case 3: Fetch(); SetA(0xFF); return 11;
                    case 4:
                        ushort value = ReadWord(_sp);
                        WriteWord(_sp, Pair(2, prefix));
                        Pair(2, prefix) = value;
                        return 19;
                    case 5: (_de, _hl) = (_hl, _de); return 4;
                    case 6: SetInterruptMasterEnable(false); return 4;
                    default: SetInterruptMasterEnable(true); _interruptDelay = 2; return 4;
                }
            case 4:
                ushort target = FetchWord();
                if (!Condition(y)) return 10;
                Push(_pc);
                _pc = target;
                return 17;
            case 5:
                if (!q) { Push(Pair(p, prefix, stack: true)); return 11; }
                ushort call = FetchWord();
                Push(_pc);
                _pc = call;
                return 17;
            case 6: Alu(y, Fetch()); return 7;
            default: Push(_pc); _pc = (ushort)(y * 8); return 11;
        }
    }

    private bool Condition(int y) => y switch
    {
        0 => !FlagZ, 1 => FlagZ, 2 => !FlagC, 3 => FlagC,
        4 => (F & Parity) == 0, 5 => (F & Parity) != 0,
        6 => (F & Sign) == 0, _ => (F & Sign) != 0
    };
}
