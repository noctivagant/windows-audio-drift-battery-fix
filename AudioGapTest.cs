using System.Diagnostics;
using System.Runtime.InteropServices;

namespace HpDriverTest;

// Average gap over one sample interval.
record GapSample(TimeSpan Elapsed, double GapMs);

// Plays silence on the default playback device and measures the gap between
// the sound the audio system has taken from this app and the sound it reports
// as played. Players use the reported position to line up the picture, so a
// gap that grows over time means the sound runs ahead of the picture.
static class AudioGapTest
{
    const int SharedMode = 0;
    const int NoPersistFlag = 0x00080000;   // AUDCLNT_STREAMFLAGS_NOPERSIST
    const int SilentFlag = 2;               // AUDCLNT_BUFFERFLAGS_SILENT
    const long BufferDuration = 2_000_000;  // 200 ms, in 100 ns units

    public static void Run(TimeSpan duration, TimeSpan sampleInterval, Action<GapSample> onSample, CancellationToken cancel)
    {
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        Check(enumerator.GetDefaultAudioEndpoint(0, 1, out IMMDevice device));

        Guid clientId = typeof(IAudioClient).GUID;
        Check(device.Activate(ref clientId, 23, IntPtr.Zero, out object clientObject));
        var client = (IAudioClient)clientObject;

        Check(client.GetMixFormat(out IntPtr format));
        int sampleRate = Marshal.ReadInt32(format, 4);   // WAVEFORMATEX.nSamplesPerSec
        Check(client.Initialize(SharedMode, NoPersistFlag, BufferDuration, 0, format, IntPtr.Zero));
        Marshal.FreeCoTaskMem(format);
        Check(client.GetBufferSize(out uint bufferFrames));

        Guid renderId = typeof(IAudioRenderClient).GUID;
        Check(client.GetService(ref renderId, out object renderObject));
        var render = (IAudioRenderClient)renderObject;

        Guid clockId = typeof(IAudioClock).GUID;
        Check(client.GetService(ref clockId, out object clockObject));
        var clock = (IAudioClock)clockObject;
        Check(clock.GetFrequency(out ulong frequency));

        long writtenFrames = 0;
        double gapSum = 0;
        int gapCount = 0;
        TimeSpan nextSample = sampleInterval;

        Check(client.Start());
        var watch = Stopwatch.StartNew();
        try
        {
            while (watch.Elapsed < duration && !cancel.IsCancellationRequested)
            {
                Check(client.GetCurrentPadding(out uint paddingFrames));
                Check(clock.GetPosition(out ulong position, out _));

                double takenSec = (double)(writtenFrames - paddingFrames) / sampleRate;
                double reportedSec = (double)position / frequency;
                gapSum += (takenSec - reportedSec) * 1000;
                gapCount++;

                // Keep the buffer full of silence.
                uint freeFrames = bufferFrames - paddingFrames;
                if (freeFrames > 0)
                {
                    Check(render.GetBuffer(freeFrames, out _));
                    Check(render.ReleaseBuffer(freeFrames, SilentFlag));
                    writtenFrames += freeFrames;
                }

                if (watch.Elapsed >= nextSample)
                {
                    onSample(new GapSample(watch.Elapsed, gapSum / gapCount));
                    gapSum = 0;
                    gapCount = 0;
                    nextSample += sampleInterval;
                }

                Thread.Sleep(20);
            }
        }
        finally
        {
            client.Stop();
        }
    }

    static void Check(int hresult) => Marshal.ThrowExceptionForHR(hresult);

    // Windows audio (WASAPI) COM interfaces. Only the methods up to the last
    // one used are declared, in the order Windows defines them.

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumerator;

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid interfaceId, int classContext, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2")]
    interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, int streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionId);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint frames);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closestMatch);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid interfaceId, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2")]
    interface IAudioRenderClient
    {
        [PreserveSig] int GetBuffer(uint frames, out IntPtr data);
        [PreserveSig] int ReleaseBuffer(uint frames, int flags);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("CD63314F-3FBA-4a1b-812C-EF96358728E7")]
    interface IAudioClock
    {
        [PreserveSig] int GetFrequency(out ulong frequency);
        [PreserveSig] int GetPosition(out ulong position, out ulong qpcPosition);
    }
}
