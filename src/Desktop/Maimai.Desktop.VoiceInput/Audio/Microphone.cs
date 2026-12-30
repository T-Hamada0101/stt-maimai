using System.Runtime.InteropServices;

namespace Maimai.Desktop.VoiceInput.Audio;

/// <summary>既定の録音デバイスだけを共有モードで使う。COMの取得・解放は専用の同じスレッドで完結する。</summary>
internal static class Microphone
{
    private const uint AutoConvertPcm = 0x80000000, SrcDefaultQuality = 0x08000000, EventCallback = 0x00040000;
    private const uint Silent = 2, Discontinuity = 1;

    internal static void Capture(Action<byte[]> onAudio, CancellationToken token) => Open(onAudio, token);

    /// <summary>デバイス受入用。録音開始・音声取得はせず、希望形式で初期化できることだけ確認する。</summary>
    internal static void VerifyFormat() => Open(null, CancellationToken.None);

    private static void Open(Action<byte[]>? onAudio, CancellationToken token)
    {
        var enumerator = (IDeviceEnumerator)new DeviceEnumerator();
        IDevice? device = null;
        IAudioClient? client = null;
        ICaptureClient? capture = null;
        using var signal = new AutoResetEvent(false);
        try
        {
            token.ThrowIfCancellationRequested();
            enumerator.GetDefaultAudioEndpoint(1, 0, out device); // eCapture / eConsole
            device.Activate(typeof(IAudioClient).GUID, 23, 0, out client);
            // OSの共有ミキサーに変換を任せ、48kHzステレオの長いバッファを保持しない。
            var format = new WaveFormat { Tag = 1, Channels = 1, Samples = 16000, Bytes = 32000, Alignment = 2, Bits = 16 };
            client.Initialize(0, AutoConvertPcm | SrcDefaultQuality | EventCallback, 1_000_000, 0, ref format, 0);
            client.SetEventHandle(signal.SafeWaitHandle.DangerousGetHandle());
            client.GetService(typeof(ICaptureClient).GUID, out capture);
            if (onAudio is null) return;
            WaitHandle[] handles = [token.WaitHandle, signal];
            token.ThrowIfCancellationRequested();
            client.Start();
            try
            {
                bool first = true;
                while (!token.IsCancellationRequested)
                {
                    int signalIndex = WaitHandle.WaitAny(handles, 5000);
                    if (signalIndex == 0) break;
                    if (signalIndex == WaitHandle.WaitTimeout) throw new IOException("音声デバイスの応答がありません。");
                    capture.GetNextPacketSize(out uint size);
                    while (size != 0 && !token.IsCancellationRequested)
                    {
                        capture.GetBuffer(out var data, out var frames, out var flags, 0, 0);
                        if (frames == 0) break;
                        byte[] bytes;
                        try
                        {
                            // 最初のパケットに付くことがある。途中の欠落は誤認識につながるので停止する。
                            if (!first && (flags & Discontinuity) != 0)
                                throw new IOException("マイクの音声が途切れました。");
                            first = false;
                            bytes = new byte[checked(frames * 2)];
                            if ((flags & Silent) == 0) Marshal.Copy(data, bytes, 0, bytes.Length);
                        }
                        finally { capture.ReleaseBuffer(frames); }
                        onAudio(bytes);
                        capture.GetNextPacketSize(out size);
                    }
                }
            }
            finally { client.Stop(); }
        }
        finally
        {
            if (capture != null) Marshal.ReleaseComObject(capture);
            if (client != null) Marshal.ReleaseComObject(client);
            if (device != null) Marshal.ReleaseComObject(device);
            Marshal.ReleaseComObject(enumerator);
        }
    }

    // 未使用メソッドはCOMのスロット順だけを残す。HRESULTの失敗はCLRに例外化させる。
    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormat
    {
        public ushort Tag, Channels;
        public uint Samples, Bytes;
        public ushort Alignment, Bits, Extra;
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class DeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDeviceEnumerator
    {
        void EnumAudioEndpoints();
        void GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevice
    {
        void Activate(in Guid id, uint context, nint parameters, out IAudioClient client);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        void Initialize(int share, uint flags, long duration, long periodicity, ref WaveFormat format, nint session);
        void GetBufferSize();
        void GetStreamLatency();
        void GetCurrentPadding();
        void IsFormatSupported();
        void GetMixFormat();
        void GetDevicePeriod();
        void Start();
        void Stop();
        void Reset();
        void SetEventHandle(nint handle);
        void GetService(in Guid id, out ICaptureClient service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICaptureClient
    {
        void GetBuffer(out nint data, out uint frames, out uint flags, nint position, nint timestamp);
        void ReleaseBuffer(uint frames);
        void GetNextPacketSize(out uint frames);
    }
}
