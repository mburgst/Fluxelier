using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using Avalonia;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Surfaces;
using Avalonia.Platform;
using Avalonia.Platform.Surfaces;
using Avalonia.Win32.DirectX;

namespace VideoMixer.Desktop;

internal static class BenchmarkNativeSurfaces
{
    private const string DxgiSwapchainType = "Avalonia.Win32.DirectX.DxgiSwapchainWindow";
    private static readonly ConditionalWeakTable<IPlatformRenderSurface, OutputIdentity> Outputs = new();
    private static bool _installed, _dxgiTimingAvailable;
    private static int _backendLogged;

    internal static AppBuilder WithBenchmarkNativeSurfaceTiming(this AppBuilder builder, bool enabled)
    {
        if (!enabled || builder.RenderingSubsystemInitializer is not { } initialize) return builder;

        // Win32 starts the compositor render loop during windowing subsystem setup.
        // Its first tick can cache a backend before AfterPlatformServicesSetup runs.
        return builder.UseRenderingSubsystem(() =>
        {
            initialize();
            Install();
        }, builder.RenderingSubsystemName ?? string.Empty);
    }

    private static void Install()
    {
        if (_installed) return;
        // Avalonia 12.1.5 exposes these interfaces in its implementation assembly.
        // The reference assembly prevents implementing them directly.
        try
        {
            var locatorType = typeof(AvaloniaLocator);
            var serviceType = typeof(IPlatformRenderInterface);
            var locator = locatorType.GetProperty("CurrentMutable")?.GetValue(null);
            var service = locatorType.GetMethod("GetService", [typeof(Type)])?.Invoke(locator, [serviceType]);
            var bind = locatorType.GetMethod("BindToSelf")?.MakeGenericMethod(serviceType);
            if (locator is null || service is null || bind is null)
            {
                AppLog.Write("Benchmark native surface timing unavailable (render interface cannot be decorated).");
                return;
            }
            var proxy = Wrap(serviceType, service, Layer.Service);

            // Generate every proxy before replacing Avalonia's service registration.
            _ = NewProxy(typeof(IPlatformRenderInterfaceContext));
            _ = NewProxy(typeof(IDirect3D11TexturePlatformSurface2));
            _ = NewProxy(typeof(IDirect3D11TextureRenderTarget2));
            _dxgiTimingAvailable = PrepareDxgiTiming();
            bind.Invoke(locator, [proxy]);
            _installed = true;
            AppLog.Write("Benchmark native surface timing installed.");
        }
        catch (Exception error) when (IsTimingUnavailable(error))
        {
            AppLog.Write($"Benchmark native surface timing unavailable ({error.GetType().Name}).");
        }
    }

    private static bool PrepareDxgiTiming()
    {
        try
        {
            _ = NewProxy(typeof(IGlPlatformSurface));
            _ = NewProxy(typeof(IGlPlatformSurfaceRenderTarget));
            return true;
        }
        catch (Exception error) when (IsTimingUnavailable(error))
        {
            AppLog.Write($"Benchmark DXGI surface timing unavailable ({error.GetType().Name}).");
            return false;
        }
    }

    private static bool IsTimingUnavailable(Exception error) => error is ReflectionTypeLoadException or TypeLoadException or
        MemberAccessException or TargetInvocationException or NotSupportedException or ArgumentException or
        InvalidOperationException or TargetException;

    internal static void RegisterOutput(object? window, int output)
    {
        if (!_installed) return;
        if (window?.GetType().GetProperty("Surfaces")?.GetValue(window) is IPlatformRenderSurface[] surfaces)
        {
            foreach (var surface in surfaces)
            {
                var surfaceInterface = surface switch
                {
                    IDirect3D11TexturePlatformSurface2 => typeof(IDirect3D11TexturePlatformSurface2),
                    IGlPlatformSurface when _dxgiTimingAvailable && surface.GetType().FullName == DxgiSwapchainType
                        => typeof(IGlPlatformSurface),
                    _ => null
                };
                if (surfaceInterface is null) continue;
                Outputs.GetValue(surface, _ => new OutputIdentity(output, surfaceInterface));
                AppLog.Write($"Benchmark native surface timing registered for output {output + 1} ({surface.GetType().Name}).");
                return;
            }
        }
        AppLog.Write($"Benchmark native surface timing has no supported surface for output {output + 1}.");
    }

    internal sealed class OutputIdentity(int index, Type surfaceInterface)
    {
        internal int Index { get; } = index;
        internal Type SurfaceInterface { get; } = surfaceInterface;
        private int _firstDrawLogged;

        internal void LogFirstDraw()
        {
            if (Volatile.Read(ref _firstDrawLogged) == 0 && Interlocked.Exchange(ref _firstDrawLogged, 1) == 0)
                ThreadPool.QueueUserWorkItem(static output =>
                    AppLog.Write($"Benchmark native surface timing received its first draw for output {output + 1}."),
                    Index, preferLocal: false);
        }
    }
    internal enum Layer { Service, Context, Surface, Target }

