namespace SegaGenisius.Core.CPU;

public sealed partial class Cpu68000
{
    // Values match the operation field used by immediate ALU instructions.
    private enum AluOperation
    {
        Or = 0,
        And = 2,
        Subtract = 4,
        Add = 6,
        ExclusiveOr = 10,
        Compare = 12
    }

    private int ExecuteAlu(ushort opcode, int group, int ea, int register)
    {
        if (group is 8 or 12 && (opcode & 0x01F0) == 0x0100)
        {
            int mode = (opcode & 8) != 0 ? 32 : 0;
            uint source = ReadOperand(DecodeEffectiveAddress(mode | (ea & 7), 1), 1);
            Operand destination = DecodeEffectiveAddress(mode | register, 1);
            WriteOperand(destination, 1, DecimalArithmetic(ReadOperand(destination, 1), source, subtract: group == 8));
            return mode == 0 ? 6 : 18;
        }

        int opmode = (opcode >> 6) & 7;
        if (group == 12 && (opcode & 0xF100) == 0xC100 && (opcode & 0x00F8) is 0x40 or 0x48 or 0x88)
        {
            Operand first = new((opcode & 0x00F8) == 0x48 ? OperandKind.AddressRegister : OperandKind.DataRegister, (uint)register);
            Operand second = new((opcode & 8) != 0 ? OperandKind.AddressRegister : OperandKind.DataRegister, (uint)(ea & 7));
            uint old = ReadOperand(first, 4);
            WriteOperand(first, 4, ReadOperand(second, 4));
            WriteOperand(second, 4, old);
            return 6;
        }
        if (opmode is 3 or 7)
        {
            if (group is 8 or 12)
                return MultiplyDivide(ea, register, opmode == 7, group == 8);
            int size = opmode == 3 ? 2 : 4;
            uint source = ReadOperand(DecodeEffectiveAddress(ea, size), size);
            if (size == 2)
                source = SignExtendWord(source);
            uint destination = Registers.A(register);
            if (group == 11)
                Calculate(AluOperation.Compare, destination, source, 4);
            else
                Registers.A(register, group == 9 ? destination - source : destination + source);
            return 8 + AccessCycles(ea, size);
        }

        int width = Size(opmode & 3);
        if (group is 9 or 13 && (opcode & 0x0130) == 0x0100)
        {
            int mode = (opcode & 8) != 0 ? 32 : 0;
            uint value = ReadOperand(DecodeEffectiveAddress(mode | (ea & 7), width), width);
            Operand destination = DecodeEffectiveAddress(mode | register, width);
            WriteOperand(destination, width, Calculate(group == 9 ? AluOperation.Subtract : AluOperation.Add, ReadOperand(destination, width), value, width, withExtend: true));
            return mode == 0 ? 8 : 18;
        }
        if (group == 11 && (opcode & 0x0138) == 0x0108)
        {
            uint source = ReadOperand(DecodeEffectiveAddress(24 | (ea & 7), width), width);
            uint destination = ReadOperand(DecodeEffectiveAddress(24 | register, width), width);
            Calculate(AluOperation.Compare, destination, source, width);
            return width == 4 ? 20 : 12;
        }

        bool toEa = opmode >= 4;
        if ((toEa && (!IsDataAlterable(ea) || (group != 11 && ea < 16))) ||
            (!toEa && ea is >= 8 and < 16 && (width == 1 || group is 8 or 12)))
            throw Illegal();
        Operand effective = DecodeEffectiveAddress(ea, width);
        Operand data = new(OperandKind.DataRegister, (uint)register);
        Operand target = toEa ? effective : data;
        AluOperation operation = group switch
        {
            8 => AluOperation.Or,
            9 => AluOperation.Subtract,
            11 => toEa ? AluOperation.ExclusiveOr : AluOperation.Compare,
            12 => AluOperation.And,
            _ => AluOperation.Add
        };
        uint result = Calculate(operation, ReadOperand(target, width), ReadOperand(toEa ? data : effective, width), width);
        if (operation != AluOperation.Compare)
            WriteOperand(target, width, result);
        return (width == 4 ? 8 : 4) + AccessCycles(ea, width);
    }

