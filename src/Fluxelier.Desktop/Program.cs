using Avalonia;

namespace Fluxelier.Desktop;

internal static class Program
{
    internal static string ProductName { get; } = System.Reflection.Assembly.GetExecutingAssembly()
        .GetCustomAttributes(typeof(System.Reflection.AssemblyProductAttribute), false)
        .Cast<System.Reflection.AssemblyProductAttribute>().Single().Product;
    internal static string Version => System.Reflection.Assembly.GetExecutingAssembly()
        .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
        .Cast<System.Reflection.AssemblyInformationalVersionAttribute>().Single().InformationalVersion;
    internal static string? SmokeReport { get; private set; }
    internal static string? SmokeScope { get; private set; }
    private static Win32CompositionMode? SmokeCompositionBackend { get; set; }
    internal static PerformanceBenchmarkOptions? Benchmark { get; private set; }
    internal static PresentationBenchmarkOptions? PresentationBenchmark { get; private set; }
    internal static Fluxelier.Network.NodeStartupOptions? NodeOptions { get; private set; }
    internal static string? StartupError { get; private set; }
    [STAThread]
    public static void Main(string[] args)
    {
        if (args.FirstOrDefault() == VirtualCameraRegistration.SetupCommand)
        {
            Environment.ExitCode = VirtualCameraRegistration.Setup(args);
            return;
        }
        if (UnattendedSupervisor.ShouldWatch(args))
        {
            Environment.ExitCode = UnattendedSupervisor.Run();
            return;
        }
        if (args.Length == 2 && args[0] == "--system-info")
        {
            File.WriteAllText(Path.GetFullPath(args[1]), SystemInfoReport.Capture().ToJson());
            return;
        }
        if (args.Length == 3 && args[0] == "--youtube-smoke") { Environment.ExitCode = YoutubeSmokeCommand.RunAsync(args[1],args[2]).GetAwaiter().GetResult(); return; }
        if (args.FirstOrDefault() == "--performance-benchmark")
        {
            if (!PerformanceBenchmarkOptions.TryParse(args, out var benchmark))
            {
                Console.Error.WriteLine("Usage: Fluxelier --performance-benchmark <report.json> <fixture.mp4> <sample-seconds, 3–60> [--local-uploads] [--eight-layers] [--trace-handoffs] [--independent-canvases] [--independent-snapshots] [--inline-staging] [--eager-presentation] [--queued-production] [--poll-gpu-fences|--registered-fence-wait] [--snapshot-output|--commit-output|--animation-only-output] [--immediate-handoff|--standard-handoff] [--native-animation-clock] [--native-dxgi-clock] [--keyed-texture-output] [--legacy-output-scheduling] [--legacy-gl-submission] [--legacy-fence-handoff] [--legacy-avalonia-render] [--legacy-dxgi-pacing] [--legacy-dxgi-texture-pacing] [--preview=full|adaptive] [--backend=dxgi|winui|dcomp]");
                Environment.ExitCode = 2;
                return;
            }
            Benchmark = benchmark;
            if (benchmark!.TraceHandoffs)
                AppContext.SetSwitch("Avalonia.Diagnostics.Diagnostic.IsEnabled", true);
        }
        else if (args.FirstOrDefault() == "--presentation-benchmark")
        {
            if (!PresentationBenchmarkOptions.TryParse(args, out var benchmark))
            {
                Console.Error.WriteLine("Usage: Fluxelier --presentation-benchmark <report.json> <fixture.mp4>");
                Environment.ExitCode = 2;
                return;
            }
            PresentationBenchmark = benchmark;
        }
        else if (args.FirstOrDefault() == "--smoke-test")
        {
            var backend = args.Length == 4 ? PerformanceBenchmarkOptions.ParseCompositionBackend(args[3]) : null;
            if (args.Length is < 2 or > 4 || args.Length >= 3 && args[2] is not ("column-review" or "group-folding" or "blank-clip" or "motion-gallery" or "collect-folder" or "copy-plan" or "cue-review" or "stage-gallery" or "visual-looks" or "generator-gallery" or "generator-compare" or "solo-status" or "effect-browser" or "stage-effects" or "recovery-options" or "video-decoding" or "matrix-overview" or "matrix-drag" or "effect-blends" or "slice-routing" or "profile-presets" or "group-routing" or "mattes" or "cue-pads" or "column-protection" or "layer-groups" or "autopilot-passes" or "animated-png" or "clip-pause" or "shortcuts" or "placements" or "workspaces" or "readiness" or "media-browser" or "generators" or "hap-videos" or "compact-layout" or "live-operation" or "curved-mapping" or "unattended" or "clip-tempo" or "live-cues" or "show-controls" or "live-inputs" or "creative-tools" or "retro-effects" or "retro-palette" or "rendering" or "texture-uploads" or "spout-depth" or "show-rehearsal" or "midi-mappings" or "clip-excerpts" or "video-proxies" or "mask-color" or "displacement" or "look-morph" or "recording" or "source-detail" or "node-patches" or "node-media-time" or "nodes" or "presentation" or "virtual-camera" or "virtual-camera-windows") ||
                args.Length == 4 && backend is null)
            {
                Console.Error.WriteLine("Usage: Fluxelier --smoke-test <report.json> [column-review|group-folding|blank-clip|motion-gallery|collect-folder|copy-plan|cue-review|stage-gallery|visual-looks|generator-gallery|generator-compare|solo-status|effect-browser|stage-effects|recovery-options|video-decoding|matrix-overview|matrix-drag|effect-blends|slice-routing|profile-presets|group-routing|mattes|cue-pads|column-protection|layer-groups|autopilot-passes|animated-png|clip-pause|shortcuts|placements|workspaces|readiness|media-browser|generators|hap-videos|compact-layout|live-operation|curved-mapping|unattended|clip-tempo|live-cues|show-controls|live-inputs|creative-tools|retro-effects|retro-palette|rendering|texture-uploads|spout-depth|show-rehearsal|midi-mappings|clip-excerpts|video-proxies|mask-color|displacement|look-morph|recording|source-detail|node-patches|node-media-time|nodes|presentation|virtual-camera|virtual-camera-windows [--backend=dxgi|winui|dcomp]]");
                Environment.ExitCode = 2;
                return;
            }
            SmokeReport = Path.GetFullPath(args[1]);
            SmokeScope = args.Length >= 3 ? args[2] : null;
            SmokeCompositionBackend = backend;
        }
        else try { NodeOptions = Fluxelier.Network.NodeStartupOptions.Parse(args); }
        catch (ArgumentException error) { StartupError = error.Message; Environment.ExitCode = 2; }
        AppDomain.CurrentDomain.UnhandledException += (_, e) => AppLog.Write("Unhandled: " + e.ExceptionObject);
        AppLog.Write($"{ProductName} {Version} starting");
        var builder = BuildAvaloniaApp();
        AppLog.Write("AppBuilder configured");
        builder.StartWithClassicDesktopLifetime(args);
    }
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect()
        .With(new Win32PlatformOptions
        {
            RenderingMode = [Win32RenderingMode.AngleEgl, Win32RenderingMode.Wgl],
            CompositionMode = GetCompositionModes()
        }).WithBenchmarkNativeSurfaceTiming(Benchmark?.TraceHandoffs == true && OperatingSystem.IsWindows())
        .AfterPlatformServicesSetup(_ =>
        {
            if (!OperatingSystem.IsWindows()) return;
            var preferPulse = Benchmark?.NativeDxgiClock != true &&
                !string.Equals(Environment.GetEnvironmentVariable("VIDEOMIXER_DXGI_CLOCK")?.Trim(), "native", StringComparison.OrdinalIgnoreCase);
            Rendering.DxgiRenderPass.TryInstall(Benchmark?.TraceHandoffs == true, preferPulse);
        })
        .LogToTrace();

    private static IReadOnlyList<Win32CompositionMode> GetCompositionModes()
    {
        if ((Benchmark?.CompositionBackend ?? SmokeCompositionBackend) is { } exact) return [exact];
        // Prefer the persistent swapchain for opaque VJ output windows. Avalonia tries
        // the composition backends below when the DXGI path is unavailable.
        Win32CompositionMode[] compatible = [Win32CompositionMode.LowLatencyDxgiSwapChain, Win32CompositionMode.DirectComposition,
            Win32CompositionMode.WinUIComposition, Win32CompositionMode.RedirectionSurface];
        var preference = Environment.GetEnvironmentVariable("VIDEOMIXER_COMPOSITION_BACKEND")?.Trim().ToLowerInvariant();
        var preferred = PerformanceBenchmarkOptions.ParseCompositionBackend("--backend=" + preference);
        return preferred is { } mode ? [mode, .. compatible.Where(candidate => candidate != mode)] : compatible;
    }
}
