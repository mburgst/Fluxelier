using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;

namespace VideoMixer.Desktop;

// Matches the fixed-size ProgramFrames::Mapping owned by the Media Foundation source.
[SupportedOSPlatform("windows")]
internal sealed unsafe class VirtualCameraFrameBuffer(Guid id, SecurityIdentifier sid, bool global) : IDisposable
{
    private const uint MapReadWrite = 0x6;
    private const uint ReadControl = 0x20000;
    private const int HeaderSize = 3 * sizeof(long);
    private readonly string _name = $@"{(global ? "Global" : "Local")}\Fluxelier.VirtualCamera.2.{id.ToString("B").ToUpperInvariant()}";
    private long* _view;
    private long _retryAt;

    internal bool TryFollowReader(out bool attached)
    {
        attached = false;
        var now = GetTickCount64();
        if (_view is null)
        {
            if (now < _retryAt) return false;
            _retryAt = now + 50;
            var mapping = OpenFileMapping(MapReadWrite | ReadControl, false, _name);
            if (mapping == 0) return false;
            try
            {
                if (!HasExpectedOwner(mapping)) return false;
                _view = (long*)MapViewOfFile(mapping, MapReadWrite, 0, 0, (nuint)(HeaderSize + VirtualCameraOutput.FrameBytes));
                if (_view is null) return false;
                Clear();
                attached = true;
            }
            finally { CloseHandle(mapping); }
        }
        var lastRequest = Interlocked.Read(ref _view[0]);
        if (lastRequest > 0 && lastRequest <= now && now - lastRequest < 500) return true;
        if (now - lastRequest >= 500) Dispose();
        return false;
    }

    private bool HasExpectedOwner(nint mapping)
    {
        const uint ownerInformation = 1;
        const int kernelObject = 6;
        var result = GetSecurityInfo(mapping, kernelObject, ownerInformation, out var owner, 0, 0, 0, out var descriptor);
        try
        {
            if (result != 0 || owner == 0) return false;
            var actual = new SecurityIdentifier(owner);
            return global ? actual.IsWellKnown(WellKnownSidType.LocalServiceSid) || actual.IsWellKnown(WellKnownSidType.LocalSystemSid)
                : actual == sid;
        }
        finally { if (descriptor != 0) LocalFree(descriptor); }
    }

    internal void Write(byte[] frame)
    {
        var writing = Interlocked.Read(ref _view[1]) | 1;
        Interlocked.Exchange(ref _view[1], writing);
        frame.AsSpan().CopyTo(new Span<byte>(_view + 3, VirtualCameraOutput.FrameBytes));
        Interlocked.Exchange(ref _view[2], GetTickCount64());
        Interlocked.Exchange(ref _view[1], writing + 1);
    }

    internal void Clear()
    {
        if (_view is null || Interlocked.Read(ref _view[2]) == 0) return;
        var writing = Interlocked.Read(ref _view[1]) | 1;
        Interlocked.Exchange(ref _view[1], writing);
        Interlocked.Exchange(ref _view[2], 0);
        Interlocked.Exchange(ref _view[1], writing + 1);
    }

    public void Dispose()
    {
        if (_view is null) return;
        Clear();
        UnmapViewOfFile((nint)_view);
        _view = null;
    }

    [DllImport("kernel32.dll", EntryPoint = "OpenFileMappingW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint OpenFileMapping(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, string name);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern nint MapViewOfFile(nint mapping, uint access, uint offsetHigh, uint offsetLow, nuint bytes);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnmapViewOfFile(nint view);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    private static extern uint GetSecurityInfo(nint handle, int type, uint security, out nint owner, nint group,
        nint dacl, nint sacl, out nint descriptor);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern nint LocalFree(nint memory);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern long GetTickCount64();
}
