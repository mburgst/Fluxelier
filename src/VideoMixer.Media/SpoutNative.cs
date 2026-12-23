using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using Microsoft.Win32.SafeHandles;
using VideoMixer.Core;

namespace VideoMixer.Media;

internal sealed class SpoutHandle : SafeHandleZeroOrMinusOneIsInvalid
{
    public SpoutHandle() : base(ownsHandle: true) { }
    protected override bool ReleaseHandle() { SpoutNative.Close(handle); return true; }
}

internal static class SpoutNative
{
    private const string Library = "Fluxelier.SpoutDX.dll";
    private const int NameCapacity = 256;
    internal static bool Available => OperatingSystem.IsWindows() && RuntimeInformation.ProcessArchitecture == Architecture.X64 &&
        Ssse3.IsSupported && File.Exists(Path.Combine(AppContext.BaseDirectory, Library));

    internal static string[] ListSenders()
    {
        if (!Available) return [];
        const int maxSenders = 128;
        var buffer = new byte[maxSenders * NameCapacity];
        var pinned = GCHandle.Alloc(buffer, GCHandleType.Pinned);
        try
        {
            var start = pinned.AddrOfPinnedObject();
            var count = List(start, maxSenders);
            if (count < 0 || count > maxSenders) throw new InvalidOperationException("The Spout sender list is unavailable.");
            var results = new List<string>(count);
            for (var i = 0; i < count; i++)
                if (Marshal.PtrToStringAnsi(start + i * NameCapacity) is { } name && SpoutSenderName.IsValid(name)) results.Add(name);
            return results.Distinct(StringComparer.Ordinal).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        finally { pinned.Free(); }
    }

    internal static SpoutHandle Open(string name, bool send)
    {
        if (!SpoutSenderName.IsValid(name)) throw new ArgumentException("Enter a valid Spout sender name.", nameof(name));
        if (!Available) throw new InvalidOperationException("Spout requires Windows x64, SSSE3 and the Spout bridge.");
        var encoded = Marshal.StringToCoTaskMemAnsi(name);
        try
        {
            var bytes = 0;
            while (bytes < NameCapacity && Marshal.ReadByte(encoded, bytes) != 0) bytes++;
            if (bytes >= NameCapacity || Marshal.PtrToStringAnsi(encoded) != name)
                throw new ArgumentException("This sender name cannot be represented by the Windows Spout SDK.", nameof(name));
            var handle = OpenNative(encoded, send ? 1 : 0);
            if (!handle.IsInvalid) return handle;
            handle.Dispose();
            throw new InvalidOperationException(send ? "Spout could not open Direct3D or the sender name is in use."
                : "Spout could not open Direct3D for this receiver.");
        }
        finally { Marshal.FreeCoTaskMem(encoded); }
    }

    [DllImport(Library, EntryPoint = "flux_spout_list", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    private static extern int List(nint names, int capacity);

    [DllImport(Library, EntryPoint = "flux_spout_open", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    private static extern SpoutHandle OpenNative(nint name, int send);

    [DllImport(Library, EntryPoint = "flux_spout_close", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    internal static extern void Close(nint handle);

    [DllImport(Library, EntryPoint = "flux_spout_send", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    internal static extern int Send(SpoutHandle handle, [In] byte[] pixels, uint width, uint height);

    [DllImport(Library, EntryPoint = "flux_spout_receive", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    internal static extern int Receive(SpoutHandle handle, [Out] byte[]? pixels, nuint capacity, out int width, out int height);
}
