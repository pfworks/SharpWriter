using System.Runtime.InteropServices;

namespace video;

/// <summary>
/// An MP4 written with Windows' own Media Foundation encoders: H.264 video from
/// top-down BGRA frames, and AAC audio from 16-bit mono PCM. Nothing is
/// downloaded; the encoders ship with Windows. Times are in 100 ns units.
/// </summary>
sealed class Mp4Writer : IDisposable
{
    public int Width { get; }
    public int Height { get; }
    public int Fps { get; }
    public int SampleRate { get; }

    readonly IMFSinkWriter _writer;
    readonly int _video;
    readonly int _audio;
    long _frames;
    long _audioSamples;
    bool _finished;

    public Mp4Writer(string path, int width, int height, int fps, int sampleRate, int videoBitrate = 8_000_000)
    {
        Width = width; Height = height; Fps = fps; SampleRate = sampleRate;
        Check(MF.MFStartup(0x20070, 0));
        if (File.Exists(path)) File.Delete(path);

        Check(MF.MFCreateAttributes(out var attributes, 2));
        Check(attributes.SetUINT32(G.MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS,
            Environment.GetEnvironmentVariable("SHARPWRITER_VIDEO_HARDWARE") == "1" ? 1 : 0));
        Check(attributes.SetUINT32(G.MF_SINK_WRITER_DISABLE_THROTTLING, 1));
        Check(MF.MFCreateSinkWriterFromURL(path, IntPtr.Zero, attributes, out _writer));

        // Video: H.264 out, RGB32 (top-down: a positive stride) in.
        Check(MF.MFCreateMediaType(out var videoOut));
        Check(videoOut.SetGUID(G.MF_MT_MAJOR_TYPE, G.MFMediaType_Video));
        Check(videoOut.SetGUID(G.MF_MT_SUBTYPE, G.MFVideoFormat_H264));
        Check(videoOut.SetUINT32(G.MF_MT_AVG_BITRATE, videoBitrate));
        Check(videoOut.SetUINT32(G.MF_MT_INTERLACE_MODE, 2));
        Check(videoOut.SetUINT64(G.MF_MT_FRAME_SIZE, Pack(width, height)));
        Check(videoOut.SetUINT64(G.MF_MT_FRAME_RATE, Pack(fps, 1)));
        Check(videoOut.SetUINT64(G.MF_MT_PIXEL_ASPECT_RATIO, Pack(1, 1)));
        Check(_writer.AddStream(videoOut, out _video));

        Check(MF.MFCreateMediaType(out var videoIn));
        Check(videoIn.SetGUID(G.MF_MT_MAJOR_TYPE, G.MFMediaType_Video));
        Check(videoIn.SetGUID(G.MF_MT_SUBTYPE, G.MFVideoFormat_RGB32));
        Check(videoIn.SetUINT32(G.MF_MT_INTERLACE_MODE, 2));
        Check(videoIn.SetUINT64(G.MF_MT_FRAME_SIZE, Pack(width, height)));
        Check(videoIn.SetUINT64(G.MF_MT_FRAME_RATE, Pack(fps, 1)));
        Check(videoIn.SetUINT64(G.MF_MT_PIXEL_ASPECT_RATIO, Pack(1, 1)));
        Check(videoIn.SetUINT32(G.MF_MT_DEFAULT_STRIDE, width * 4));
        Check(_writer.SetInputMediaType(_video, videoIn, null));

        // Audio: AAC out at 128 kbit/s, 16-bit mono PCM in.
        Check(MF.MFCreateMediaType(out var audioOut));
        Check(audioOut.SetGUID(G.MF_MT_MAJOR_TYPE, G.MFMediaType_Audio));
        Check(audioOut.SetGUID(G.MF_MT_SUBTYPE, G.MFAudioFormat_AAC));
        Check(audioOut.SetUINT32(G.MF_MT_AUDIO_BITS_PER_SAMPLE, 16));
        Check(audioOut.SetUINT32(G.MF_MT_AUDIO_SAMPLES_PER_SECOND, sampleRate));
        Check(audioOut.SetUINT32(G.MF_MT_AUDIO_NUM_CHANNELS, 1));
        Check(audioOut.SetUINT32(G.MF_MT_AUDIO_AVG_BYTES_PER_SECOND, 16000));
        Check(_writer.AddStream(audioOut, out _audio));

        Check(MF.MFCreateMediaType(out var audioIn));
        Check(audioIn.SetGUID(G.MF_MT_MAJOR_TYPE, G.MFMediaType_Audio));
        Check(audioIn.SetGUID(G.MF_MT_SUBTYPE, G.MFAudioFormat_PCM));
        Check(audioIn.SetUINT32(G.MF_MT_AUDIO_BITS_PER_SAMPLE, 16));
        Check(audioIn.SetUINT32(G.MF_MT_AUDIO_SAMPLES_PER_SECOND, sampleRate));
        Check(audioIn.SetUINT32(G.MF_MT_AUDIO_NUM_CHANNELS, 1));
        Check(audioIn.SetUINT32(G.MF_MT_AUDIO_BLOCK_ALIGNMENT, 2));
        Check(audioIn.SetUINT32(G.MF_MT_AUDIO_AVG_BYTES_PER_SECOND, sampleRate * 2));
        Check(_writer.SetInputMediaType(_audio, audioIn, null));

        Check(_writer.BeginWriting());
    }

