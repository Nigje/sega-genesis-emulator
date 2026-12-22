namespace SegaGenisius.Core.CPU;

public sealed partial class Cpu68000
{
    private int ExecuteOpcode(ushort opcode)
    {
        int group = opcode >> 12;
        int ea = opcode & 63;
        int register = (opcode >> 9) & 7;
        // The high nibble selects the instruction family. Each family decodes the remaining fields.
        switch (group)
        {
            case 0: return ExecuteImmediate(opcode, ea);
            case 1: return ExecuteMove(opcode, ea, register, size: 1);
            case 2: return ExecuteMove(opcode, ea, register, size: 4);
            case 3: return ExecuteMove(opcode, ea, register, size: 2);
            case 4: return ExecuteMisc(opcode, ea);
            case 5: return ExecuteQuick(opcode, ea);
            case 6: return ExecuteBranch(opcode);
            case 7:
                if ((opcode & 0x0100) != 0)
                    throw Illegal();
                uint value32 = (uint)(sbyte)opcode;
                Registers.D(register, value32);
                LogicFlags(value32, 4);
                return 4;
            case 8: case 9: case 11: case 12: case 13:
                return ExecuteAlu(opcode, group, ea, register);
            case 10: throw new CpuFault(10, _instructionAddress);
            case 14: return ExecuteShift(opcode, ea, register);
            default: throw new CpuFault(11, _instructionAddress);
        }
    }

    private int ExecuteMove(ushort opcode, int source, int destinationRegister, int size)
    {
        int destination = ((opcode >> 3) & 56) | destinationRegister;
        bool moveToAddressRegister = destination is >= 8 and < 16;
        bool sourceIsAddressRegister = source is >= 8 and < 16;
        if ((!moveToAddressRegister && !IsDataAlterable(destination)) ||
            (size == 1 && (moveToAddressRegister || sourceIsAddressRegister)))
            throw Illegal();

        // Resolve the source first because an addressing mode may update its register.
        uint value = ReadOperand(DecodeEffectiveAddress(source, size), size);
        Operand target = DecodeEffectiveAddress(destination, size);
        if (moveToAddressRegister && size == 2)
            value = SignExtendWord(value);
        WriteOperand(target, size, value);
        if (!moveToAddressRegister)
            LogicFlags(value, size);

        return 4 + AccessCycles(source, size) + AccessCycles(destination, size);
    }

    private int ExecuteBranch(ushort opcode)
    {
        uint origin = Registers.PC;
        int condition = (opcode >> 8) & 15;
        bool hasExtensionWord = (byte)opcode == 0;
        int displacement = hasExtensionWord ? (short)FetchWord() : (sbyte)opcode;
        bool branchToSubroutine = condition == 1;
        if (branchToSubroutine)
            Push(Registers.PC);
        else if (!Condition(condition))
            return hasExtensionWord ? 12 : 8;
        Registers.PC = origin + (uint)displacement;
        return branchToSubroutine ? 18 : 10;
    }

