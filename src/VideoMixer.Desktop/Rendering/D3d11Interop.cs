using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Silk.NET.OpenGL;

namespace VideoMixer.Desktop.Rendering;

/// <summary>Access to the D3D11 immediate context behind one current ANGLE context.</summary>
internal sealed unsafe partial class D3d11Interop : ID3d11StagingContext, IDisposable
{
    private const int EglNone = 0x3038, EglDevice = 0x322C, EglD3d11Device = 0x33A1;
    private const int EglImagePreserved = 0x30D2;
    private const uint EglD3d11Texture = 0x3484;
    private const uint FormatRgba8Unorm = 28, BindShaderResourceAndRenderTarget = 0x28, ResourceShared = 0x2, ResourceKeyedMutex = 0x100;
    private const uint FenceShared = 0x2, GenericAll = 0x10000000;
    private const uint UsageStaging = 3, CpuAccessWrite = 0x10000, MapWrite = 2, MapDoNotWait = 0x100000;
    private const int StillDrawing = unchecked((int)0x887A000A);
    private static readonly Guid DxgiDeviceId = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    private static readonly Guid DxgiResourceId = new("035f3ab4-482e-4e50-b41f-8a7f8bd8960b");
    private static readonly Guid DxgiKeyedMutexId = new("9d8e1289-d7b3-465f-8126-250e349af85d");
    private static readonly Guid Device5Id = new("8ffde202-a0e7-45df-9e01-e837801b5ea0");
    private static readonly Guid Context4Id = new("917600da-f58c-4c33-98d8-3e15b390fa24");
    private static readonly Guid FenceId = new("affde9d1-1df7-4bb7-8a34-0f46251dab80");
    private static readonly Guid Texture2DId = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");

    private readonly GL _gl;
    private readonly delegate* unmanaged[Stdcall]<nint, nint, uint, nint, int*, nint> _createImage;
    private readonly delegate* unmanaged[Stdcall]<nint, nint, uint> _destroyImage;
    private readonly delegate* unmanaged[Stdcall]<uint, nint, void> _bindImage;
    private readonly delegate* unmanaged[Stdcall]<int> _eglError;
    private nint _device, _context;

    public D3d11Interop(Func<string, nint> resolve, GL gl)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Shared D3D11 media requires Windows.");
        _gl = gl;
        var getDisplay = (delegate* unmanaged[Stdcall]<nint>)Lookup(resolve, "eglGetCurrentDisplay");
        var queryDisplay = (delegate* unmanaged[Stdcall]<nint, int, nint*, uint>)Lookup(resolve, "eglQueryDisplayAttribEXT");
        var queryDevice = (delegate* unmanaged[Stdcall]<nint, int, nint*, uint>)Lookup(resolve, "eglQueryDeviceAttribEXT");
        Display = getDisplay();
        nint eglDevice, nativeDevice;
        if (Display == 0 || queryDisplay(Display, EglDevice, &eglDevice) == 0 || eglDevice == 0 ||
            queryDevice(eglDevice, EglD3d11Device, &nativeDevice) == 0 || nativeDevice == 0)
            throw new NotSupportedException("The current EGL display does not expose an ANGLE D3D11 device.");

        _createImage = (delegate* unmanaged[Stdcall]<nint, nint, uint, nint, int*, nint>)Lookup(resolve, "eglCreateImageKHR");
        _destroyImage = (delegate* unmanaged[Stdcall]<nint, nint, uint>)Lookup(resolve, "eglDestroyImageKHR");
        _bindImage = (delegate* unmanaged[Stdcall]<uint, nint, void>)Lookup(resolve, "glEGLImageTargetTexture2DOES");
        _eglError = (delegate* unmanaged[Stdcall]<int>)Lookup(resolve, "eglGetError");

