using System.Diagnostics;
using System.Runtime.InteropServices;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

internal sealed unsafe class AudioInputCapture : IAsyncDisposable
{
    internal sealed record Device(uint Id, string Name, ushort Manufacturer, ushort Product)
    {
        public override string ToString() => $"{Id+1} · {Name}";
    }
    internal sealed record Sample(AudioBands Levels, long Timestamp);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _worker;
    private Sample? _sample;
    private string? _error;
    private const uint CallbackEvent = 0x50000, BufferDone = 1, StillPlaying = 33;
    // Keep driver-owned memory and its event alive if a driver refuses to return a buffer.
    private static volatile AutoResetEvent? _driverEvent;
    internal Sample? Latest => Volatile.Read(ref _sample);
    internal string? Error => Volatile.Read(ref _error);

    internal AudioInputCapture(Device device) =>
        _worker = Task.Factory.StartNew(() => Run(device), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    internal static Device[] EnumerateDevices()
    {
        if (!OperatingSystem.IsWindows()) return [];
        var devices = new List<Device>();
        var count = Math.Min(64u, waveInGetNumDevs());
        for (uint id = 0; id < count; id++)
            if (waveInGetDevCapsW(id, out var caps, (uint)Marshal.SizeOf<DeviceCaps>()) == 0)
                devices.Add(new(id, caps.Name, caps.Manufacturer, caps.Product));
        return devices.ToArray();
    }

    private void Run(Device device)
    {
        var signal = new AutoResetEvent(false);
        var headers = new nint[3];
        nint handle = 0;
        try
        {
            if (_driverEvent is not null) throw new IOException("An audio driver is still holding buffers. Restart Fluxelier to reopen audio input.");
            if (!EnumerateDevices().Contains(device)) throw new IOException("Audio input list changed. Refresh and choose the device again.");
            _stop.Token.ThrowIfCancellationRequested();
            uint result = 0;
            var sampleRate = 48000;
            foreach (var rate in new[] { 48000, 44100 })
            {
                sampleRate = rate;
                var format = new WaveFormat { Format = 1, Channels = 1, Samples = (uint)rate, Bytes = (uint)rate*2, Align = 2, Bits = 16 };
                result = waveInOpen(out handle, device.Id, ref format, signal.SafeWaitHandle.DangerousGetHandle(), 0, CallbackEvent);
                if (result == 0) break;
                handle = 0;
            }
            Check(result, "Open");
            for (var index = 0; index < headers.Length; index++)
            {
                var header = (WaveHeader*)NativeMemory.AllocZeroed((nuint)sizeof(WaveHeader));
                headers[index] = (nint)header;
                header->Length = InputSpectrum.WindowSize*2;
                header->Data = (nint)NativeMemory.Alloc(header->Length);
                Check(waveInPrepareHeader(handle,header,(uint)sizeof(WaveHeader)), "Prepare");
                Check(waveInAddBuffer(handle,header,(uint)sizeof(WaveHeader)), "Queue");
            }
            Check(waveInStart(handle), "Start");
            var spectrum = new InputSpectrum();
            while (!_stop.IsCancellationRequested)
            {
                signal.WaitOne(50);
                if (_stop.IsCancellationRequested) break;
                foreach (var address in headers)
                {
                    var header = (WaveHeader*)address;
                    if ((Volatile.Read(ref header->Flags)&BufferDone) == 0) continue;
                    if (header->Recorded == header->Length)
                    {
                        var bands = spectrum.Measure(new ReadOnlySpan<short>((void*)header->Data,InputSpectrum.WindowSize),sampleRate);
                        Volatile.Write(ref _sample,new(bands,Stopwatch.GetTimestamp()));
                    }
                    Check(waveInAddBuffer(handle,header,(uint)sizeof(WaveHeader)),"Queue");
                }
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (Exception error) { Volatile.Write(ref _error,error.Message); }
        finally
        {
            if (handle != 0) waveInReset(handle);
            foreach (var address in headers)
            {
                if (address == 0) continue;
                var header = (WaveHeader*)address;
                var released = waveInUnprepareHeader(handle,header,(uint)sizeof(WaveHeader));
                for (var attempt = 0; released == StillPlaying && attempt < 5; attempt++)
                {
                    signal.WaitOne(10);
                    released = waveInUnprepareHeader(handle,header,(uint)sizeof(WaveHeader));
                }
                if (released == StillPlaying) continue;
                NativeMemory.Free((void*)header->Data);
                NativeMemory.Free(header);
            }
            if (handle != 0 && waveInClose(handle) == StillPlaying)
            {
                _driverEvent = signal;
                Volatile.Write(ref _error,"The audio driver did not release its buffers. Restart Fluxelier before reopening input.");
            }
            else signal.Dispose();
        }
    }

    private static void Check(uint result, string operation)
    {
        if (result != 0) throw new IOException($"{operation} audio input failed (Windows code {result}).");
    }

    public ValueTask DisposeAsync()
    {
        _stop.Cancel();
        return new(_worker.ContinueWith(_ => _stop.Dispose(),TaskScheduler.Default));
    }

    [StructLayout(LayoutKind.Sequential, Pack=2)]
    private struct WaveFormat { public ushort Format, Channels; public uint Samples, Bytes; public ushort Align, Bits, Extra; }
    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHeader { public nint Data; public uint Length, Recorded; public nuint User; public uint Flags, Loops; public nint Next; public nuint Reserved; }
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    private struct DeviceCaps
    {
        public ushort Manufacturer, Product; public uint Driver;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string Name;
        public uint Formats; public ushort Channels, Reserved;
    }

    [DllImport("winmm.dll")] private static extern uint waveInGetNumDevs();
    [DllImport("winmm.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] private static extern uint waveInGetDevCapsW(nuint device,out DeviceCaps capabilities,uint size);
    [DllImport("winmm.dll")] private static extern uint waveInOpen(out nint handle,uint device,ref WaveFormat format,nint callback,nint instance,uint flags);
    [DllImport("winmm.dll")] private static extern uint waveInPrepareHeader(nint handle,WaveHeader* header,uint size);
    [DllImport("winmm.dll")] private static extern uint waveInUnprepareHeader(nint handle,WaveHeader* header,uint size);
    [DllImport("winmm.dll")] private static extern uint waveInAddBuffer(nint handle,WaveHeader* header,uint size);
    [DllImport("winmm.dll")] private static extern uint waveInStart(nint handle);
    [DllImport("winmm.dll")] private static extern uint waveInReset(nint handle);
    [DllImport("winmm.dll")] private static extern uint waveInClose(nint handle);
}
