using System.Runtime.InteropServices;

namespace SegaGenisius.Emulator;

internal sealed unsafe class AudioOutput : IDisposable
{
    private const int MaxSamples = 1024;
    private static readonly uint BufferSize = (uint)sizeof(BufferHeader);
    private readonly BufferHeader*[] _buffers = new BufferHeader*[4];
    private nint _output;

    public AudioOutput()
    {
        WaveFormat format = new()
        {
            Tag = 1, Channels = 1, SamplesPerSecond = 44100, BytesPerSecond = 88200,
            BlockAlignment = 2, BitsPerSample = 16
        };
        if (waveOutOpen(out _output, uint.MaxValue, ref format, 0, 0, 0) != 0)
        {
            _output = 0;
            return;
        }
        try
        {
            for (int i = 0; i < _buffers.Length; i++)
            {
                var buffer = (BufferHeader*)NativeMemory.AllocZeroed(BufferSize);
                _buffers[i] = buffer;
                buffer->Data = (short*)NativeMemory.Alloc(MaxSamples * sizeof(short));
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Play(ReadOnlySpan<short> samples)
    {
        if (_output == 0 || samples.Length > MaxSamples)
            return;
        foreach (BufferHeader* buffer in _buffers)
        {
            if ((buffer->Flags & 0x10) != 0)
                continue;
            if ((buffer->Flags & 0x02) != 0 && waveOutUnprepareHeader(_output, buffer, BufferSize) != 0)
                continue;
            samples.CopyTo(new Span<short>(buffer->Data, samples.Length));
            buffer->Length = (uint)(samples.Length * sizeof(short));
            if (waveOutPrepareHeader(_output, buffer, BufferSize) == 0)
                waveOutWrite(_output, buffer, BufferSize);
            break;
        }
    }

    public void Dispose()
    {
        if (_output == 0)
            return;
        waveOutReset(_output);
        foreach (BufferHeader* buffer in _buffers)
        {
            if (buffer == null)
                continue;
            if ((buffer->Flags & 0x02) != 0)
                waveOutUnprepareHeader(_output, buffer, BufferSize);
            NativeMemory.Free(buffer->Data);
            NativeMemory.Free(buffer);
        }
        waveOutClose(_output);
        _output = 0;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormat
    {
        public ushort Tag, Channels;
        public uint SamplesPerSecond, BytesPerSecond;
        public ushort BlockAlignment, BitsPerSample, ExtraSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BufferHeader
    {
        public short* Data;
        public uint Length, Recorded;
        public nuint User;
        public uint Flags, Loops;
        public nint Next;
        public nuint Reserved;
    }

    [DllImport("winmm.dll")] private static extern uint waveOutOpen(out nint handle, uint id, ref WaveFormat format, nint callback, nint instance, uint flags);
    [DllImport("winmm.dll")] private static extern uint waveOutPrepareHeader(nint handle, BufferHeader* header, uint size);
    [DllImport("winmm.dll")] private static extern uint waveOutUnprepareHeader(nint handle, BufferHeader* header, uint size);
    [DllImport("winmm.dll")] private static extern uint waveOutWrite(nint handle, BufferHeader* header, uint size);
    [DllImport("winmm.dll")] private static extern uint waveOutReset(nint handle);
    [DllImport("winmm.dll")] private static extern uint waveOutClose(nint handle);
}
