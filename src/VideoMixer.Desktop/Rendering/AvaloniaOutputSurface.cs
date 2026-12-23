using Avalonia;
using Avalonia.Controls;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Rendering.Composition;
using Avalonia.VisualTree;
using VideoMixer.Core;

namespace VideoMixer.Desktop.Rendering;

public sealed partial class MixerSurface
{
    private OpenGlControlBase? _standardOutput;
    private ReadyAvaloniaOutput? _readyOutput;
    private GlVersion _renderVersion;
    private bool _attached, _preferReadyOutput;
    internal bool UseReadyVjHandoff { get; init; }
    internal bool PreferDirectOutput { get; init; }
    internal bool UseKeyedTextureOutput { get; init; }
    internal bool UseLegacyGlSubmission { get; init; }
    internal bool UseLegacyFenceHandoff { get; init; }
    internal bool UseLegacyAvaloniaRender { get; init; }
    internal Func<ulong, ulong>? ReadyVjFenceForTest { get; init; }
    internal Func<ulong, ulong>? ReadyVjReaderFenceForTest { get; init; }
    internal bool ReadyVjHandoffActive => _readyOutput is { Active: true };
    internal bool ReadyVjDirectOutput => _readyOutput?.IsDirect == true;
    internal string ReadyVjDirectTextureTransport => _readyOutput?.DirectTextureTransport ?? "none";
    internal long ReadyVjDirectDraws => _readyOutput?.DirectDraws ?? 0;
    internal string? ReadyVjDirectFallback { get; private set; }
    internal string? ReadyVjFenceTransportFallback { get; private set; }
    internal string? ReadyVjWindowCompositor { get; private set; }
    internal bool UseNativeAnimationClock { get; init; }
    private long _readyVjAnimationParks;
    internal long ReadyVjAnimationParks => Interlocked.Read(ref _readyVjAnimationParks);
    internal long ReadyVjAnimationWakes { get; private set; }
    internal long ReadyVjExports { get; private set; }
    internal long ReadyVjNoBuffer { get; private set; }
    internal long ReadyVjSuperseded { get; private set; }
    internal long ReadyVjImageReuses { get; private set; }
    internal long ReadyVjSkippedProduction { get; private set; }
    internal long ReadyVjMirroredPublications { get; private set; }
    internal long ReadyVjGpuWaits { get; private set; }
    internal long ReadyVjDirectSlotWaits { get; private set; }
    internal int ReadyVjPeakSlots { get; private set; }
    internal long ReadyVjGpuWakeups { get; private set; }
    internal string? ReadyVjFallback { get; private set; }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        RefreshOutputHandoff();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _attached = false;
        ResetPreviewPacing();
        CancelQueuedPresentationFrame();
        ResetVjOutputFrameScheduling();
        ReleaseOutputHosts();
        base.OnDetachedFromVisualTree(e);
    }

    internal void RefreshOutputHandoff()
    {
        if (!_attached) return;
        var preferReady = OperatingSystem.IsWindows() && UseReadyVjHandoff && engine.Project.Mode == SetMode.Vj &&
            (OutputOverride ?? engine.Project.Outputs).Enabled;
        if (preferReady == _preferReadyOutput && (_readyOutput is not null || _standardOutput is not null)) return;
        ReleaseOutputHosts();
        _preferReadyOutput = preferReady;
        if (preferReady && ElementComposition.GetElementVisual(this)?.Compositor is { } compositor)
        {
            ReadyVjFallback = null;
            _readyOutput = new(this, compositor);
            _readyOutput.Start();
        }
        else StartStandardOutput();
    }

    private void StartStandardOutput()
    {
        _standardOutput = new StandardMixerOutput(this);
        Child = _standardOutput;
    }

    private void ReleaseOutputHosts()
    {
        var ready = _readyOutput;
        _readyOutput = null;
        ready?.Dispose();
        _standardOutput = null;
        Child = null;
    }

    public void RequestNextFrameRendering()
    {
        if (_readyOutput is { } ready) ready.Request();
        else _standardOutput?.RequestNextFrameRendering();
    }

    private void UseStandardOutput(ReadyAvaloniaOutput ready, Exception error)
    {
        if (!ReferenceEquals(_readyOutput, ready)) return;
        ReadyVjFallback = error.Message;
        AppLog.Write("Avalonia output: using the standard OpenGL handoff. " + error.Message);
        ReleaseOutputHosts();
        StartStandardOutput();
    }

    private void UseAlternateDirectOutput(ReadyAvaloniaOutput ready, Exception error)
    {
        if (!ReferenceEquals(_readyOutput, ready)) return;
        if (ready.UsesReaderFence)
        {
            ReadyVjFenceTransportFallback = error.Message;
            AppLog.Write("Avalonia output: using keyed-mutex direct textures. " + error.Message);
        }
        else
        {
            ReadyVjDirectFallback = error.Message;
            AppLog.Write("Avalonia output: using GPU snapshots. " + error.Message);
        }
        ReleaseOutputHosts();
        RefreshOutputHandoff();
    }

    private readonly record struct OutputFrameScope(MixerProject Project, OutputConfiguration Configuration, Guid? Profile,
        OutputTestPattern Pattern, bool Blackout);

    private OutputFrameScope ReadOutputFrameScope() => new(engine.Project, OutputOverride ?? engine.Project.Outputs,
        OutputProfileId, TestPattern, engine.Project.Blackout);

    private sealed class StandardMixerOutput(MixerSurface owner) : OpenGlControlBase
    {
        protected override void OnOpenGlInit(GlInterface gl)
        {
            owner._renderVersion = GlVersion;
            owner.OnOpenGlInit(gl);
        }

        protected override void OnOpenGlRender(GlInterface gl, int fb) => owner.OnOpenGlRender(gl, fb);
        protected override void OnOpenGlDeinit(GlInterface gl) => owner.OnOpenGlDeinit(gl);
        protected override void OnOpenGlLost() => owner.OnOpenGlLost();
    }
}