    public TimeSpan Elapsed => TimeSpan.FromTicks(_frames * 10_000_000 / Fps);

    /// <summary>One frame, BGRA, top-down, Width × Height × 4 bytes.</summary>
    public void WriteFrame(ReadOnlySpan<byte> bgra)
    {
        var length = Width * Height * 4;
        if (bgra.Length < length) throw new ArgumentException("frame too small");
        var time = _frames * 10_000_000 / Fps;
        var next = (_frames + 1) * 10_000_000 / Fps;
        Write(_video, bgra[..length], time, next - time);
        _frames++;
    }

    /// <summary>16-bit mono samples, written straight after the last.</summary>
    public void WriteAudio(ReadOnlySpan<short> samples)
    {
        if (samples.Length == 0) return;
        var time = _audioSamples * 10_000_000 / SampleRate;
        var duration = samples.Length * 10_000_000L / SampleRate;
        Write(_audio, MemoryMarshal.AsBytes(samples), time, duration);
        _audioSamples += samples.Length;
    }

    void Write(int stream, ReadOnlySpan<byte> data, long time, long duration)
    {
        Check(MF.MFCreateMemoryBuffer(data.Length, out var buffer));
        Check(buffer.Lock(out var pointer, out _, out _));
        unsafe { data.CopyTo(new Span<byte>((void*)pointer, data.Length)); }
        Check(buffer.Unlock());
        Check(buffer.SetCurrentLength(data.Length));

        Check(MF.MFCreateSample(out var sample));
        Check(sample.AddBuffer(buffer));
        Check(sample.SetSampleTime(time));
        Check(sample.SetSampleDuration(duration));
        Check(_writer.WriteSample(stream, sample));
        Marshal.ReleaseComObject(sample);
        Marshal.ReleaseComObject(buffer);
    }

    public void Finish()
    {
        if (_finished) return;
        _finished = true;
        Check(_writer.Finalize_());
        Marshal.ReleaseComObject(_writer);
        MF.MFShutdown();
    }

    public void Dispose() => Finish();

    static long Pack(int high, int low) => ((long)high << 32) | (uint)low;

    static void Check(int hr)
    {
        if (hr < 0) Marshal.ThrowExceptionForHR(hr);
    }

    // ========================================
    // MEDIA FOUNDATION, AS MUCH AS IS USED
    // ========================================

