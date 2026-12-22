namespace SegaGenisius.Core.Z80;

public sealed partial class Z80Processor
{
    private void Alu(int operation, byte value)
    {
        int old = A;
        if (operation is >= 4 and <= 6)
        {
            byte result = (byte)(operation switch { 4 => old & value, 5 => old ^ value, _ => old | value });
            SetA(result);
            SetFlags(SignZeroAndParityFlags(result) | (operation == 4 ? Half : 0));
            return;
        }

        bool subtract = operation is 2 or 3 or 7;
        int carry = (operation is 1 or 3) && FlagC ? 1 : 0;
        int wide = subtract ? old - value - carry : old + value + carry;
        byte result8 = (byte)wide;
        int overflow = (old ^ result8) & (subtract ? old ^ value : ~(old ^ value)) & 128;
        if (operation != 7) SetA(result8);
        SetFlags(SignAndZeroFlags(result8) | ((old ^ value ^ result8) & Half) | (overflow != 0 ? Parity : 0) |
            (subtract ? Negative : 0) | (wide is < 0 or > 255 ? Carry : 0));
    }

    private void ExecuteAccumulator(int operation)
    {
        switch (operation)
        {
            case 4:
                int adjust = FlagH || (!FlagN && (A & 15) > 9) ? 6 : 0;
                bool carry = FlagC || (!FlagN && A > 0x99);
                if (carry) adjust |= 0x60;
                byte previous = A;
                SetA((byte)(FlagN ? A - adjust : A + adjust));
                SetFlags(SignZeroAndParityFlags(A) | (F & Negative) | (carry ? Carry : 0) | ((previous ^ A) & Half));
                break;
            case 5: SetA((byte)~A); SetFlags((F & 0xC5) | (A & 0x28) | Half | Negative); break;
            case 6: SetFlags((F & 0xC4) | (A & 0x28) | Carry); break;
            case 7: SetFlags((F & 0xC4) | (A & 0x28) | (FlagC ? Half : Carry)); break;
            default:
                (byte value, bool outBit) = Rotate(operation, A);
                SetA(value);
                SetFlags((F & 0xC4) | (value & 0x28) | (outBit ? Carry : 0));
                break;
        }
    }

    private (byte Value, bool Carry) Rotate(int operation, byte value)
    {
        bool high = (value & 128) != 0;
        bool low = (value & 1) != 0;
        return operation switch
        {
            0 => ((byte)((value << 1) | (high ? 1 : 0)), high),
            1 => ((byte)((value >> 1) | (low ? 128 : 0)), low),
            2 => ((byte)((value << 1) | (FlagC ? 1 : 0)), high),
            3 => ((byte)((value >> 1) | (FlagC ? 128 : 0)), low),
            4 => ((byte)(value << 1), high),
            5 => ((byte)((value >> 1) | (value & 128)), low),
            6 => ((byte)((value << 1) | 1), high),
            _ => ((byte)(value >> 1), low)
        };
    }
}