    private int ExecuteImmediate(ushort opcode, int ea)
    {
        if ((opcode & 0xF138) == 0x0108)
        {
            int register = (opcode >> 9) & 7;
            uint address = Registers.A(ea & 7) + SignExtendWord(FetchWord());
            int width = (opcode & 0x0040) != 0 ? 4 : 2;
            if ((opcode & 0x0080) != 0)
            {
                uint value = Registers.D(register);
                for (int i = 0; i < width; i++)
                    _memory.WriteByte(address + (uint)(i * 2), (byte)(value >> ((width - i - 1) * 8)));
            }
            else
            {
                uint value = 0;
                for (int i = 0; i < width; i++)
                    value = (value << 8) | _memory.ReadByte(address + (uint)(i * 2));
                WriteOperand(new Operand(OperandKind.DataRegister, (uint)register), width, value);
            }
            return width == 4 ? 24 : 16;
        }
        if ((opcode & 0x0100) != 0 || (opcode & 0xFF00) == 0x0800)
        {
            int operation = (opcode >> 6) & 3;
            if (!IsDataAlterable(ea) && !(operation == 0 && ea is 58 or 59))
                throw Illegal();
            uint bit = (opcode & 0x0100) != 0 ? Registers.D((opcode >> 9) & 7) : FetchWord();
            int width = ea < 8 ? 4 : 1;
            uint mask = 1u << (int)(bit % (width * 8));
            Operand operand = DecodeEffectiveAddress(ea, width);
            uint value = ReadOperand(operand, width);
            Registers.SetFlags(XFlag, NFlag, (value & mask) == 0, CFlag, VFlag);
            switch (operation)
            {
                case 1: WriteOperand(operand, width, value ^ mask); break;
                case 2: WriteOperand(operand, width, value & ~mask); break;
                case 3: WriteOperand(operand, width, value | mask); break;
            }
            return 8 + AccessCycles(ea, width);
        }

        AluOperation op = (AluOperation)((opcode >> 8) & 15);
        if (op is not (AluOperation.Or or AluOperation.And or AluOperation.Subtract or
            AluOperation.Add or AluOperation.ExclusiveOr or AluOperation.Compare))
            throw Illegal();
        if (ea == 60 && (op is AluOperation.Or or AluOperation.And or AluOperation.ExclusiveOr) && (opcode & 0xC0) <= 0x40)
        {
            bool entireStatus = (opcode & 0x40) != 0;
            if (entireStatus)
                RequireSupervisor();
            uint value = FetchWord();
            if (!entireStatus)
                value = (value & 31) | (op == AluOperation.And ? 0xFFE0u : 0u);
            uint status = Registers.SR;
            SetStatus((ushort)(op switch
            {
                AluOperation.Or => status | value,
                AluOperation.And => status & value,
                _ => status ^ value
            }));
            return 20;
        }
        if (!IsDataAlterable(ea))
            throw Illegal();
        int size = Size((opcode >> 6) & 3);
        uint source = Immediate(size);
        Operand target = DecodeEffectiveAddress(ea, size);
        uint result = Calculate(op, ReadOperand(target, size), source, size);
        if (op != AluOperation.Compare)
            WriteOperand(target, size, result);
        return (size == 4 ? 16 : 8) + AccessCycles(ea, size);
    }

    private int ExecuteQuick(ushort opcode, int ea)
    {
        int sizeCode = (opcode >> 6) & 3;
        if (sizeCode == 3)
        {
            int condition = (opcode >> 8) & 15;
            if (ea is >= 8 and < 16)
            {
                uint origin = Registers.PC;
                int displacement = (short)FetchWord();
                if (Condition(condition))
                    return 12;
                Operand counter = new(OperandKind.DataRegister, (uint)(ea & 7));
                ushort value = (ushort)(ReadOperand(counter, 2) - 1);
                WriteOperand(counter, 2, value);
                if (value == ushort.MaxValue)
                    return 14;
                Registers.PC = origin + (uint)displacement;
                return 10;
            }
            if (!IsDataAlterable(ea))
                throw Illegal();
            WriteOperand(DecodeEffectiveAddress(ea, 1), 1, Condition(condition) ? 255u : 0u);
            return 4 + AccessCycles(ea, 1);
        }

        int size = Size(sizeCode);
        uint source = (uint)((opcode >> 9) & 7);
        if (source == 0)
            source = 8;
        bool subtract = (opcode & 0x0100) != 0;
        if (ea is >= 8 and < 16 && size != 1)
        {
            int register = ea & 7;
            uint address = Registers.A(register);
            Registers.A(register, subtract ? address - source : address + source);
            return 8;
        }
        if (!IsDataAlterable(ea))
            throw Illegal();
        Operand target = DecodeEffectiveAddress(ea, size);
        WriteOperand(target, size, Calculate(subtract ? AluOperation.Subtract : AluOperation.Add, ReadOperand(target, size), source, size));
        return (size == 4 ? 8 : 4) + AccessCycles(ea, size);
    }