    static class G
    {
        public static readonly Guid MF_MT_MAJOR_TYPE = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
        public static readonly Guid MF_MT_SUBTYPE = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
        public static readonly Guid MF_MT_AVG_BITRATE = new("20332624-fb0d-4d9e-bd0d-cbf6786c102e");
        public static readonly Guid MF_MT_INTERLACE_MODE = new("e2724bb8-e676-4806-b4b2-a8d6efb44ccd");
        public static readonly Guid MF_MT_FRAME_SIZE = new("1652c33d-d6b2-4012-b834-72030849a37d");
        public static readonly Guid MF_MT_FRAME_RATE = new("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
        public static readonly Guid MF_MT_PIXEL_ASPECT_RATIO = new("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6");
        public static readonly Guid MF_MT_DEFAULT_STRIDE = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
        public static readonly Guid MF_MT_AUDIO_BITS_PER_SAMPLE = new("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
        public static readonly Guid MF_MT_AUDIO_SAMPLES_PER_SECOND = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
        public static readonly Guid MF_MT_AUDIO_NUM_CHANNELS = new("37e48bf5-645e-4c5b-89de-ada9e29b696a");
        public static readonly Guid MF_MT_AUDIO_AVG_BYTES_PER_SECOND = new("1aab75c8-cfef-451c-ab95-ac034b8e1731");
        public static readonly Guid MF_MT_AUDIO_BLOCK_ALIGNMENT = new("322de230-9eeb-43bd-ab7a-ff412251541d");
        public static readonly Guid MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS = new("a634a91c-822b-41b9-a494-4de4643612b0");
        public static readonly Guid MF_SINK_WRITER_DISABLE_THROTTLING = new("08b845d8-2b74-4afe-9d53-be16d2d5ae4f");
        public static readonly Guid MFMediaType_Video = new("73646976-0000-0010-8000-00aa00389b71");
        public static readonly Guid MFMediaType_Audio = new("73647561-0000-0010-8000-00aa00389b71");
        public static readonly Guid MFVideoFormat_H264 = new("34363248-0000-0010-8000-00aa00389b71");
        public static readonly Guid MFVideoFormat_RGB32 = new("00000016-0000-0010-8000-00aa00389b71");
        public static readonly Guid MFAudioFormat_AAC = new("00001610-0000-0010-8000-00aa00389b71");
        public static readonly Guid MFAudioFormat_PCM = new("00000001-0000-0010-8000-00aa00389b71");
    }

    static class MF
    {
        [DllImport("mfplat.dll")] public static extern int MFStartup(int version, int flags);
        [DllImport("mfplat.dll")] public static extern int MFShutdown();
        [DllImport("mfplat.dll")] public static extern int MFCreateAttributes(out IMFAttributes attributes, int size);
        [DllImport("mfplat.dll")] public static extern int MFCreateMediaType(out IMFMediaType type);
        [DllImport("mfplat.dll")] public static extern int MFCreateSample(out IMFSample sample);
        [DllImport("mfplat.dll")] public static extern int MFCreateMemoryBuffer(int length, out IMFMediaBuffer buffer);
        [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)]
        public static extern int MFCreateSinkWriterFromURL(string url, IntPtr byteStream, IMFAttributes attributes, out IMFSinkWriter writer);
    }

