namespace SegaGenisius.Core.CPU;

public sealed partial class Cpu68000
{
    private ushort FetchWord()
    {
        ushort value = (ushort)ReadMemory(Registers.PC, 2);
        Registers.PC += 2;
        return value;
    }

    private uint Immediate(int size)
    {
        if (size != 4)
            return FetchWord() & Mask(size);
        uint value = ReadMemory(Registers.PC, 4);
        Registers.PC += 4;
        return value;
    }

    private uint ReadMemory(uint address, int size)
    {
        if (size != 1 && (address & 1) != 0)
            throw new CpuFault(3, _instructionAddress);
        return size switch { 1 => _memory.ReadByte(address), 2 => _memory.ReadWord(address), _ => _memory.ReadLong(address) };
    }

    private void WriteMemory(uint address, int size, uint value)
    {
        if (size != 1 && (address & 1) != 0)
            throw new CpuFault(3, _instructionAddress);
        switch (size)
        {
            case 1: _memory.WriteByte(address, (byte)value); break;
            case 2: _memory.WriteWord(address, (ushort)value); break;
            default: _memory.WriteLong(address, value); break;
        }
    }

    private void Push(uint value)
    {
        Registers.A7 -= 4;
        WriteMemory(Registers.A7, 4, value);
    }

    private uint Pop()
    {
        uint value = ReadMemory(Registers.A7, 4);
        Registers.A7 += 4;
        return value;
    }

    private static uint Mask(int size) => uint.MaxValue >> (32 - size * 8);
    private static uint Sign(int size) => 1u << (size * 8 - 1);
    private static uint SignExtendWord(uint value) => (uint)(short)value;
    private int Size(int code) => code == 3 ? throw Illegal() : 1 << code;

    private enum OperandKind
    {
        DataRegister,
        AddressRegister,
        Memory,
        Immediate
    }

    private readonly record struct Operand(OperandKind Kind, uint Value);
    private static bool IsDataAlterable(int ea) => ea < 8 || ea is >= 16 and <= 57;
    private static bool IsControlAddress(int ea) => ea is >= 16 and < 24 or >= 40 and <= 59;

    private Operand DecodeEffectiveAddress(int ea, int size)
    {
        int register = ea & 7;
        uint address = Registers.A(register);
        // Byte accesses through A7 still move the stack pointer by a word.
        uint step = (uint)(register == 7 && size == 1 ? 2 : size);
        switch (ea >> 3)
        {
            case 0: return new Operand(OperandKind.DataRegister, (uint)register);
            case 1: return new Operand(OperandKind.AddressRegister, (uint)register);
            case 2: break; // Address register indirect.
            case 3: // Postincrement returns the original address.
                Registers.A(register, address + step);
                break;
            case 4: // Predecrement returns the updated address.
                address -= step;
                Registers.A(register, address);
                break;
            case 5: address += SignExtendWord(FetchWord()); break;
            case 6: address = Indexed(address); break;
            case 7:
                switch (register)
                {
                    case 0: address = SignExtendWord(FetchWord()); break;
                    case 1: address = Immediate(4); break;
                    case 2:
                        // Use the extension word's address as the PC-relative base.
                        uint pcBase = Registers.PC;
                        address = pcBase + SignExtendWord(FetchWord());
                        break;
                    case 3: address = Indexed(Registers.PC); break;
                    case 4: return new Operand(OperandKind.Immediate, Immediate(size));
                    default: throw Illegal();
                }
                break;
        }
        return new Operand(OperandKind.Memory, address);
    }

    private uint Indexed(uint address)
    {
        ushort extension = FetchWord();
        int register = (extension >> 12) & 7;
        uint index = (extension & 0x8000) != 0 ? Registers.A(register) : Registers.D(register);
        if ((extension & 0x0800) == 0)
            index = SignExtendWord(index);
        return address + index + (uint)(sbyte)extension;
    }

    private uint ReadOperand(Operand operand, int size) => (operand.Kind switch
    {
        OperandKind.DataRegister => Registers.D((int)operand.Value),
        OperandKind.AddressRegister => Registers.A((int)operand.Value),
        OperandKind.Immediate => operand.Value,
        _ => ReadMemory(operand.Value, size)
    }) & Mask(size);

    private void WriteOperand(Operand operand, int size, uint value)
    {
        switch (operand.Kind)
        {
            case OperandKind.DataRegister:
                int register = (int)operand.Value;
                uint mask = Mask(size);
                Registers.D(register, (Registers.D(register) & ~mask) | (value & mask));
                break;
            case OperandKind.AddressRegister: Registers.A((int)operand.Value, value); break;
            default: WriteMemory(operand.Value, size, value); break;
        }
    }

    private static int AccessCycles(int ea, int size)
    {
        int cycles = (ea >> 3) switch
        {
            0 or 1 => 0, 2 or 3 => 4, 4 => 6, 5 => 8, 6 => 10,
            _ => (ea & 7) switch { 0 or 2 => 8, 1 => 12, 3 => 10, _ => 4 }
        };
        return cycles == 0 ? 0 : cycles + (size == 4 ? 4 : 0);
    }
}
