using System.Diagnostics.CodeAnalysis;

namespace SegaGenisius.Core.CPU;

/// <summary>
/// Motorola 68000 register state.
/// 8 data registers (D0-D7), 8 address registers (A0-A7),
/// Program Counter, and Status Register with condition codes.
/// </summary>
public sealed class Registers
{
    // Data registers (32-bit, D0-D7)
    public uint D0 { get; set; }
    public uint D1 { get; set; }
    public uint D2 { get; set; }
    public uint D3 { get; set; }
    public uint D4 { get; set; }
    public uint D5 { get; set; }
    public uint D6 { get; set; }
    public uint D7 { get; set; }

    // Address registers (32-bit, A0-A7), A7 is stack pointer
    public uint A0 { get; set; }
    public uint A1 { get; set; }
    public uint A2 { get; set; }
    public uint A3 { get; set; }
    public uint A4 { get; set; }
    public uint A5 { get; set; }
    public uint A6 { get; set; }
    public uint A7 { get; set; }  // Active stack pointer

    // Program counter
    public uint PC { get; set; }

    // Status Register (16-bit)
    public ushort SR { get; set; }

    // Internal state
    private ExceptionType _pendingException = ExceptionType.Reset;
    private bool _halted = false;
    private bool _addressErrorFlag = false;

    public bool IsHalted => _halted;
    public bool HasPendingException => _pendingException != ExceptionType.Reset;
    public ExceptionType PendingException => _pendingException;

    // Condition Code flags (extracted from SR)
    public bool XFlag => (SR & 0x0010) != 0;
    public bool NFlag => (SR & 0x0008) != 0;
    public bool ZFlag => (SR & 0x0004) != 0;
    public bool CFlag => (SR & 0x0001) != 0;
    public bool VFlag => (SR & 0x0002) != 0;

    public ushort InterruptMask => (ushort)((SR >> 8) & 0x0007);
    public bool TraceFlag => (SR & 0x8000) != 0;
    public bool ExtendFlag => XFlag;

    public bool AddressErrorFlag
    {
        get => _addressErrorFlag;
        set => _addressErrorFlag = value;
    }

    /// <summary>
    /// Data register access (D0-D7) by numeric index 0-7.
    /// </summary>
    public uint D(int index) => index switch
    {
        0 => D0, 1 => D1, 2 => D2, 3 => D3,
        4 => D4, 5 => D5, 6 => D6, 7 => D7,
        _ => throw new ArgumentOutOfRangeException(nameof(index), "Data register index must be 0-7")
    };

    /// <summary>
    /// Address register access (A0-A7) by numeric index 0-7.
    /// </summary>
    public uint A(int index) => index switch
    {
        0 => A0, 1 => A1, 2 => A2, 3 => A3,
        4 => A4, 5 => A5, 6 => A6, 7 => A7,
        _ => throw new ArgumentOutOfRangeException(nameof(index), "Address register index must be 0-7")
    };

    /// <summary>
    /// Set data register by index.
    /// </summary>
    public void D(int index, uint value)
    {
        switch (index)
        {
            case 0: D0 = value; break;
            case 1: D1 = value; break;
            case 2: D2 = value; break;
            case 3: D3 = value; break;
            case 4: D4 = value; break;
            case 5: D5 = value; break;
            case 6: D6 = value; break;
            case 7: D7 = value; break;
            default: throw new ArgumentOutOfRangeException(nameof(index));
        }
    }

    /// <summary>
    /// Set address register by index.
    /// </summary>
    public void A(int index, uint value)
    {
        switch (index)
        {
            case 0: A0 = value; break;
            case 1: A1 = value; break;
            case 2: A2 = value; break;
            case 3: A3 = value; break;
            case 4: A4 = value; break;
            case 5: A5 = value; break;
            case 6: A6 = value; break;
            case 7: A7 = value; break;
            default: throw new ArgumentOutOfRangeException(nameof(index));
        }
    }

    public void SetConditionCodes(uint result, bool isSigned = false)
    {
        SetFlags(XFlag, (result & 0x80000000u) != 0, result == 0, false, false);
    }

    public void SetInterruptMask(ushort priority)
    {
        SR = (ushort)((SR & 0xF8FF) | ((priority & 7) << 8));
    }

    public ushort GetInterruptMask() => InterruptMask;

    public void SetFlags(bool x, bool n, bool z, bool c, bool v)
    {
        SR &= 0xFFE0;
        if (x) SR |= 0x0010;
        if (n) SR |= 0x0008;
        if (z) SR |= 0x0004;
        if (c) SR |= 0x0001;
        if (v) SR |= 0x0002;
    }

    [SuppressMessage("Performance", "CA1822", Justification = "State dump for debugging")]
    public string Dump() =>
        $"PC={PC:X8} SR={SR:X4} " +
        $"D0={D0:X8} D1={D1:X8} D2={D2:X8} D3={D3:X8} " +
        $"D4={D4:X8} D5={D5:X8} D6={D6:X8} D7={D7:X8} " +
        $"A0={A0:X8} A1={A1:X8} A2={A2:X8} A3={A3:X8} " +
        $"A4={A4:X8} A5={A5:X8} A6={A6:X8} A7={A7:X8} " +
        $"Flags:X={XFlag} N={NFlag} Z={ZFlag} C={CFlag} V={VFlag}";
}

