using System.Diagnostics;
using System.Runtime.InteropServices;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

/// <summary>A sound input, or an output whose sound can be recorded. Without an ID it is the current default output.</summary>
internal sealed record AudioSource(string? Id, string Name, bool Output)
{
    internal static readonly AudioSource SystemSound = new(null, "System sound", true);
    public override string ToString() => Id is null || !Output ? Name : "Output · " + Name;
}

/// <summary>
/// Reads one Windows sound endpoint in shared mode as 48 kHz stereo. Its thread only hands blocks to the receiver.
/// A device that disappears is opened again as soon as it is back.
/// </summary>
internal sealed class AudioInputCapture : IAsyncDisposable
{
    internal delegate void Receiver(ReadOnlySpan<float> stereo, long timestamp);
    private const int Rate = AudioAnalysis.SampleRate, AccessDenied = unchecked((int)0x80070005);
    private const uint Loopback = 0x20000, Convert = 0x80000000, ConvertQuality = 0x8000000;
    private const uint Silent = 2, BadTimestamp = 4;
    private readonly AudioSource _source;
    private readonly Receiver _receive;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _worker;
    private string? _problem;
    private volatile bool _open;

    internal AudioInputCapture(AudioSource source, Receiver receive)
    {
        (_source, _receive) = (source, receive);
        _worker = Task.Factory.StartNew(Run, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    internal bool IsOpen => _open;
    /// <summary>Why the device cannot be read at the moment. The capture keeps trying.</summary>
    internal string? Problem => Volatile.Read(ref _problem);

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        await _worker.ConfigureAwait(false);
        _stop.Dispose();
    }

    internal static AudioSource[] EnumerateSources()
    {
        if (!OperatingSystem.IsWindows()) return [];
        var sources = new List<AudioSource>();
        IMMDeviceEnumerator? devices = null;
        try
        {
            devices = CreateEnumerator();
            foreach (var output in new[] { false, true })
            {
                Check(devices.EnumAudioEndpoints(output ? 0 : 1, 1, out var collection));
                Check(collection.GetCount(out var count));
                for (uint index = 0; index < Math.Min(64, count); index++)
                {
                    Check(collection.Item(index, out var device));
                    Check(device.GetId(out var id));
                    sources.Add(new(id, FriendlyName(device) ?? (output ? "Output" : "Input") + $" {index + 1}", output));
                    Release(device);
                }
                Release(collection);
            }
            if (sources.Any(source => source.Output)) sources.Insert(0, AudioSource.SystemSound);
        }
        // Windows without the audio service has no devices to offer.
        catch (Exception error) when (error is COMException or InvalidCastException or UnauthorizedAccessException) { }
        finally { Release(devices); }
        return [.. sources];
    }

    private void Run()
    {
        while (!_stop.IsCancellationRequested)
        {
            try { Capture(); }
            catch (COMException error) { Volatile.Write(ref _problem, Describe(error.HResult)); }
            catch (UnauthorizedAccessException) { Volatile.Write(ref _problem, Describe(AccessDenied)); }
            catch (InvalidCastException error) { Volatile.Write(ref _problem, error.Message); }
            finally { _open = false; }
            _stop.Token.WaitHandle.WaitOne(500);
        }
    }

    private string Describe(int code) => unchecked((uint)code) switch
    {
        0x80070005 => "Windows blocks the microphone · allow desktop apps under Settings → Privacy → Microphone",
        0x88890004 or 0x80070490 => $"Waiting for {_source.Name}",
        0x8889000A => $"{_source.Name} is used exclusively by another program",
        0x88890010 => "The Windows audio service is not running",
        var other => $"{_source.Name} cannot be opened (Windows code 0x{other:X8})"
    };

    private unsafe void Capture()
    {
        IMMDeviceEnumerator? devices = null;
        IMMDevice? device = null;
        IAudioClient? client = null;
        IAudioCaptureClient? capture = null;
        try
        {
            devices = CreateEnumerator();
            Check(_source.Id is { } id ? devices.GetDevice(id, out device) : devices.GetDefaultAudioEndpoint(0, 1, out device));
            Check(device.GetId(out var opened));
            var clientId = typeof(IAudioClient).GUID;
            Check(device.Activate(ref clientId, 23, 0, out var activated));
            client = (IAudioClient)activated;
            var format = new WaveFormat { Tag = 3, Channels = 2, Rate = Rate, BytesPerSecond = Rate * 8, BlockAlign = 8, Bits = 32 };
            // Windows converts the format of the device. 200 ms bridge a short delay of this thread.
            Check(client.Initialize(0, Convert | ConvertQuality | (_source.Output ? Loopback : 0), 2_000_000, 0, &format, null));
            var captureId = typeof(IAudioCaptureClient).GUID;
            Check(client.GetService(ref captureId, out var service));
            capture = (IAudioCaptureClient)service;
            Check(client.Start());
            Volatile.Write(ref _problem, null);
            _open = true;
            var silence = new float[Rate / 10 * 2];
            var nextDefaultCheck = Stopwatch.GetTimestamp() + Stopwatch.Frequency;
            while (!_stop.Token.WaitHandle.WaitOne(8))
            {
                while (true)
                {
                    Check(capture.GetNextPacketSize(out var waiting));
                    if (waiting == 0) break;
                    Check(capture.GetBuffer(out var data, out var frames, out var flags, out _, out var position));
                    var now = Stopwatch.GetTimestamp();
                    var length = (long)(frames * (double)Stopwatch.Frequency / Rate);
                    var timestamp = (long)(position * (Stopwatch.Frequency / 1e7));
                    // Some drivers report no usable time. The block then ends now.
                    if ((flags & BadTimestamp) != 0 || Math.Abs(now - timestamp) > Stopwatch.Frequency) timestamp = now - length;
                    if ((flags & Silent) == 0) _receive(new ReadOnlySpan<float>((void*)data, (int)frames * 2), timestamp);
                    else
                    {
                        if (silence.Length < frames * 2) silence = new float[frames * 2];
                        _receive(silence.AsSpan(0, (int)frames * 2), timestamp);
                    }
                    Check(capture.ReleaseBuffer(frames));
                }
                if (_source.Id is not null || Stopwatch.GetTimestamp() < nextDefaultCheck) continue;
                nextDefaultCheck = Stopwatch.GetTimestamp() + Stopwatch.Frequency;
                Check(devices.GetDefaultAudioEndpoint(0, 1, out var current));
                Check(current.GetId(out var currentId));
                Release(current);
                if (currentId != opened) return;
            }
        }
        finally
        {
            client?.Stop();
            Release(capture);
            Release(client);
            Release(device);
            Release(devices);
        }
    }

    private static string? FriendlyName(IMMDevice device)
    {
        if (device.OpenPropertyStore(0, out var properties) < 0) return null;
        var key = new PropertyKey { Format = new("a45c254e-df1c-4efd-8020-67d146a850e0"), Id = 14 };
        var value = default(PropertyValue);
        try { return properties.GetValue(ref key, out value) >= 0 && value.Type == 31 ? Marshal.PtrToStringUni(value.Pointer) : null; }
        finally
        {
            PropVariantClear(ref value);
            Release(properties);
        }
    }

    private static IMMDeviceEnumerator CreateEnumerator() => OperatingSystem.IsWindows()
        ? (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new("BCDE0395-E52F-467C-8E3D-C4579291692E"), throwOnError: true)!)!
        : throw new COMException("Sound inputs need Windows.");
    // One exception type for every code. The runtime would translate some codes into unrelated exceptions.
    private static void Check(int result) { if (result < 0) throw new COMException(null, result); }
    private static void Release(object? instance) { if (instance is not null && OperatingSystem.IsWindows()) Marshal.ReleaseComObject(instance); }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormat { public ushort Tag, Channels; public uint Rate, BytesPerSecond; public ushort BlockAlign, Bits, Extra; }
    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey { public Guid Format; public uint Id; }
    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyValue { public ushort Type, Reserved1, Reserved2, Reserved3; public nint Pointer, Second; }

    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropertyValue value);

    // Only the leading members up to the last one in use are declared. Their order is part of the Windows interface.
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, uint states, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IMMDevice device);
    }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid type, uint context, nint parameters, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
        [PreserveSig] int OpenPropertyStore(uint access, out IPropertyStore properties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropertyValue value);
    }
    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private unsafe interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, uint flags, long duration, long period, WaveFormat* format, Guid* session);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint frames);
        [PreserveSig] int IsFormatSupported(int shareMode, WaveFormat* format, nint closest);
        [PreserveSig] int GetMixFormat(out nint format);
        [PreserveSig] int GetDevicePeriod(out long normal, out long minimum);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(nint handle);
        [PreserveSig] int GetService(ref Guid type, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }
    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out nint data, out uint frames, out uint flags, out ulong devicePosition, out ulong time);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }
}