    private int ExecuteMisc(ushort opcode, int ea)
    {
        switch (opcode)
        {
            case 0x4AFC: throw Illegal();
            case 0x4E70: RequireSupervisor(); _memory.ResetDevices(); return 132;
            case 0x4E71: return 4;
            case 0x4E72: RequireSupervisor(); SetStatus(FetchWord()); Stopped = true; return 4;
            case 0x4E73:
            {
                RequireSupervisor();
                ushort status = (ushort)ReadMemory(Registers.A7, 2);
                Registers.A7 += 2;
                Registers.PC = Pop();
                SetStatus(status);
                return 20;
            }
            case 0x4E75: Registers.PC = Pop(); return 16;
            case 0x4E76:
                if (VFlag)
                    throw new CpuFault(7, Registers.PC);
                return 4;
            case 0x4E77:
                Registers.SR = (ushort)((Registers.SR & 0xFFE0u) | (ReadMemory(Registers.A7, 2) & 31));
                Registers.A7 += 2;
                Registers.PC = Pop();
                return 20;
        }

        if ((opcode & 0xFFF0) == 0x4E40)
            throw new CpuFault(32 + (opcode & 15), Registers.PC);

        int register = opcode & 7;
        switch (opcode & 0xFFF8)
        {
            case 0x4E50:
                uint displacement = SignExtendWord(FetchWord());
                Push(Registers.A(register));
                Registers.A(register, Registers.A7);
                Registers.A7 += displacement;
                return 16;
            case 0x4E58: Registers.A7 = Registers.A(register); Registers.A(register, Pop()); return 12;
            case 0x4E60: RequireSupervisor(); _userStackPointer = Registers.A(register); return 4;
            case 0x4E68: RequireSupervisor(); Registers.A(register, _userStackPointer); return 4;
            case 0x4840:
                uint swapped = System.Numerics.BitOperations.RotateLeft(Registers.D(register), 16);
                Registers.D(register, swapped);
                LogicFlags(swapped, 4);
                return 4;
            case 0x4880:
            case 0x48C0:
                int width = (opcode & 0x0040) != 0 ? 4 : 2;
                uint extended = width == 4 ? SignExtendWord(Registers.D(register)) : (uint)(sbyte)Registers.D(register);
                WriteOperand(new Operand(OperandKind.DataRegister, (uint)register), width, extended);
                LogicFlags(extended, width);
                return 4;
        }

        if ((opcode & 0xFFC0) == 0x4800)
        {
            if (!IsDataAlterable(ea))
                throw Illegal();
            Operand decimalTarget = DecodeEffectiveAddress(ea, 1);
            WriteOperand(decimalTarget, 1, DecimalArithmetic(0, ReadOperand(decimalTarget, 1), subtract: true));
            return 6 + AccessCycles(ea, 1);
        }

        if ((opcode & 0xFB80) == 0x4880)
            return ExecuteMovem(opcode, ea);

        if ((opcode & 0xF1C0) == 0x4180)
        {
            if (ea is >= 8 and < 16)
                throw Illegal();
            int bound = (short)ReadOperand(DecodeEffectiveAddress(ea, 2), 2);
            int value = (short)Registers.D((opcode >> 9) & 7);
            if (value < 0 || value > bound)
            {
                Registers.SetFlags(XFlag, value < 0, ZFlag, CFlag, VFlag);
                throw new CpuFault(6, Registers.PC);
            }
            return 10 + AccessCycles(ea, 2);
        }

        if ((opcode & 0xF1C0) == 0x41C0 || (opcode & 0xFFC0) is 0x4840 or 0x4E80 or 0x4EC0)
        {
            if (!IsControlAddress(ea))
                throw Illegal();
            uint address = DecodeEffectiveAddress(ea, 4).Value;
            if ((opcode & 0xF1C0) == 0x41C0)
            {
                Registers.A((opcode >> 9) & 7, address);
                return AccessCycles(ea, 4);
            }
            switch (opcode & 0xFFC0)
            {
                case 0x4840: Push(address); return 12;
                case 0x4E80: Push(Registers.PC); Registers.PC = address; return 16;
                default: Registers.PC = address; return 8;
            }
        }

        switch (opcode & 0xFFC0)
        {
            case 0x40C0:
                if (!IsDataAlterable(ea))
                    throw Illegal();
                WriteOperand(DecodeEffectiveAddress(ea, 2), 2, Registers.SR);
                return 6 + AccessCycles(ea, 2);
            case 0x46C0: RequireSupervisor(); goto case 0x44C0;
            case 0x44C0:
                if (ea is >= 8 and < 16)
                    throw Illegal();
                ushort status = (ushort)ReadOperand(DecodeEffectiveAddress(ea, 2), 2);
                SetStatus((opcode & 0x0200) != 0 ? status : (ushort)((Registers.SR & 0xFFE0) | (status & 31)));
                return 12 + AccessCycles(ea, 2);
            case 0x4AC0:
                if (!IsDataAlterable(ea))
                    throw Illegal();
                Operand tas = DecodeEffectiveAddress(ea, 1);
                uint old = ReadOperand(tas, 1);
                LogicFlags(old, 1);
                WriteOperand(tas, 1, old | 0x80);
                return 10 + AccessCycles(ea, 1);
        }

        int operation = opcode & 0xFF00;
        if (operation is not (0x4000 or 0x4200 or 0x4400 or 0x4600 or 0x4A00) || !IsDataAlterable(ea))
            throw Illegal();
        int size = Size((opcode >> 6) & 3);
        Operand target = DecodeEffectiveAddress(ea, size);
        uint current = operation == 0x4200 ? 0 : ReadOperand(target, size);
        uint result = operation switch
        {
            0x4000 => Calculate(AluOperation.Subtract, 0, current, size, withExtend: true),
            0x4400 => Calculate(AluOperation.Subtract, 0, current, size),
            0x4600 => ~current,
            _ => current
        };
        if (operation is 0x4200 or 0x4600 or 0x4A00)
            LogicFlags(result, size);
        if (operation != 0x4A00)
            WriteOperand(target, size, result);
        return 4 + AccessCycles(ea, size);
    }