    private static ForwardingProxy NewProxy(Type type) =>
        (ForwardingProxy)DispatchProxy.Create(type, typeof(ForwardingProxy));

    private static object Wrap(Type type, object source, Layer layer, OutputIdentity? output = null)
    {
        var proxy = NewProxy(type);
        proxy.Configure(source, layer, output);
        return proxy;
    }

    private static IPlatformRenderSurface[] WrapOutputSurfaces(IPlatformRenderSurface[] surfaces)
    {
        IPlatformRenderSurface[]? wrapped = null;
        for (var index = 0; index < surfaces.Length; index++)
        {
            var surface = surfaces[index];
            if (!Outputs.TryGetValue(surface, out var output)) continue;
            wrapped ??= (IPlatformRenderSurface[])surfaces.Clone();
            wrapped[index] = (IPlatformRenderSurface)Wrap(output.SurfaceInterface, surface, Layer.Surface, output);
        }
        return wrapped ?? surfaces;
    }

    // DispatchProxy creates a subclass of this type at startup, before a surface is in use.
    public class ForwardingProxy : DispatchProxy
    {
        private object _source = null!;
        private Layer _layer;
        private OutputIdentity? _output;

        internal void Configure(object source, Layer layer, OutputIdentity? output)
        {
            _source = source;
            _layer = layer;
            _output = output;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            ArgumentNullException.ThrowIfNull(targetMethod);

            if (_layer == Layer.Target && targetMethod.Name == "BeginDraw")
            {
                _output?.LogFirstDraw();
                var output = _output?.Index;
                var start = Stopwatch.GetTimestamp();
                object? session;
                try { session = Forward(targetMethod, args); }
                finally
                {
                    BenchmarkAvaloniaTiming.ObserveTargetSurface(start, Stopwatch.GetTimestamp(),
                        BenchmarkAvaloniaClockPhase.TargetSurfaceAcquire, output);
                }
                return session switch
                {
                    IDirect3D11TextureRenderTargetRenderSession native => new TimedSession(native, output),
                    IGlPlatformSurfaceRenderingSession gl => new TimedGlSession(gl, output),
                    _ => session
                };
            }

            if (_layer == Layer.Context && targetMethod.Name == "CreateRenderTarget" &&
                args?[0] is IEnumerable<IPlatformRenderSurface> surfaces)
                args[0] = WrapOutputSurfaces(surfaces as IPlatformRenderSurface[] ?? surfaces.ToArray());

            var result = Forward(targetMethod, args);
            if (result is null) return null;
            return (_layer, targetMethod.Name) switch
            {
                (Layer.Service, "CreateBackendContext") => WrapBackendContext(targetMethod, result),
                (Layer.Surface, "CreateRenderTarget" or "CreateGlRenderTarget") => Wrap(targetMethod.ReturnType, result, Layer.Target, _output),
                _ => result
            };
        }

        private static object WrapBackendContext(MethodInfo method, object context)
        {
            if (Interlocked.Exchange(ref _backendLogged, 1) == 0)
                ThreadPool.QueueUserWorkItem(static _ => AppLog.Write("Benchmark native surface timing reached the rendering backend."));
            return Wrap(method.ReturnType, context, Layer.Context);
        }

        private object? Forward(MethodInfo method, object?[]? args)
        {
            try { return method.Invoke(_source, args); }
            catch (TargetInvocationException error) when (error.InnerException is { } original)
            {
                ExceptionDispatchInfo.Throw(original);
                throw;
            }
        }
    }

    private sealed class TimedGlSession(IGlPlatformSurfaceRenderingSession source, int? output)
        : IGlPlatformSurfaceRenderingSession
    {
        public IGlContext Context => source.Context;
        public PixelSize Size => source.Size;
        public double Scaling => source.Scaling;
        public bool IsYFlipped => source.IsYFlipped;

        public void Dispose() => ReleaseSurface(source, output);
    }

    private sealed class TimedSession(IDirect3D11TextureRenderTargetRenderSession source, int? output)
        : IDirect3D11TextureRenderTargetRenderSession
    {
        public IntPtr D3D11Texture2D => source.D3D11Texture2D;
        public PixelSize Size => source.Size;
        public PixelPoint Offset => source.Offset;
        public double Scaling => source.Scaling;

        public void Dispose() => ReleaseSurface(source, output);
    }

    private static void ReleaseSurface(IDisposable source, int? output)
    {
        var start = Stopwatch.GetTimestamp();
        var completed = false;
        try
        {
            source.Dispose();
            completed = true;
        }
        finally
        {
            BenchmarkAvaloniaTiming.ObserveTargetSurface(start, Stopwatch.GetTimestamp(),
                BenchmarkAvaloniaClockPhase.TargetSurfaceRelease, output, completed);
        }
    }
}
