namespace SegaGenisius.Core.PSG;

/// <summary>YM2612 register state, timers, FM channels, and DAC.</summary>
internal sealed class Ym2612
{
    private readonly byte[] _address = new byte[2];
    private readonly Channel[] _channels = [new(), new(), new(), new(), new(), new()];
    private byte _dac;
    private bool _dacEnabled;
    private int _timerA, _timerB, _timerControl;
    private double _timerAPhase, _timerBPhase;

    public int ChannelCount => _channels.Length;
    public byte Status { get; private set; }

    public void Reset()
    {
        Array.Clear(_address);
        _dac = 128;
        _dacEnabled = false;
        _timerA = _timerB = _timerControl = 0;
        _timerAPhase = _timerBPhase = 0;
        Status = 0;
        foreach (Channel channel in _channels)
            channel.Reset();
    }

    public double Sample(double ticks)
    {
        AdvanceTimers(ticks);
        double mix = 0;
        for (int channel = 0; channel < _channels.Length; channel++)
        {
            double fm = _channels[channel].Sample(ticks);
            mix += channel == 5 && _dacEnabled ? (_dac - 128) * 55 : fm * 3600;
        }
        return mix;
    }

    public void WriteAddressPort(int bank, byte address) => _address[bank] = address;

    public void WriteDataPort(int bank, byte value)
    {
        int register = _address[bank];
        if (bank == 0)
        {
            switch (register)
            {
                case 0x24: _timerA = (_timerA & 3) | (value << 2); return;
                case 0x25: _timerA = (_timerA & 0x3FC) | (value & 3); return;
                case 0x26: _timerB = value; return;
                case 0x27:
                    Status &= (byte)~((value >> 4) & 3);
                    if ((value & 1) != 0 && (_timerControl & 1) == 0) _timerAPhase = 0;
                    if ((value & 2) != 0 && (_timerControl & 2) == 0) _timerBPhase = 0;
                    _timerControl = value;
                    return;
                case 0x28:
                    int keyChannel = value & 3;
                    if (keyChannel != 3)
                        _channels[keyChannel + ((value & 4) != 0 ? 3 : 0)].SetKeys(value >> 4);
                    return;
                case 0x2A: _dac = value; return;
                case 0x2B: _dacEnabled = (value & 0x80) != 0; return;
            }
        }

        int channel = register & 3;
        if (register >= 0x30 && channel < 3)
            _channels[channel + bank * 3].Write(register, value);
    }

    private void AdvanceTimers(double ticks)
    {
        if ((_timerControl & 1) != 0)
        {
            _timerAPhase += ticks;
            int period = 1024 - _timerA;
            if (_timerAPhase >= period)
            {
                _timerAPhase %= period;
                if ((_timerControl & 4) != 0) Status |= 1;
            }
        }
        if ((_timerControl & 2) != 0)
        {
            _timerBPhase += ticks;
            int period = (256 - _timerB) * 16;
            if (_timerBPhase >= period)
            {
                _timerBPhase %= period;
                if ((_timerControl & 8) != 0) Status |= 2;
            }
        }
    }

    private sealed class Channel
    {
        private readonly Operator[] _operators = [new(), new(), new(), new()];
        private int _frequency;
        private int _frequencyHigh;
        private int _algorithm;
        private int _feedback;
        private bool _audible;
        private double _previous;

        public void Reset()
        {
            _frequency = _frequencyHigh = _algorithm = _feedback = 0;
            _audible = true;
            _previous = 0;
            foreach (Operator op in _operators)
                op.Reset();
        }

        public void SetKeys(int keys)
        {
            for (int i = 0; i < _operators.Length; i++)
                _operators[i].SetKey((keys & (1 << i)) != 0);
        }

