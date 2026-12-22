namespace SegaGenisius.Core.PSG;

/// <summary>SN76489 tone channels, noise channel, and register latch.</summary>
internal sealed class Sn76489
{
    private static readonly int[] Levels =
        [1024, 813, 646, 513, 408, 324, 257, 204, 162, 129, 102, 81, 65, 51, 41, 0];
    private readonly int[] _periods = new int[3];
    private readonly int[] _volumes = new int[4];
    private readonly double[] _phase = new double[4];
    private int _latch;
    private int _noiseControl;
    private int _noiseShift;

    public void Reset()
    {
        Array.Clear(_phase);
        Array.Fill(_volumes, 15);
        Array.Fill(_periods, 1);
        _latch = _noiseControl = 0;
        _noiseShift = 0x8000;
    }

    public void Write(byte value)
    {
        if ((value & 0x80) != 0)
            _latch = (value >> 4) & 7;
        int channel = _latch >> 1;
        if ((_latch & 1) != 0)
            _volumes[channel] = value & 15;
        else if (channel == 3)
        {
            _noiseControl = value & 7;
            _noiseShift = 0x8000;
        }
        else if ((value & 0x80) != 0)
            _periods[channel] = (_periods[channel] & 0x3F0) | (value & 15);
        else
            _periods[channel] = (_periods[channel] & 15) | ((value & 63) << 4);
    }

    public int Sample(double clock)
    {
        int sample = 0;
        for (int channel = 0; channel < 3; channel++)
        {
            _phase[channel] += clock / Math.Max(1, _periods[channel]);
            _phase[channel] %= 1;
            int level = Levels[_volumes[channel]];
            sample += _phase[channel] < 0.5 ? level : -level;
        }

        int rate = _noiseControl & 3;
        int period = rate == 3 ? Math.Max(1, _periods[2]) : 16 << rate;
        _phase[3] += clock / period;
        if (_phase[3] >= 1)
        {
            _phase[3]--;
            int tap = (_noiseControl & 4) != 0 ? _noiseShift ^ (_noiseShift >> 3) : _noiseShift;
            _noiseShift = (_noiseShift >> 1) | ((tap & 1) << 15);
        }
        int noise = Levels[_volumes[3]];
        return sample + ((_noiseShift & 1) != 0 ? noise : -noise);
    }
}
