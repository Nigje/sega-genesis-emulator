namespace SegaGenisius.Core.Z80;

public sealed partial class Z80Processor
{
    private int ExecuteCb(int opcode, ushort address, bool indexed)
    {
        int group = opcode >> 6;
        int operation = (opcode >> 3) & 7;
        int register = opcode & 7;
        byte value = indexed ? ReadByte(address) : ReadRegister(register, 0, address);
        if (group == 1)
        {
            int tested = value & (1 << operation);
            SetFlags((F & Carry) | Half | (tested == 0 ? Zero | Parity : tested & Sign) | (value & 0x28));
            return indexed ? 16 : register == 6 ? 12 : 8;
        }

        byte result;
        if (group == 0)
        {
            (result, bool carry) = Rotate(operation, value);
            SetFlags(SignZeroAndParityFlags(result) | (carry ? Carry : 0));
        }
        else
            result = (byte)(group == 2 ? value & ~(1 << operation) : value | (1 << operation));
        if (indexed) WriteByte(address, result);
        if (!indexed || register != 6) WriteRegister(register, 0, address, result);
        return indexed ? 19 : register == 6 ? 15 : 8;
    }

    private int ExecuteEd(int opcode)
    {
        if (opcode is >= 0x40 and < 0x80)
        {
            int y = (opcode >> 3) & 7;
            bool q = (y & 1) != 0;
            switch (opcode & 7)
            {
                case 0:
                    if (y != 6) WriteRegister(y, 0, _hl, 0xFF);
                    SetFlags(SignZeroAndParityFlags(0xFF) | (F & Carry));
                    return 12;
                case 1: return 12;
                case 2:
                    int addend = Pair(y >> 1);
                    int result = q ? _hl + addend + (F & Carry) : _hl - addend - (F & Carry);
                    int overflow = (_hl ^ result) & (q ? ~(_hl ^ addend) : _hl ^ addend) & 0x8000;
                    int flags = ((result >> 8) & 0xA8) | ((ushort)result == 0 ? Zero : 0) |
                        (((_hl ^ addend ^ result) & 0x1000) != 0 ? Half : 0) |
                        (overflow != 0 ? Parity : 0) | (q ? 0 : Negative) | (result is < 0 or > 0xFFFF ? Carry : 0);
                    _hl = (ushort)result;
                    SetFlags(flags);
                    return 15;
                case 3:
                    ushort address = FetchWord();
                    if (q) Pair(y >> 1) = ReadWord(address);
                    else WriteWord(address, Pair(y >> 1));
                    return 20;
                case 4:
                    byte old = A;
                    SetA(0);
                    Alu(2, old);
                    return 8;
                case 5: _pc = Pop(); InterruptMasterEnabled = _iff2; return 14;
                case 6: InterruptMode = y switch { 2 or 6 => 1, 3 or 7 => 2, _ => 0 }; return 8;
                case 7:
                    switch (y)
                    {
                        case 0: _i = A; return 9;
                        case 1: _r = A; return 9;
                        case 2:
                        case 3:
                            SetA(y == 2 ? _i : _r);
                            SetFlags(SignAndZeroFlags(A) | (F & Carry) | (_iff2 ? Parity : 0));
                            return 9;
                        case 4:
                        case 5:
                            byte memory = ReadByte(_hl);
                            byte previous = A;
                            if (y == 4)
                            {
                                WriteByte(_hl, (byte)((A << 4) | (memory >> 4)));
                                SetA((byte)((previous & 0xF0) | (memory & 15)));
                            }
                            else
                            {
                                WriteByte(_hl, (byte)((memory << 4) | (A & 15)));
                                SetA((byte)((previous & 0xF0) | (memory >> 4)));
                            }
                            SetFlags(SignZeroAndParityFlags(A) | (F & Carry));
                            return 18;
                    }
                    break;
            }
        }
        if ((opcode & 0xE6) == 0xA0)
        {
            bool compare = (opcode & 1) != 0;
            int step = (opcode & 8) != 0 ? -1 : 1;
            byte value = ReadByte(_hl);
            _hl = (ushort)(_hl + step);
            _bc--;
            if (compare)
            {
                byte difference = (byte)(A - value);
                SetFlags(SignAndZeroFlags(difference) | (F & Carry) | ((A ^ value ^ difference) & Half) | Negative | (_bc != 0 ? Parity : 0));
            }
            else
            {
                WriteByte(_de, value);
                _de = (ushort)(_de + step);
                SetFlags((F & (Sign | Zero | Carry)) | (_bc != 0 ? Parity : 0));
            }
            if ((opcode & 0x10) != 0 && _bc != 0 && (!compare || !FlagZ))
            {
                _pc -= 2;
                return 21;
            }
            return 16;
        }
        return 8;
    }
}
