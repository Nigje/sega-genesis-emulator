namespace SegaGenisius.Core.IO;

public sealed class IoController
{
    private const int SelectLine = 0x40;
    private const int OutputOnlyBit = 0x80;
    private const int IdleInputs = 0x7F;

    private readonly byte[] _data = new byte[3];
    private readonly byte[] _direction = new byte[3];
    private readonly byte[] _buttons = new byte[2];
    private readonly byte[] _serial = new byte[9];
    private readonly Action<byte, byte>? _joystickChanged;

    public IoController(Action<byte, byte>? joystickChanged = null)
    {
        _joystickChanged = joystickChanged;
        Reset();
    }

    public void Reset()
    {
        Array.Clear(_data);
        Array.Clear(_direction);
        Array.Clear(_buttons);
        Array.Clear(_serial);
    }

    public byte ReadRegister(int register) => register switch
    {
        >= 1 and <= 3 => ReadController(register - 1),
        >= 4 and <= 6 => _direction[register - 4],
        >= 7 and <= 15 => _serial[register - 7],
        _ => 0xFF
    };

    public void WriteRegister(int register, byte value)
    {
        switch (register)
        {
            case >= 1 and <= 3: _data[register - 1] = value; break;
            case >= 4 and <= 6: _direction[register - 4] = value; break;
            case >= 7 and <= 15: _serial[register - 7] = value; break;
        }
    }

    private byte ReadController(int port)
    {
        int direction = _direction[port] | OutputOnlyBit;
        bool selectHigh = ((_data[port] | ~direction) & SelectLine) != 0;
        int inputs = IdleInputs;
        if (port < _buttons.Length)
        {
            int released = ~_buttons[port];
            // TH high exposes directions and B/C. TH low exposes Up/Down and A/Start.
            inputs = selectHigh ? SelectLine | (released & 0x3F) : (released & 3) | ((released >> 2) & 0x30);
        }
        return (byte)((_data[port] & direction) | (inputs & ~direction));
    }

    // Buttons are active high in the host API: Up, Down, Left, Right, B, C, A, Start.
    public void SetJoystick(int player, int buttons)
    {
        if ((uint)player >= _buttons.Length)
            throw new ArgumentOutOfRangeException(nameof(player));
        _buttons[player] = (byte)buttons;
        _joystickChanged?.Invoke(PortA, PortB);
    }

    public byte PortA => ReadController(0);
    public byte PortB => ReadController(1);
    public ushort ReadPortA() => (ushort)(0xFF00 | PortA);
    public ushort ReadPortB() => (ushort)(0xFF00 | PortB);
    public void WritePortA(ushort value) => WriteRegister(1, (byte)value);
    public void WritePortB(ushort value) => WriteRegister(2, (byte)value);
    public byte ReadCartridgePort() => 1;
    public void WriteCartridgePort(byte value) { }
}
