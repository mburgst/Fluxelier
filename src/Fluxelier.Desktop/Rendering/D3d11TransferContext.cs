using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Fluxelier.Media;

namespace Fluxelier.Desktop.Rendering;

internal sealed class D3d11Reference : SafeHandleZeroOrMinusOneIsInvalid
{
    internal D3d11Reference(nint pointer) : base(ownsHandle: true) => SetHandle(pointer);

    protected override bool ReleaseHandle()
    {
        D3d11Interop.Release(handle);
        return true;
    }
}

internal interface ID3d11StagingContext
{
    nint CreateUploadStaging(uint width, uint height);
    bool TryWriteStaging(nint staging, uint width, uint height, ReadOnlySpan<byte> pixels, BenchmarkRenderSamples? samples);
}

internal sealed unsafe partial class D3d11Interop
{
    internal D3d11Reference RetainAdapter()
    {
        using var dxgi = new D3d11Reference(Query(_device, DxgiDeviceId, "IDXGIDevice"));
        var pointer = dxgi.DangerousGetHandle();
        var getAdapter = (delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(pointer, 7);
        nint adapter;
        Check(getAdapter(pointer, &adapter), "GetAdapter for upload device");
        return new(adapter);
    }

    /// <summary>A separate immediate context. Only the upload worker can call it.</summary>
    internal sealed class TransferContext : ID3d11StagingContext, IDisposable
    {
        private readonly D3d11Reference _device;
        private readonly D3d11Reference _context;

        internal TransferContext(D3d11Reference adapter)
        {
            const uint sdkVersion = 7;
            nint device, context;
            Check(D3D11CreateDevice(adapter.DangerousGetHandle(), 0, 0, 0, 0, 0, sdkVersion, &device, 0, &context),
                "D3D11CreateDevice for uploads");
            using var initialDevice = new D3d11Reference(device);
            using var initialContext = new D3d11Reference(context);
            _device = new(Query(device, Device5Id, "upload ID3D11Device5"));
            try { _context = new(Query(context, Context4Id, "upload ID3D11DeviceContext4")); }
            catch { _device.Dispose(); throw; }
        }

        [DllImport("d3d11.dll", ExactSpelling = true)]
        private static extern int D3D11CreateDevice(nint adapter, uint driverType, nint software, uint flags, nint levels,
            uint levelCount, uint sdkVersion, nint* device, nint featureLevel, nint* context);

        private nint Device => _device.DangerousGetHandle();
        private nint Immediate => _context.DangerousGetHandle();

        public nint CreateUploadStaging(uint width, uint height) => CreateResource(Device, width, height, UsageStaging, 0, CpuAccessWrite, 0);

        public bool TryWriteStaging(nint staging, uint width, uint height, ReadOnlySpan<byte> pixels, BenchmarkRenderSamples? samples) =>
            D3d11Interop.TryWriteStaging(Immediate, staging, width, height, pixels, samples);

        internal bool TryWriteLatest(nint staging, uint width, uint height, VideoFrame frame, long minimum, bool packed,
            out long captured, out long copyTicks)
        {
            captured = copyTicks = 0;
            var context = Immediate;
            var map = (delegate* unmanaged[Stdcall]<nint, nint, uint, uint, uint, MappedResource*, int>)Slot(context, 14);
            MappedResource mapped;
            var status = map(context, staging, 0, MapWrite, MapDoNotWait, &mapped);
            if (status == StillDrawing) return false;
            Check(status, "Map background upload texture");
            try
            {
                var rowBytes = checked((int)width * 4);
                if (mapped.Data == null || mapped.RowPitch < rowBytes)
                    throw new InvalidOperationException("D3D11 returned an invalid upload row pitch.");
                var started = Stopwatch.GetTimestamp();
                lock (frame.SyncRoot)
                {
                    captured = frame.Version;
                    var pixels = frame.Pixels;
                    if (captured <= minimum || frame.Format != FrameFormat.Rgba || frame.FilePublicationTimestamp(captured) == 0 ||
                        (packed && !frame.TryGetOpaqueRgb24(out pixels))) return false;
                    if (pixels.Length != checked(rowBytes * (int)height))
                        throw new ArgumentException("Upload size mismatch.", nameof(frame));
                    CopyRows(pixels, mapped, rowBytes, (int)height);
                }
                copyTicks = Stopwatch.GetTimestamp() - started;
                return true;
            }
            finally
            {
                var unmap = (delegate* unmanaged[Stdcall]<nint, nint, uint, void>)Slot(context, 15);
                unmap(context, staging, 0);
            }
        }

        internal (D3d11Reference Native, nint SharedHandle) CreateUploadImage(uint width, uint height)
        {
            var resource = new D3d11Reference(CreateResource(Device, width, height, 0, BindShaderResourceAndRenderTarget, 0, ResourceShared));
            try { return (resource, ReadSharedTextureHandle(resource.DangerousGetHandle())); }
            catch { resource.Dispose(); throw; }
        }

        internal void CopyUpload(D3d11Reference image, nint staging) =>
            D3d11Interop.CopyUpload(Immediate, image.DangerousGetHandle(), staging);

        internal D3d11Fence CreateFence() => D3d11Interop.CreateFence(Device, shared: false);

        internal void Submit(D3d11Fence fence, ulong value)
        {
            Queue(Immediate, fence, value, 147, "Signal upload fence");
            Flush(Immediate);
        }

        public void Dispose()
        {
            _context.Dispose();
            _device.Dispose();
        }
    }

    private static void CopyRows(ReadOnlySpan<byte> pixels, MappedResource mapped, int rowBytes, int height)
    {
        if (mapped.RowPitch == rowBytes) pixels.CopyTo(new Span<byte>(mapped.Data, pixels.Length));
        else
            for (var y = 0; y < height; y++)
                pixels.Slice(y * rowBytes, rowBytes).CopyTo(new Span<byte>(mapped.Data + y * (nint)mapped.RowPitch, rowBytes));
    }
}
