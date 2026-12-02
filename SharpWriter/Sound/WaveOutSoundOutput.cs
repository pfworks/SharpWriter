using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading.Tasks;

namespace SharpWriter.Sound;

/// <summary>Somewhere typewriter sounds go.</summary>
public interface ISoundOutput : IDisposable
{
    void Play(TypewriterSound sound);
}

/// <summary>Where sounds go when there is nowhere to play them.</summary>
public sealed class SilentSoundOutput : ISoundOutput
{
    public void Play(TypewriterSound sound) { }
    public void Dispose() { }
}

/// <summary>
/// Plays the synthesised sounds through Windows' waveOut API, which every
/// version of Windows has and which needs no package. Avalonia has no audio of
/// its own.
///
/// Several voices — separate waveOut devices — so a keystroke does not cut off
/// the bell or the carriage return before it, and typing fast never waits for a
/// sound to end. A voice still playing is only taken when every one is busy,
/// and then the one started longest ago.
///
/// Everything is prepared on a background thread: the samples rendered and the
/// devices opened. Until that is done, and for good if no device opens, sounds
/// are quietly dropped — a missing sound card must never cost a keystroke.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WaveOutSoundOutput : ISoundOutput
{
    private const int VoiceCount = 6;

    private sealed class Voice
    {
        public IntPtr Device;
        public IntPtr Header;       // a WAVEHDR in unmanaged memory, where waveOut can rely on it
        public bool Queued;
        public long Started;
    }

    private TypewriterBank? _bank;
    private IntPtr[][]? _buffers;   // per sound, per variant: the samples in unmanaged memory
    private Voice[]? _voices;
    private volatile bool _ready;
    private bool _disposed;
    private long _clock;
    private readonly object _lock = new();

    public WaveOutSoundOutput()
    {
        Task.Run(Prepare);
    }

    /// <summary>Whether sounds can be heard yet: samples made and at least one device open.</summary>
    public bool Ready => _ready;

    private void Prepare()
    {
        try
        {
            var bank = new TypewriterBank(Environment.TickCount);
            var sounds = Enum.GetValues<TypewriterSound>();
            var buffers = new IntPtr[sounds.Length][];
            foreach (var sound in sounds)
            {
                var count = TypewriterSynth.Variants(sound);
                buffers[(int)sound] = new IntPtr[count];
                for (var v = 0; v < count; v++)
                {
                    var samples = bank.Variant(sound, v);
                    var memory = Marshal.AllocHGlobal(samples.Length * 2);
                    Marshal.Copy(samples, 0, memory, samples.Length);
                    buffers[(int)sound][v] = memory;
                }
            }

            var format = new WaveFormat
            {
                FormatTag = 1,   // PCM
                Channels = 1,
                SamplesPerSec = TypewriterSynth.SampleRate,
                AvgBytesPerSec = TypewriterSynth.SampleRate * 2,
                BlockAlign = 2,
                BitsPerSample = 16,
            };

            var voices = new System.Collections.Generic.List<Voice>();
            for (var i = 0; i < VoiceCount; i++)
            {
                if (waveOutOpen(out var device, WaveMapper, ref format, IntPtr.Zero, IntPtr.Zero, 0) != 0) break;
                voices.Add(new Voice { Device = device, Header = Marshal.AllocHGlobal(Marshal.SizeOf<WaveHeader>()) });
            }

            lock (_lock)
            {
                _bank = bank;
                _buffers = buffers;
                _voices = voices.ToArray();
                if (_disposed) { Release(); return; }
                _ready = _voices.Length > 0;
            }
        }
        catch
        {
            // No winmm, no device, no memory: no sound. Never an error.
        }
    }

    public void Play(TypewriterSound sound)
    {
        if (!_ready) return;
        lock (_lock)
        {
            if (_disposed || _bank == null || _buffers == null || _voices == null) return;
            try
            {
                var variant = _bank.NextVariant(sound);
                var data = _buffers[(int)sound][variant];
                var bytes = _bank.Variant(sound, variant).Length * 2;

                var voice = Choose(_voices);
                Stop(voice);

                var header = new WaveHeader { Data = data, BufferLength = (uint)bytes };
                Marshal.StructureToPtr(header, voice.Header, false);
                var size = (uint)Marshal.SizeOf<WaveHeader>();
                if (waveOutPrepareHeader(voice.Device, voice.Header, size) != 0) return;
                voice.Queued = true;
                voice.Started = ++_clock;
                waveOutWrite(voice.Device, voice.Header, size);
            }
            catch
            {
                // A sound that fails to play is not worth more than its silence.
            }
        }
    }

    /// <summary>A voice that has finished, or else the one that has been playing longest.</summary>
    private static Voice Choose(Voice[] voices)
    {
        Voice? oldest = null;
        foreach (var voice in voices)
        {
            if (!voice.Queued || Done(voice)) return voice;
            if (oldest == null || voice.Started < oldest.Started) oldest = voice;
        }
        return oldest!;
    }

    private static bool Done(Voice voice) =>
        (Marshal.PtrToStructure<WaveHeader>(voice.Header).Flags & HeaderDone) != 0;

    private static void Stop(Voice voice)
    {
        if (!voice.Queued) return;
        waveOutReset(voice.Device);
        waveOutUnprepareHeader(voice.Device, voice.Header, (uint)Marshal.SizeOf<WaveHeader>());
        voice.Queued = false;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            _ready = false;
            Release();
        }
    }

    private void Release()
    {
        try
        {
            if (_voices != null)
            {
                foreach (var voice in _voices)
                {
                    Stop(voice);
                    waveOutClose(voice.Device);
                    Marshal.FreeHGlobal(voice.Header);
                }
                _voices = null;
            }
            if (_buffers != null)
            {
                foreach (var variants in _buffers)
                    foreach (var memory in variants) Marshal.FreeHGlobal(memory);
                _buffers = null;
            }
        }
        catch
        {
            // Shutting down: nothing to be done about it now.
        }
    }

    // ---- winmm ------------------------------------------------------------

    private const uint WaveMapper = 0xFFFFFFFF;
    private const uint HeaderDone = 0x00000001;

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveFormat
    {
        public ushort FormatTag;
        public ushort Channels;
        public uint SamplesPerSec;
        public uint AvgBytesPerSec;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort Size;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHeader
    {
        public IntPtr Data;
        public uint BufferLength;
        public uint BytesRecorded;
        public IntPtr User;
        public uint Flags;
        public uint Loops;
        public IntPtr Next;
        public IntPtr Reserved;
    }

    [DllImport("winmm.dll")]
    private static extern int waveOutOpen(out IntPtr device, uint deviceId, ref WaveFormat format, IntPtr callback, IntPtr instance, uint flags);

    [DllImport("winmm.dll")]
    private static extern int waveOutPrepareHeader(IntPtr device, IntPtr header, uint size);

    [DllImport("winmm.dll")]
    private static extern int waveOutUnprepareHeader(IntPtr device, IntPtr header, uint size);

    [DllImport("winmm.dll")]
    private static extern int waveOutWrite(IntPtr device, IntPtr header, uint size);

    [DllImport("winmm.dll")]
    private static extern int waveOutReset(IntPtr device);

    [DllImport("winmm.dll")]
    private static extern int waveOutClose(IntPtr device);
}