    private int MultiplyDivide(int ea, int register, bool signed, bool divide)
    {
        if (ea is >= 8 and < 16)
            throw Illegal();
        uint value = ReadOperand(DecodeEffectiveAddress(ea, 2), 2);
        uint data = Registers.D(register);
        if (!divide)
        {
            uint product = signed ? (uint)((short)data * (short)value) : (ushort)data * value;
            Registers.D(register, product);
            LogicFlags(product, 4);
            return 70 + AccessCycles(ea, 2);
        }
        if (value == 0)
            throw new CpuFault(5, Registers.PC);
        long dividend = signed ? (int)data : data;
        long divisor = signed ? (short)value : value;
        long quotient = dividend / divisor;
        bool overflow = signed ? quotient is < short.MinValue or > short.MaxValue : quotient > ushort.MaxValue;
        if (overflow)
            Registers.SetFlags(XFlag, NFlag, ZFlag, false, true);
        else
        {
            Registers.D(register, ((uint)(ushort)(dividend % divisor) << 16) | (uint)(ushort)quotient);
            LogicFlags((ushort)quotient, 2);
        }
        return 140 + AccessCycles(ea, 2);
    }

    private int ExecuteShift(ushort opcode, int ea, int register)
    {
        bool memory = (opcode & 0x00C0) == 0x00C0;
        if (memory && (!IsDataAlterable(ea) || ea < 16 || (opcode & 0x0800) != 0))
            throw Illegal();
        int width = memory ? 2 : Size((opcode >> 6) & 3);
        int operation = memory ? (opcode >> 9) & 3 : (opcode >> 3) & 3;
        bool left = (opcode & 0x0100) != 0;
        int count = memory ? 1 : (opcode & 0x20) != 0 ? (int)(Registers.D(register) & 63) : register == 0 ? 8 : register;
        Operand operand = DecodeEffectiveAddress(memory ? ea : ea & 7, width);
        uint value = ReadOperand(operand, width);
        uint sign = Sign(width);
        uint mask = Mask(width);
        bool extend = XFlag;
        bool carry = count == 0 && operation == 2 && extend;
        bool overflow = false;
        for (int i = 0; i < count; i++)
        {
            uint previous = value;
            carry = left ? (value & sign) != 0 : (value & 1) != 0;
            bool incoming = operation == 2 ? extend : operation == 3 && carry;
            value = left
                ? ((value << 1) | (incoming ? 1u : 0u)) & mask
                : (value >> 1) | (incoming || (operation == 0 && (value & sign) != 0) ? sign : 0u);
            if (operation < 3)
                extend = carry;
            if (left && operation == 0)
                overflow |= ((value ^ previous) & sign) != 0;
        }
        WriteOperand(operand, width, value);
        Registers.SetFlags(extend, (value & sign) != 0, value == 0, carry, overflow);
        return memory ? 8 + AccessCycles(ea, 2) : (width == 4 ? 8 : 6) + count * 2;
    }

    private byte DecimalArithmetic(uint destination, uint source, bool subtract)
    {
        int extend = XFlag ? 1 : 0;
        int low = (int)(destination & 15) + (subtract ? -(int)(source & 15) - extend : (int)(source & 15) + extend);
        int binary = (int)destination + (subtract ? -(int)source - extend : (int)source + extend);
        int adjusted = binary;
        if (subtract ? low < 0 : low > 9)
            adjusted += subtract ? -6 : 6;
        bool carry = subtract ? binary < 0 : adjusted > 0x99;
        if (carry)
            adjusted += subtract ? -0x60 : 0x60;
        byte result = (byte)adjusted;
        Registers.SetFlags(carry, (result & 0x80) != 0, ZFlag && result == 0, carry, VFlag);
        return result;
    }

    private uint Calculate(AluOperation op, uint destination, uint source, int size, bool withExtend = false)
    {
        if (op is AluOperation.Subtract or AluOperation.Add or AluOperation.Compare)
        {
            bool subtract = op != AluOperation.Add;
            uint mask = Mask(size);
            uint sign = Sign(size);
            uint extend = withExtend && XFlag ? 1u : 0u;
            uint result = (subtract ? destination - source - extend : destination + source + extend) & mask;
            bool carry = subtract ? (ulong)source + extend > destination : (ulong)destination + source + extend > mask;
            bool overflow = ((destination ^ result) & (subtract ? destination ^ source : ~(destination ^ source)) & sign) != 0;
            Registers.SetFlags(op == AluOperation.Compare ? XFlag : carry, (result & sign) != 0, result == 0 && (!withExtend || ZFlag), carry, overflow);
            return result;
        }

        uint value = op switch
        {
            AluOperation.Or => destination | source,
            AluOperation.And => destination & source,
            _ => destination ^ source
        };
        LogicFlags(value, size);
        return value;
    }

    private void LogicFlags(uint value, int size) =>
        Registers.SetFlags(XFlag, (value & Sign(size)) != 0, (value & Mask(size)) == 0, false, false);
}
