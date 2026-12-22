using System.Runtime.InteropServices;
using FixErrors.Core;

namespace FixErrorsAI.Native;

/// <summary>
/// The default microphone as 16 kHz 16-bit mono samples, through the classic waveIn API:
/// Windows converts the format itself, it opens in a few tens of milliseconds (so the
/// first word of a recording is not cut) and it hands over raw blocks for the level
/// meter and the pre-roll. Blocks go into an <see cref="AudioFeed"/>; nothing is
/// written to disk.
/// </summary>
internal sealed unsafe class MicCapture : IDisposable
{
    private const int Buffers = 8;
    private const int BufferBytes = AudioFeed.SampleRate * 2 * 40 / 1000; // 40 ms
    private const uint WAVE_MAPPER = 0xFFFFFFFF, CALLBACK_EVENT = 0x50000, WHDR_DONE = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct WAVEFORMATEX
    {
        public ushort wFormatTag, nChannels;
        public uint nSamplesPerSec, nAvgBytesPerSec;
        public ushort nBlockAlign, wBitsPerSample, cbSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WAVEHDR
    {
        public IntPtr lpData;
        public uint dwBufferLength, dwBytesRecorded;
        public IntPtr dwUser;
        public uint dwFlags, dwLoops;
        public IntPtr lpNext, reserved;
    }

    [DllImport("winmm.dll")] private static extern uint waveInGetNumDevs();
    [DllImport("winmm.dll")] private static extern uint waveInOpen(out IntPtr handle, uint device, ref WAVEFORMATEX format, IntPtr callback, IntPtr instance, uint flags);
    [DllImport("winmm.dll")] private static extern uint waveInPrepareHeader(IntPtr handle, WAVEHDR* header, uint size);
    [DllImport("winmm.dll")] private static extern uint waveInUnprepareHeader(IntPtr handle, WAVEHDR* header, uint size);
    [DllImport("winmm.dll")] private static extern uint waveInAddBuffer(IntPtr handle, WAVEHDR* header, uint size);
    [DllImport("winmm.dll")] private static extern uint waveInStart(IntPtr handle);
    [DllImport("winmm.dll")] private static extern uint waveInReset(IntPtr handle);
    [DllImport("winmm.dll")] private static extern uint waveInClose(IntPtr handle);

    private readonly AudioFeed _feed;
    private readonly AutoResetEvent _signal = new(false);
    private IntPtr _handle;
    private WAVEHDR* _headers;
    private IntPtr _memory;
    private Thread? _thread;
    private volatile bool _stopping;

    public MicCapture(AudioFeed feed) => _feed = feed;

    public bool IsOpen => _handle != IntPtr.Zero;

    /// <summary>Opens the microphone. Throws with a message for the user when it cannot be used.</summary>
    public void Open()
    {
        if (IsOpen) return;
        if (waveInGetNumDevs() == 0)
            throw new InvalidOperationException("No microphone was found. Connect one, or turn it on in Windows Settings → System → Sound.");
        var format = new WAVEFORMATEX
        {
            wFormatTag = 1, nChannels = 1, nSamplesPerSec = AudioFeed.SampleRate, wBitsPerSample = 16,
            nBlockAlign = 2, nAvgBytesPerSec = AudioFeed.SampleRate * 2
        };
        var result = waveInOpen(out var handle, WAVE_MAPPER, ref format, _signal.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, CALLBACK_EVENT);
        if (result != 0)
            throw new InvalidOperationException(result == 4
                ? "Another app is using the microphone. Close it and try again."
                : $"Could not open the microphone (error {result}). Check that one is connected, and that Windows Settings → Privacy & security → Microphone lets desktop apps use it.");

        _handle = handle;
        _feed.Clear();
        var headerSize = (uint)sizeof(WAVEHDR);
        // Unmanaged, so the driver's pointers stay valid while it fills the buffers.
        _memory = Marshal.AllocHGlobal(Buffers * ((int)headerSize + BufferBytes));
        _headers = (WAVEHDR*)_memory;
        var data = (byte*)_memory + Buffers * headerSize;
        for (var i = 0; i < Buffers; i++)
        {
            _headers[i] = new WAVEHDR { lpData = (IntPtr)(data + i * BufferBytes), dwBufferLength = BufferBytes };
            waveInPrepareHeader(_handle, &_headers[i], headerSize);
            waveInAddBuffer(_handle, &_headers[i], headerSize);
        }
        _stopping = false;
        _thread = new Thread(Pump) { IsBackground = true, Name = "Microphone" };
        _thread.Start();
        if (waveInStart(_handle) != 0)
        {
            Close();
            throw new InvalidOperationException("The microphone did not start. Check Windows Settings → Privacy & security → Microphone.");
        }
    }

    // Every waveIn call after opening happens on this thread, so a buffer is never handed
    // back to the driver while it is being reset.
    private void Pump()
    {
        var headerSize = (uint)sizeof(WAVEHDR);
        var next = 0;
        while (true)
        {
            _signal.WaitOne(100);
            var stopping = _stopping;
            // waveInReset hands back every buffer, the partly filled one with what it holds.
            if (stopping) waveInReset(_handle);
            while ((_headers[next].dwFlags & WHDR_DONE) != 0)
            {
                var header = &_headers[next];
                if (header->dwBytesRecorded > 0)
                    _feed.Write(new ReadOnlySpan<byte>((void*)header->lpData, (int)header->dwBytesRecorded));
                header->dwFlags &= ~WHDR_DONE;
                header->dwBytesRecorded = 0;
                if (!stopping) waveInAddBuffer(_handle, header, headerSize);
                next = (next + 1) % Buffers;
            }
            if (stopping) break;
        }
        for (var i = 0; i < Buffers; i++) waveInUnprepareHeader(_handle, &_headers[i], headerSize);
        waveInClose(_handle);
    }

    /// <summary>Closes the microphone. What it recorded until now is in the feed when this returns.</summary>
    public void Close()
    {
        if (!IsOpen) return;
        _stopping = true;
        _signal.Set();
        _thread?.Join(2000);
        _thread = null;
        _handle = IntPtr.Zero;
        Marshal.FreeHGlobal(_memory);
        _memory = IntPtr.Zero;
        _headers = null;
        _feed.Clear();
    }

    public void Dispose()
    {
        Close();
        _signal.Dispose();
    }
}