        _device = Query(nativeDevice, Device5Id, "ID3D11Device5");
        try
        {
            AdapterLuid = ReadAdapterLuid(_device);
            var getImmediateContext = (delegate* unmanaged[Stdcall]<nint, nint*, void>)Slot(_device, 40);
            nint immediate;
            getImmediateContext(_device, &immediate);
            try { _context = Query(immediate, Context4Id, "ID3D11DeviceContext4"); }
            finally { Release(immediate); }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private nint Display { get; }
    public long AdapterLuid { get; }

    public D3d11Texture CreateTexture(uint width, uint height, bool shared = true)
    {
        var resource = CreateResource(width, height, 0, BindShaderResourceAndRenderTarget, 0, shared ? ResourceShared : 0);
        return BindTexture(resource, 0, width, height, shared);
    }

    internal D3d11CompositionTexture CreateCompositionTexture(uint width, uint height)
    {
        var resource = CreateResource(width, height, 0, BindShaderResourceAndRenderTarget, 0, ResourceKeyedMutex);
        nint mutex;
        try { mutex = Query(resource, DxgiKeyedMutexId, "IDXGIKeyedMutex"); }
        catch { Release(resource); throw; }
        try { return new(BindTexture(resource, 0, width, height), mutex); }
        catch { Release(mutex); throw; }
    }

    internal nint CreateUploadStaging(uint width, uint height) => CreateResource(width, height, UsageStaging, 0, CpuAccessWrite, 0);
    nint ID3d11StagingContext.CreateUploadStaging(uint width, uint height) => CreateUploadStaging(width, height);

    bool ID3d11StagingContext.TryWriteStaging(nint staging, uint width, uint height, ReadOnlySpan<byte> pixels, BenchmarkRenderSamples? samples) =>
        TryWriteStaging(staging, width, height, pixels, samples);

    private nint CreateResource(uint width, uint height, uint usage, uint bind, uint cpuAccess, uint misc) =>
        CreateResource(_device, width, height, usage, bind, cpuAccess, misc);

    private static nint CreateResource(nint device, uint width, uint height, uint usage, uint bind, uint cpuAccess, uint misc)
    {
        CheckDimensions(width, height);
        var description = new TextureDescription
        {
            Width = width, Height = height, MipLevels = 1, ArraySize = 1, Format = FormatRgba8Unorm,
            SampleCount = 1, Usage = usage, BindFlags = bind, CpuAccessFlags = cpuAccess, MiscFlags = misc
        };
        var create = (delegate* unmanaged[Stdcall]<nint, TextureDescription*, nint, nint*, int>)Slot(device, 5);
        nint resource;
        Check(create(device, &description, 0, &resource), "CreateTexture2D");
        return resource;
    }

    public D3d11Texture OpenTexture(nint handle, uint width, uint height)
        => BindTexture(OpenSharedTexture(handle, width, height), handle, width, height);

    internal D3d11CompositionTexture OpenCompositionTexture(nint handle, uint width, uint height)
    {
        var resource = OpenSharedTexture(handle, width, height);
        nint mutex;
        try { mutex = Query(resource, DxgiKeyedMutexId, "IDXGIKeyedMutex"); }
        catch { Release(resource); throw; }
        try { return new(BindTexture(resource, handle, width, height), mutex); }
        catch { Release(mutex); throw; }
    }

    private nint OpenSharedTexture(nint handle, uint width, uint height)
    {
        if (handle == 0) throw new ArgumentException("Missing shared texture handle.", nameof(handle));
        CheckDimensions(width, height);
        var open = (delegate* unmanaged[Stdcall]<nint, nint, Guid*, nint*, int>)Slot(_device, 28);
        var iid = Texture2DId;
        nint resource;
        Check(open(_device, handle, &iid, &resource), "OpenSharedResource");
        return resource;
    }

    private D3d11Texture BindTexture(nint resource, nint handle, uint width, uint height, bool shared = true)
    {
        nint image = 0;
        uint texture = 0;
        _gl.GetInteger(GetPName.TextureBinding2D, out var previousBinding);
        try
        {
            if (handle != 0) CheckTextureDescription(resource, width, height);
            else if (shared) handle = ReadSharedTextureHandle(resource);

            var attributes = stackalloc int[] { EglImagePreserved, 1, EglNone };
            image = _createImage(Display, 0, EglD3d11Texture, resource, attributes);
            if (image == 0) throw new NotSupportedException($"ANGLE could not import the D3D11 texture (EGL 0x{_eglError():X4}).");
            texture = _gl.GenTexture();
            _gl.BindTexture(TextureTarget.Texture2D, texture);
            _bindImage((uint)TextureTarget.Texture2D, image);
            _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
            _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            if (_gl.GetError() is not GLEnum.NoError and var error)
                throw new InvalidOperationException($"Binding the shared EGLImage failed ({error}).");

            // EGL_KHR_image_base lets the bound GL sibling outlive this handle. Only the
            // GL object and its owned D3D reference remain for normal or lost-context cleanup.
            return new(this, resource, handle, texture, width, height);
        }
        catch
        {
            if (texture != 0) _gl.DeleteTexture(texture);
            Release(resource);
            throw;
        }
        finally
        {
            if (image != 0) _destroyImage(Display, image);
            _gl.BindTexture(TextureTarget.Texture2D, (uint)previousBinding);
        }
    }

    public D3d11Fence CreateSharedFence() => CreateFence(shared: true);

    internal D3d11Fence CreateFence(bool shared = false) => CreateFence(_device, shared);

    private static D3d11Fence CreateFence(nint device, bool shared)
    {
        var create = (delegate* unmanaged[Stdcall]<nint, ulong, uint, Guid*, nint*, int>)Slot(device, 68);
        var iid = FenceId;
        nint fence;
        Check(create(device, 0, shared ? FenceShared : 0, &iid, &fence), "CreateFence");
        if (!shared) return new(fence);
        try
        {
            var export = (delegate* unmanaged[Stdcall]<nint, nint, uint, char*, nint*, int>)Slot(fence, 7);
            nint handle;
            Check(export(fence, 0, GenericAll, null, &handle), "CreateSharedHandle");
            if (handle == 0) throw new NotSupportedException("D3D11 did not return a shared fence handle.");
            return new(fence, new SafeFileHandle(handle, ownsHandle: true));
        }
        catch
        {
            Release(fence);
            throw;
        }
    }

    public D3d11Fence OpenFence(nint handle)
    {
        if (handle == 0) throw new ArgumentException("Missing shared fence handle.", nameof(handle));
        var open = (delegate* unmanaged[Stdcall]<nint, nint, Guid*, nint*, int>)Slot(_device, 67);
        var iid = FenceId;
        nint fence;
        Check(open(_device, handle, &iid, &fence), "OpenSharedFence");
        return new(fence);
    }

    public void Wait(D3d11Fence fence, ulong value) => Queue(_context, fence, value, 148, "Wait");
    public void Signal(D3d11Fence fence, ulong value) => Queue(_context, fence, value, 147, "Signal");

    public void Flush() => Flush(_context);

    private static void Flush(nint context)
    {
        // ANGLE uses this same immediate context. D3D11 Flush submits work and the queued
        // fence signal together without a completion wait on the CPU.
        var flush = (delegate* unmanaged[Stdcall]<nint, void>)Slot(context, 111);
        flush(context);
    }

    public void CheckDevice()
    {
        var reason = (delegate* unmanaged[Stdcall]<nint, int>)Slot(_device, 39);
        Check(reason(_device), "GetDeviceRemovedReason");
    }

    internal void Upload(nint resource, uint width, uint height, ReadOnlySpan<byte> rgba)
    {
        var rowBytes = width * 4;
        if (rgba.Length != checked((int)(rowBytes * height))) throw new ArgumentException("Shared texture size mismatch.", nameof(rgba));
        var update = (delegate* unmanaged[Stdcall]<nint, nint, uint, nint, byte*, uint, uint, void>)Slot(_context, 48);
        fixed (byte* data = rgba) update(_context, resource, 0, 0, data, rowBytes, 0);
    }

    internal bool TryWriteStaging(nint staging, uint width, uint height, ReadOnlySpan<byte> pixels, BenchmarkRenderSamples? samples = null) =>
        TryWriteStaging(_context, staging, width, height, pixels, samples);

    private static bool TryWriteStaging(nint context, nint staging, uint width, uint height, ReadOnlySpan<byte> pixels, BenchmarkRenderSamples? samples)
    {
        var rowBytes = checked((int)width * 4);
        if (pixels.Length != checked(rowBytes * (int)height)) throw new ArgumentException("Upload size mismatch.", nameof(pixels));
        var map = (delegate* unmanaged[Stdcall]<nint, nint, uint, uint, uint, MappedResource*, int>)Slot(context, 14);
        MappedResource mapped;
        var started = samples is null ? 0 : Stopwatch.GetTimestamp();
        var status = map(context, staging, 0, MapWrite, MapDoNotWait, &mapped);
        samples?.RecordStagingMap(started);
        if (status == StillDrawing) return false;
        Check(status, "Map upload texture");
        try
        {
            if (mapped.Data == null || mapped.RowPitch < rowBytes)
                throw new InvalidOperationException("D3D11 returned an invalid upload row pitch.");
            var copying = samples is null ? 0 : Stopwatch.GetTimestamp();
            CopyRows(pixels, mapped, rowBytes, (int)height);
            samples?.RecordStagingTransfer(copying);
        }
        finally
        {
            var unmap = (delegate* unmanaged[Stdcall]<nint, nint, uint, void>)Slot(context, 15);
            var unmapping = samples is null ? 0 : Stopwatch.GetTimestamp();
            unmap(context, staging, 0);
            samples?.RecordStagingUnmap(unmapping);
        }
        return true;
    }

    internal void CopyUpload(nint destination, nint staging) =>
        CopyUpload(_context, destination, staging);

    private static void CopyUpload(nint context, nint destination, nint staging) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, nint, void>)Slot(context, 47))(context, destination, staging);

    internal void DeleteTexture(uint texture) => _gl.DeleteTexture(texture);

    internal uint CreateTextureFramebuffer(uint texture)
    {
        var framebuffer = _gl.GenFramebuffer();
        if (framebuffer == 0) throw new InvalidOperationException("Could not allocate a shared canvas framebuffer.");
        try
        {
            _gl.BindFramebuffer(FramebufferTarget.Framebuffer, framebuffer);
            _gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0,
                TextureTarget.Texture2D, texture, 0);
            if (_gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer) != GLEnum.FramebufferComplete)
                throw new InvalidOperationException("The shared canvas is not renderable.");
            return framebuffer;
        }
        catch
        {
            _gl.DeleteFramebuffer(framebuffer);
            throw;
        }
    }

    internal void DeleteTextureFramebuffer(uint framebuffer) => _gl.DeleteFramebuffer(framebuffer);

    private static void Queue(nint context, D3d11Fence fence, ulong value, int method, string name)
    {
        var queue = (delegate* unmanaged[Stdcall]<nint, nint, ulong, int>)Slot(context, method);
        Check(queue(context, fence.Pointer, value), name);
    }

    private static long ReadAdapterLuid(nint device)
    {
        var dxgi = Query(device, DxgiDeviceId, "IDXGIDevice");
        nint adapter = 0;
        try
        {
            var getAdapter = (delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(dxgi, 7);
            Check(getAdapter(dxgi, &adapter), "GetAdapter");
            var getDescription = (delegate* unmanaged[Stdcall]<nint, AdapterDescription*, int>)Slot(adapter, 8);
            AdapterDescription description;
            Check(getDescription(adapter, &description), "GetDesc");
            return ((long)description.AdapterLuidHigh << 32) | description.AdapterLuidLow;
        }
        finally
        {
            Release(adapter);
            Release(dxgi);
        }
    }

    private static nint ReadSharedTextureHandle(nint resource)
    {
        var dxgi = Query(resource, DxgiResourceId, "IDXGIResource");
        try
        {
            var getHandle = (delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(dxgi, 8);
            nint handle;
            Check(getHandle(dxgi, &handle), "GetSharedHandle");
            if (handle == 0) throw new NotSupportedException("DXGI did not return a shared texture handle.");
            return handle;
        }
        finally { Release(dxgi); }
    }

    private static void CheckTextureDescription(nint resource, uint width, uint height)
    {
        var getDescription = (delegate* unmanaged[Stdcall]<nint, TextureDescription*, void>)Slot(resource, 10);
        TextureDescription description;
        getDescription(resource, &description);
        if (description.Width != width || description.Height != height || description.Format != FormatRgba8Unorm ||
            description.MipLevels != 1 || description.ArraySize != 1 || description.SampleCount != 1)
            throw new InvalidOperationException("The imported D3D11 texture has a different layout.");
    }

    private static void CheckDimensions(uint width, uint height)
    {
        if (width is 0 or > 16384 || height is 0 or > 16384)
            throw new ArgumentOutOfRangeException(nameof(width), "Invalid D3D11 texture dimensions.");
    }

    private static nint Query(nint pointer, Guid iid, string name)
    {
        var query = (delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Slot(pointer, 0);
        nint result;
        Check(query(pointer, &iid, &result), $"QueryInterface {name}");
        if (result == 0) throw new NotSupportedException($"D3D11 did not expose {name}.");
        return result;
    }

    internal static void Check(int result, string operation)
    {
        if (result < 0) throw new COMException($"D3D11 {operation} failed (0x{result:X8}).", result);
    }

    private static nint Lookup(Func<string, nint> resolve, string function)
    {
        // A few GL proc address loaders return sentinel values for absent extensions.
        var address = resolve(function);
        if ((nuint)address < 65536 || address == -1) throw new NotSupportedException($"ANGLE does not expose {function}.");
        return address;
    }

    // COM ABI indices follow the Windows SDK d3d11*.h and dxgi.h interface definitions.
    internal static nint Slot(nint pointer, int index) => pointer != 0 ? (*(nint**)pointer)[index]
        : throw new ObjectDisposedException(nameof(D3d11Interop));

    internal static void Release(nint pointer)
    {
        if (pointer != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(pointer, 2))(pointer);
    }

    internal static void RetainUntil(nint resource, Task pending)
    {
        if (pending.IsCompleted) return;
        AddReference(resource);
        _ = pending.ContinueWith(static (_, state) => Release((nint)state!), resource,
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    internal static void AddReference(nint resource) => ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(resource, 1))(resource);

    public void Dispose()
    {
        Release(_context);
        Release(_device);
        _context = _device = 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TextureDescription
    {
        public uint Width, Height, MipLevels, ArraySize, Format, SampleCount, SampleQuality,
            Usage, BindFlags, CpuAccessFlags, MiscFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MappedResource
    {
        public byte* Data;
        public uint RowPitch, DepthPitch;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AdapterDescription
    {
        public fixed char Description[128];
        public uint VendorId, DeviceId, SubsystemId, Revision;
        public nuint DedicatedVideoMemory, DedicatedSystemMemory, SharedSystemMemory;
        public uint AdapterLuidLow;
        public int AdapterLuidHigh;
    }
}

internal sealed unsafe class D3d11CompositionTexture(D3d11Texture texture, nint mutex) : IDisposable
{
    internal D3d11Texture Texture { get; } = texture;

    internal bool TryAcquire(ulong key = 0)
    {
        var acquire = (delegate* unmanaged[Stdcall]<nint, ulong, uint, int>)D3d11Interop.Slot(mutex, 8);
        var result = acquire(mutex, key, 0);
        if (result == 258) return false; // WAIT_TIMEOUT with a zero timeout.
        D3d11Interop.Check(result, "AcquireSync");
        if (result != 0) throw new InvalidOperationException("The composition texture's keyed mutex was abandoned.");
        return true;
    }

    internal void ReleaseTo(ulong key)
    {
        var release = (delegate* unmanaged[Stdcall]<nint, ulong, int>)D3d11Interop.Slot(mutex, 9);
        D3d11Interop.Check(release(mutex, key), "ReleaseSync");
    }

    public void Dispose()
    {
        Texture.Dispose();
        D3d11Interop.Release(mutex);
        mutex = 0;
    }

    internal void Abandon()
    {
        Texture.Abandon();
        D3d11Interop.Release(mutex);
        mutex = 0;
    }
}

internal sealed class D3d11Fence(nint pointer, SafeFileHandle? handle = null) : IDisposable
{
    internal nint Pointer => pointer;
    public nint SharedHandle => handle?.DangerousGetHandle() ?? 0;

    public ulong ReadCompletedValue() => ReadCompletedValue(pointer);
    internal D3d11ResourceReference Retain() => new(pointer);

    internal static unsafe ulong ReadCompletedValue(nint fence) =>
        ((delegate* unmanaged[Stdcall]<nint, ulong>)D3d11Interop.Slot(fence, 8))(fence);

    internal unsafe void SignalEventOnCompletion(ulong value, SafeWaitHandle notification)
    {
        var register = (delegate* unmanaged[Stdcall]<nint, ulong, nint, int>)D3d11Interop.Slot(pointer, 9);
        D3d11Interop.Check(register(pointer, value, notification.DangerousGetHandle()), "SetEventOnCompletion");
    }

    public void Dispose()
    {
        D3d11Interop.Release(pointer);
        pointer = 0;
        handle?.Dispose();
    }
}

internal sealed class D3d11Texture(D3d11Interop owner, nint resource, nint handle, uint texture,
    uint width, uint height) : IDisposable
{
    // A legacy DXGI resource handle stays valid through the COM references. It must not be closed as an NT handle.
    public nint Handle { get; } = handle;
    public uint Texture { get; private set; } = texture;
    private uint _framebuffer;
    internal void RetainForImport(Task import) => D3d11Interop.RetainUntil(resource, import);
    internal D3d11ResourceReference Retain() => new(resource);
    internal void TransferGlOwnership() => Texture = 0;

    internal uint GetRenderFramebuffer()
    {
        ObjectDisposedException.ThrowIf(resource == 0, this);
        if (_framebuffer == 0) _framebuffer = owner.CreateTextureFramebuffer(Texture);
        return _framebuffer;
    }

    public void Upload(ReadOnlySpan<byte> rgba)
    {
        ObjectDisposedException.ThrowIf(resource == 0, this);
        owner.Upload(resource, width, height, rgba);
    }

    public void CopyUpload(nint staging)
    {
        ObjectDisposedException.ThrowIf(resource == 0, this);
        owner.CopyUpload(resource, staging);
    }

    public void Dispose()
    {
        if (_framebuffer != 0) owner.DeleteTextureFramebuffer(_framebuffer);
        if (Texture != 0) owner.DeleteTexture(Texture);
        Abandon();
    }

    // On context loss ANGLE owns the GL object. Only our COM reference can be released here.
    public void Abandon()
    {
        D3d11Interop.Release(resource);
        resource = 0;
        Texture = 0;
        _framebuffer = 0;
    }
}

internal sealed class D3d11ResourceReference : SafeHandleZeroOrMinusOneIsInvalid
{
    internal D3d11ResourceReference(nint resource) : base(ownsHandle: true)
    {
        ObjectDisposedException.ThrowIf(resource == 0, this);
        D3d11Interop.AddReference(resource);
        SetHandle(resource);
    }

    protected override bool ReleaseHandle()
    {
        D3d11Interop.Release(handle);
        return true;
    }
}