    // Each interface lists every method in vtable order; only the ones called
    // have real signatures, the rest hold their slot.
    [ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFAttributes
    {
        [PreserveSig] int GetItem(); [PreserveSig] int GetItemType(); [PreserveSig] int CompareItem(); [PreserveSig] int Compare();
        [PreserveSig] int GetUINT32(); [PreserveSig] int GetUINT64(); [PreserveSig] int GetDouble(); [PreserveSig] int GetGUID();
        [PreserveSig] int GetStringLength(); [PreserveSig] int GetString(); [PreserveSig] int GetAllocatedString(); [PreserveSig] int GetBlobSize();
        [PreserveSig] int GetBlob(); [PreserveSig] int GetAllocatedBlob(); [PreserveSig] int GetUnknown(); [PreserveSig] int SetItem();
        [PreserveSig] int DeleteItem(); [PreserveSig] int DeleteAllItems();
        [PreserveSig] int SetUINT32([In] in Guid key, int value);
        [PreserveSig] int SetUINT64([In] in Guid key, long value);
        [PreserveSig] int SetDouble();
        [PreserveSig] int SetGUID([In] in Guid key, [In] in Guid value);
        [PreserveSig] int SetString(); [PreserveSig] int SetBlob(); [PreserveSig] int SetUnknown(); [PreserveSig] int LockStore();
        [PreserveSig] int UnlockStore(); [PreserveSig] int GetCount(); [PreserveSig] int GetItemByIndex(); [PreserveSig] int CopyAllItems();
    }

    [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFMediaType
    {
        [PreserveSig] int GetItem(); [PreserveSig] int GetItemType(); [PreserveSig] int CompareItem(); [PreserveSig] int Compare();
        [PreserveSig] int GetUINT32(); [PreserveSig] int GetUINT64(); [PreserveSig] int GetDouble(); [PreserveSig] int GetGUID();
        [PreserveSig] int GetStringLength(); [PreserveSig] int GetString(); [PreserveSig] int GetAllocatedString(); [PreserveSig] int GetBlobSize();
        [PreserveSig] int GetBlob(); [PreserveSig] int GetAllocatedBlob(); [PreserveSig] int GetUnknown(); [PreserveSig] int SetItem();
        [PreserveSig] int DeleteItem(); [PreserveSig] int DeleteAllItems();
        [PreserveSig] int SetUINT32([In] in Guid key, int value);
        [PreserveSig] int SetUINT64([In] in Guid key, long value);
        [PreserveSig] int SetDouble();
        [PreserveSig] int SetGUID([In] in Guid key, [In] in Guid value);
        [PreserveSig] int SetString(); [PreserveSig] int SetBlob(); [PreserveSig] int SetUnknown(); [PreserveSig] int LockStore();
        [PreserveSig] int UnlockStore(); [PreserveSig] int GetCount(); [PreserveSig] int GetItemByIndex(); [PreserveSig] int CopyAllItems();
        [PreserveSig] int GetMajorType(); [PreserveSig] int IsCompressedFormat(); [PreserveSig] int IsEqual();
        [PreserveSig] int GetRepresentation(); [PreserveSig] int FreeRepresentation();
    }

    [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFSample
    {
        [PreserveSig] int GetItem(); [PreserveSig] int GetItemType(); [PreserveSig] int CompareItem(); [PreserveSig] int Compare();
        [PreserveSig] int GetUINT32(); [PreserveSig] int GetUINT64(); [PreserveSig] int GetDouble(); [PreserveSig] int GetGUID();
        [PreserveSig] int GetStringLength(); [PreserveSig] int GetString(); [PreserveSig] int GetAllocatedString(); [PreserveSig] int GetBlobSize();
        [PreserveSig] int GetBlob(); [PreserveSig] int GetAllocatedBlob(); [PreserveSig] int GetUnknown(); [PreserveSig] int SetItem();
        [PreserveSig] int DeleteItem(); [PreserveSig] int DeleteAllItems(); [PreserveSig] int SetUINT32(); [PreserveSig] int SetUINT64();
        [PreserveSig] int SetDouble(); [PreserveSig] int SetGUID(); [PreserveSig] int SetString(); [PreserveSig] int SetBlob();
        [PreserveSig] int SetUnknown(); [PreserveSig] int LockStore(); [PreserveSig] int UnlockStore(); [PreserveSig] int GetCount();
        [PreserveSig] int GetItemByIndex(); [PreserveSig] int CopyAllItems();
        [PreserveSig] int GetSampleFlags(); [PreserveSig] int SetSampleFlags(); [PreserveSig] int GetSampleTime();
        [PreserveSig] int SetSampleTime(long time);
        [PreserveSig] int GetSampleDuration();
        [PreserveSig] int SetSampleDuration(long duration);
        [PreserveSig] int GetBufferCount(); [PreserveSig] int GetBufferByIndex(); [PreserveSig] int ConvertToContiguousBuffer();
        [PreserveSig] int AddBuffer(IMFMediaBuffer buffer);
        [PreserveSig] int RemoveBufferByIndex(); [PreserveSig] int RemoveAllBuffers(); [PreserveSig] int GetTotalLength(); [PreserveSig] int CopyToBuffer();
    }

    [ComImport, Guid("045fa593-8799-42b8-bc8d-8968c6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFMediaBuffer
    {
        [PreserveSig] int Lock(out IntPtr buffer, out int maxLength, out int currentLength);
        [PreserveSig] int Unlock();
        [PreserveSig] int GetCurrentLength();
        [PreserveSig] int SetCurrentLength(int length);
        [PreserveSig] int GetMaxLength();
    }

    [ComImport, Guid("3137f1cd-fe5e-4805-a5d8-fb477448cb3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFSinkWriter
    {
        [PreserveSig] int AddStream(IMFMediaType targetType, out int streamIndex);
        [PreserveSig] int SetInputMediaType(int streamIndex, IMFMediaType inputType, IMFAttributes? encodingParameters);
        [PreserveSig] int BeginWriting();
        [PreserveSig] int WriteSample(int streamIndex, IMFSample sample);
        [PreserveSig] int SendStreamTick(); [PreserveSig] int PlaceMarker(); [PreserveSig] int NotifyEndOfSegment(); [PreserveSig] int Flush();
        [PreserveSig] int Finalize_();
        [PreserveSig] int GetServiceForStream(); [PreserveSig] int GetStatistics();
    }
}
