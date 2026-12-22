namespace SegaGenisius.Core.CPU;

public enum ExceptionType
{
    Reset = 0,
    AddressError = 3,
    IllegalInstruction = 4,
    ZeroDivide = 5,
    Check = 6,
    TrapOverflow = 7,
    PrivilegeViolation = 8,
    Trace = 9,
    LineA = 10,
    LineF = 11,
    FormatError = 14,
    UninitializedInterrupt = 15,
    InterruptLevel1 = 25,
    InterruptLevel2 = 26,
    InterruptLevel3 = 27,
    InterruptLevel4 = 28,
    InterruptLevel5 = 29,
    InterruptLevel6 = 30,
    InterruptLevel7 = 31,
    InterruptNMI = InterruptLevel7
}