        public void Write(int register, byte value)
        {
            switch (register & 0xFC)
            {
                case 0xA0: _frequency = value | (_frequencyHigh << 8); return;
                case 0xA4: _frequencyHigh = value & 0x3F; return;
                case 0xB0: _algorithm = value & 7; _feedback = (value >> 3) & 7; return;
                case 0xB4: _audible = (value & 0xC0) != 0; return;
            }
            int slot = (register >> 2) & 3;
            slot = ((slot & 1) << 1) | (slot >> 1);
            _operators[slot].Write(register & 0xF0, value);
        }

        public double Sample(double ticks)
        {
            double phaseStep = Math.ScaleB((_frequency & 0x7FF) * ticks, (_frequency >> 11) - 21);
            double a = _operators[0].Sample(phaseStep, _feedback == 0 ? 0 : _previous * _feedback / 4);
            _previous = a;
            double b = _operators[1].Sample(phaseStep, _algorithm is 0 or 3 or 4 or 5 or 6 ? a * 4 : 0);
            double c = _operators[2].Sample(phaseStep, _algorithm switch { 0 => b * 4, 1 => (a + b) * 4, 2 => b * 4, 5 => a * 4, _ => 0 });
            double d = _operators[3].Sample(phaseStep, _algorithm switch
            {
                0 or 1 or 4 => c * 4, 2 => (a + c) * 4, 3 => (b + c) * 4, 5 => a * 4, _ => 0
            });
            if (!_audible)
                return 0;
            return _algorithm switch { 4 => b + d, 5 or 6 => b + c + d, 7 => a + b + c + d, _ => d };
        }
    }

    private sealed class Operator
    {
        private enum Envelope { Silent, Attack, Decay, Sustain, Release }

        private Envelope _stage;
        private double _phase, _amplitude, _attenuation, _sustain;
        private int _attack, _decay, _sustainRate, _release;
        private double _multiple;
        private bool _key;

        public void Reset()
        {
            _stage = Envelope.Silent;
            _phase = _amplitude = _sustain = 0;
            _attenuation = 1;
            _multiple = 0.5;
            _attack = _decay = _sustainRate = _release = 0;
            _key = false;
        }

        public void SetKey(bool down)
        {
            if (down && !_key)
            {
                _phase = 0;
                _stage = Envelope.Attack;
            }
            if (!down && _key)
                _stage = Envelope.Release;
            _key = down;
        }

        public void Write(int register, byte value)
        {
            switch (register)
            {
                case 0x30: _multiple = (value & 15) == 0 ? 0.5 : value & 15; break;
                case 0x40: _attenuation = Math.Pow(10, -(value & 127) * 0.75 / 20); break;
                case 0x50: _attack = value & 31; break;
                case 0x60: _decay = value & 31; break;
                case 0x70: _sustainRate = value & 31; break;
                case 0x80:
                    _sustain = Math.Pow(10, -(value >> 4) * 3 / 20.0);
                    _release = (value & 15) * 2 + 1;
                    break;
            }
        }

        private static double Rate(int rate) => rate == 0 ? 0 : Math.ScaleB(1.0 / 32768, rate / 3);

        public double Sample(double phaseStep, double modulation)
        {
            switch (_stage)
            {
                case Envelope.Silent: return 0;
                case Envelope.Attack:
                    _amplitude += Rate(_attack) * 8;
                    if (_amplitude >= 1) { _amplitude = 1; _stage = Envelope.Decay; }
                    break;
                case Envelope.Decay:
                    _amplitude -= Rate(_decay);
                    if (_amplitude <= _sustain) { _amplitude = _sustain; _stage = Envelope.Sustain; }
                    break;
                case Envelope.Sustain: _amplitude -= Rate(_sustainRate); break;
                case Envelope.Release: _amplitude -= Rate(_release); break;
            }
            if (_amplitude <= 0)
            {
                _amplitude = 0;
                if (_stage != Envelope.Attack)
                    _stage = Envelope.Silent;
                return 0;
            }
            _phase += phaseStep * _multiple;
            _phase %= 1;
            return Math.Sin(_phase * Math.Tau + modulation) * _amplitude * _attenuation;
        }
    }
}
