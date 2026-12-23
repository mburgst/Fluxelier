using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text;

namespace VideoMixer.Desktop;

internal sealed class VirtualCameraOutput
{
    internal const int Width = 1280;
    internal const int Height = 720;
    internal const int FrameBytes = Width * Height * 3 / 2;
    private static readonly TimeSpan FramePeriod = TimeSpan.FromSeconds(1d / 30);
    private static readonly TimeSpan MaxFrameAge = TimeSpan.FromMilliseconds(500);
    private readonly CancellationTokenSource _stop = new();
    private readonly object _stopLock = new();
    private readonly byte[] _rgba = new byte[Width * Height * 4];
    private readonly byte[] _nv12 = new byte[FrameBytes];
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private long _lastSample, _lastRequest, _connections, _frames;
    private long _generation, _sampleGeneration;
    private int _blackout, _slot;
    private Task? _stopping;
    private string _status = "Starting virtual camera…";

    [SupportedOSPlatform("windows")]
    internal VirtualCameraOutput(SecurityIdentifier sid, bool blackout, Guid? testClass = null)
    {
        _blackout = blackout ? 1 : 0;
        CameraClass = testClass ?? VirtualCameraRegistration.ClassId(sid);
        Completion = Task.Factory.StartNew(() => Run(sid, registerDevice: testClass is null), CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    internal Task Completion { get; }
    internal Task Ready => _ready.Task;
    internal string Status => Volatile.Read(ref _status);
    internal Guid CameraClass { get; }
    internal string? SymbolicLink { get; private set; }
    internal bool HasRecentRequest => Stopwatch.GetElapsedTime(Volatile.Read(ref _lastRequest)) < MaxFrameAge;
    internal string Counters => $"connections {Interlocked.Read(ref _connections)}, delivered frames {Interlocked.Read(ref _frames)}";

    internal void SetBlackout(bool value)
    {
        var state = value ? 1 : 0;
        if (Interlocked.Exchange(ref _blackout, state) != state) Invalidate();
    }

    internal void Invalidate() => Interlocked.Increment(ref _generation);

    internal void Sample(Action<byte[]> readProgram)
    {
        var now = Stopwatch.GetTimestamp();
        if (Completion.IsCompleted || _stop.IsCancellationRequested || Volatile.Read(ref _blackout) != 0 || !HasRecentRequest ||
            Stopwatch.GetElapsedTime(_lastSample, now) < FramePeriod) return;
        // A newer GL frame can replace an unread one. The worker owns slot 3 during conversion.
        var previous = Volatile.Read(ref _slot);
        if (previous is not (0 or 2) || Interlocked.CompareExchange(ref _slot, 1, previous) != previous) return;
        try
        {
            _sampleGeneration = Volatile.Read(ref _generation);
            readProgram(_rgba);
            _lastSample = now;
            Volatile.Write(ref _slot, 2);
        }
        catch
        {
            Volatile.Write(ref _slot, 0);
            Invalidate();
            throw;
        }
    }

    [SupportedOSPlatform("windows")]
    private void Run(SecurityIdentifier sid, bool registerDevice)
    {
        nint camera = 0;
        Mutex? reservation = null;
        try
        {
            reservation = ReservePublisher(CameraClass);
            if (registerDevice)
            {
                var name = new StringBuilder(2048);
                var cameraClass = CameraClass;
                ThrowIfFailed(StartCamera(in cameraClass, name, (uint)name.Capacity, out camera));
                SymbolicLink = name.ToString();
            }
            using var buffer = new VirtualCameraFrameBuffer(CameraClass, sid, registerDevice);
            Volatile.Write(ref _status, "Camera ready · select Fluxelier in Teams.");
            _ready.TrySetResult();
            Publish(buffer);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception or COMException or
            InvalidOperationException or DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            var message = error.HResult == unchecked((int)0x80070005)
                ? "Windows denied camera access. Check Windows camera privacy settings."
                : "Virtual camera could not start or stopped unexpectedly · " + error.Message;
            Volatile.Write(ref _status, message);
            _ready.TrySetException(new InvalidOperationException(message, error));
        }
        finally
        {
            try { if (camera != 0) StopCamera(camera); }
            finally { reservation?.Dispose(); }
        }
    }

    [SupportedOSPlatform("windows")]
    private void Publish(VirtualCameraFrameBuffer buffer)
    {
        long publishedGeneration = -1;
        while (!_stop.IsCancellationRequested)
        {
            if (buffer.TryFollowReader(out var attached))
            {
                Volatile.Write(ref _lastRequest, Stopwatch.GetTimestamp());
                if (attached) Interlocked.Increment(ref _connections);
                var generation = Volatile.Read(ref _generation);
                if (publishedGeneration != generation || Volatile.Read(ref _blackout) != 0) buffer.Clear();
                if (Interlocked.CompareExchange(ref _slot, 3, 2) == 2)
                {
                    try
                    {
                        if (_sampleGeneration == generation && Volatile.Read(ref _blackout) == 0 &&
                            Stopwatch.GetElapsedTime(_lastSample) < MaxFrameAge)
                        {
                            ConvertFrame(_rgba, _nv12);
                            if (_sampleGeneration == Volatile.Read(ref _generation))
                            {
                                buffer.Write(_nv12);
                                publishedGeneration = _sampleGeneration;
                                Interlocked.Increment(ref _frames);
                            }
                        }
                    }
                    finally { Volatile.Write(ref _slot, 0); }
                }
            }
            _stop.Token.WaitHandle.WaitOne(12);
        }
    }

    internal Task StopAsync()
    {
        lock (_stopLock) return _stopping ??= StopOutputAsync();
    }

    private async Task StopOutputAsync()
    {
        SetBlackout(true);
        await _stop.CancelAsync().ConfigureAwait(false);
        try { await Completion.ConfigureAwait(false); }
        finally { _stop.Dispose(); }
    }

    internal static Mutex ReservePublisher(Guid id)
    {
        var reservation = new Mutex(initiallyOwned: false, $@"Global\Fluxelier.VirtualCamera.Publisher.{id:B}", out var created);
        if (created) return reservation;
        reservation.Dispose();
        throw new InvalidOperationException("The Fluxelier camera is already active in another window for this Windows user.");
    }

    private static void ThrowIfFailed(int result)
    {
        if (result < 0) throw new COMException($"Media Foundation error 0x{result:X8}.", result);
    }

    [SupportedOSPlatform("windows")]
    internal static byte[] ReadSmokeFrame(Guid id, SecurityIdentifier sid, string? symbolicLink)
    {
        var frame = new byte[FrameBytes];
        ThrowIfFailed(ReadTestFrame(in id, sid.Value, symbolicLink, frame, (uint)frame.Length));
        return frame;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    [DllImport(VirtualCameraRegistration.Component, EntryPoint = "FluxelierStartCamera", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int StartCamera(in Guid id, StringBuilder symbolicLink, uint capacity, out nint camera);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    [DllImport(VirtualCameraRegistration.Component, EntryPoint = "FluxelierStopCamera", ExactSpelling = true)]
    private static extern void StopCamera(nint camera);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    [DllImport(VirtualCameraRegistration.Component, EntryPoint = "FluxelierConvertCameraFrame", ExactSpelling = true)]
    private static extern void ConvertFrame([In] byte[] rgba, [Out] byte[] nv12);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    [DllImport(VirtualCameraRegistration.Component, EntryPoint = "FluxelierReadTestFrame", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int ReadTestFrame(in Guid id, string sid, string? symbolicLink, [Out] byte[] nv12, uint size);
}
