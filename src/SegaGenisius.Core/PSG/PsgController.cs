namespace SegaGenisius.Core.PSG;

/// <summary>Sound register interface and mono mixer for the YM2612 and SN76489.</summary>
public sealed class PsgController
{
    private readonly Ym2612 _fm = new();
    private readonly Sn76489 _psg = new();
    private readonly Action<short[], int>? _audioCallback;
    private readonly List<short> _pendingSamples = new();

    public byte Status => _fm.Status;
    public int SampleRate { get; }
    public int ChannelCount => _fm.ChannelCount;
    public bool Pal { get; set; }
    private double FmClock => Pal ? 7_600_489 : 7_670_454;
    private double PsgClock => Pal ? 3_546_894 : 3_579_545;

    public PsgController(int sampleRate = 44100, Action<short[], int>? audioCallback = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        SampleRate = sampleRate;
        _audioCallback = audioCallback;
        Reset();
    }

    public void Reset()
    {
        _fm.Reset();
        _psg.Reset();
        _pendingSamples.Clear();
    }

    public void WriteAddressPort(byte address) => WriteAddressPort(0, address);
    public void WriteDataPort(byte value) => WriteDataPort(0, value);
    public void WriteAddressPort(int bank, byte address) => _fm.WriteAddressPort(bank, address);
    public void WriteDataPort(int bank, byte value) => _fm.WriteDataPort(bank, value);
    public void WritePsg(byte value) => _psg.Write(value);

    public void GenerateAudio(short[] buffer, int offset, int count)
    {
        Span<short> output = buffer.AsSpan(offset, count);
        double fmTicks = FmClock / 144 / SampleRate;
        for (int i = 0; i < output.Length; i++)
        {
            double fm = _fm.Sample(fmTicks);
            int psg = _psg.Sample(PsgClock / 32 / SampleRate);
            output[i] = (short)Math.Clamp((int)(fm + psg), short.MinValue, short.MaxValue);
            if (_audioCallback != null)
                _pendingSamples.Add(output[i]);
        }
        if (_pendingSamples.Count >= SampleRate / 20)
            FlushAudio();
    }

    public void FlushAudio()
    {
        if (_pendingSamples.Count == 0)
            return;
        short[] pending = _pendingSamples.ToArray();
        _pendingSamples.Clear();
        _audioCallback?.Invoke(pending, pending.Length);
    }
}