    private int ExecuteMovem(ushort opcode, int ea)
    {
        bool load = (opcode & 0x0400) != 0;
        int size = (opcode & 0x0040) != 0 ? 4 : 2;
        int mode = ea >> 3;
        int addressRegister = ea & 7;
        if (!(IsControlAddress(ea) && (load || ea < 58)) && !(load ? mode == 3 : mode == 4))
            throw Illegal();
        ushort list = FetchWord();
        uint address = mode is 3 or 4 ? Registers.A(addressRegister) : DecodeEffectiveAddress(ea, size).Value;
        int cycles = load ? 12 : 8;
        for (int bit = 0; bit < 16; bit++)
        {
            if ((list & (1 << bit)) == 0)
                continue;
            // Predecrement MOVEM reverses the order encoded in the register mask.
            int register = mode == 4 ? 15 - bit : bit;
            var operand = new Operand(register < 8 ? OperandKind.DataRegister : OperandKind.AddressRegister,
                (uint)(register & 7));
            if (mode == 4)
                address -= (uint)size;
            if (load)
            {
                uint value = ReadMemory(address, size);
                WriteOperand(operand, 4, size == 2 ? SignExtendWord(value) : value);
            }
            else
            {
                WriteMemory(address, size, ReadOperand(operand, size));
            }
            if (mode != 4)
                address += (uint)size;
            cycles += size * 2;
        }
        if (mode is 3 or 4)
            Registers.A(addressRegister, address);
        return cycles;
    }

    private bool Condition(int condition) => condition switch
    {
        0 => true, 1 => false, 2 => !CFlag && !ZFlag, 3 => CFlag || ZFlag,
        4 => !CFlag, 5 => CFlag, 6 => !ZFlag, 7 => ZFlag,
        8 => !VFlag, 9 => VFlag, 10 => !NFlag, 11 => NFlag,
        12 => NFlag == VFlag, 13 => NFlag != VFlag,
        14 => !ZFlag && NFlag == VFlag, _ => ZFlag || NFlag != VFlag
    };
}
