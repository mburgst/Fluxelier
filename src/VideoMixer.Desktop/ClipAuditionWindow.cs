using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Threading;
using VideoMixer.Core;
using VideoMixer.Desktop.Rendering;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

internal sealed class ClipAuditionWindow : Window
{
    private readonly ClipAudition _snapshot;
    internal MixerEngine Engine { get; }
    internal MediaPool Media { get; } = new();
    internal MixerSurface Surface { get; }
    private readonly LayerState _layer;
    private readonly DispatcherTimer _timer=new() { Interval=TimeSpan.FromMilliseconds(100) };
    private readonly TextBlock _status=Ui.Help("");
    internal Button PlayButton { get; }
    internal Button RestartButton { get; }
    internal Button LaunchButton { get; }
    internal CheckBox EffectsButton { get; } = new() { Content="Include saved effects",IsChecked=true,MinHeight=40 };
    internal Task Cleanup { get; private set; } = Task.CompletedTask;
    private bool _closed;
    private readonly bool _clipEffects,_layerEffects,_masterEffects;

    public ClipAuditionWindow(ClipAudition snapshot)
    {
        _snapshot=snapshot; Engine=snapshot.CreateEngine(); _layer=Engine.Project.Layers[0];
        _clipEffects=_layer.Clips[0]!.EffectsEnabled; _layerEffects=_layer.EffectsEnabled; _masterEffects=Engine.Project.MasterEffectsEnabled;
        Surface=new(Engine,Media,Stopwatch.StartNew()) { RenderPixelLimit = 640 * 360 };
        Title="Preview · "+snapshot.Name; Width=720; Height=650; MinWidth=540; MinHeight=640;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        PlayButton=Ui.Button("Pause",TogglePlayback);
        RestartButton=Ui.Button("Restart preview",Restart);
        LaunchButton=Ui.Button("Go live",() => { snapshot.Launch(); Refresh(); },"primary");
        LaunchButton.IsVisible=snapshot.CanLaunch; EffectsButton.IsVisible=snapshot.CanLaunch;
        var close=Ui.Button("Close preview",Close);
        foreach(var button in new[] { PlayButton,RestartButton,LaunchButton,close }) {
            button.MinHeight=42; button.HorizontalAlignment=HorizontalAlignment.Stretch; button.HorizontalContentAlignment=HorizontalAlignment.Center;
        }
        EffectsButton.IsCheckedChanged+=(_,_) => {
            var enabled=EffectsButton.IsChecked==true;
            _layer.Clips[0]!.EffectsEnabled=enabled && _clipEffects; _layer.EffectsEnabled=enabled && _layerEffects;
            Engine.Project.MasterEffectsEnabled=enabled && _masterEffects;
        };
        ToolTip.SetTip(EffectsButton,"Clip, layer and master effects captured when opened. Reopen Preview to refresh the look.");
        var surface=new Border { Background=Ui.Brush("#000000"),CornerRadius=new CornerRadius(8),ClipToBounds=true,Child=Surface,MinHeight=180 };
        var header=Ui.Stack(Ui.Text(snapshot.CanLaunch ? "CLIP PREVIEW" : "SOURCE PREVIEW",11,StudioColors.Accent,true),Ui.Text(snapshot.Name,23,bold:true),
            Ui.Help(snapshot.LayerName+" · "+snapshot.Kind+(ClipPlayback.Supports(snapshot.Kind) ? " · "+snapshot.Playback.ModeLabel+" · "+snapshot.Playback.RangeLabel : "")));
        var footer=Ui.Stack(Ui.Columns("*,*",PlayButton,RestartButton),EffectsButton,_status,
            Ui.Help(_layer.Clips[0]!.Framing is null ? "Source on black · no live blending or faders · 360p media" :
                "Original-size source on black · saved scale and position"),
            Ui.Help(snapshot.CanLaunch ? "Go live restarts the original clip at In, using the session launch grid." : "Source preview only. Use Insert selected in the library to place this source; playback stays unchanged."),
            snapshot.CanLaunch ? Ui.Columns("*,*",close,LaunchButton) : close);
        var grid=new Grid { RowDefinitions=new("Auto,*,Auto"),RowSpacing=14,Margin=new Thickness(20) };
        Ui.Place(grid,header,0); Ui.Place(grid,surface,0,1);
        Ui.Place(grid,new ScrollViewer { Content=footer,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled },0,2);
        Content=grid;
        Engine.Changed+=OnChanged; _timer.Tick+=(_,_) => { Media.CompletePlayback(Engine); Refresh(); };
        Opened+=(_,_) => { Restart(); _timer.Start(); };
        Closed+=(_,_) => { _closed=true; _timer.Stop(); Engine.Changed-=OnChanged; Engine.StopAll(); Cleanup=CleanupAsync(); };
    }
    private async Task CleanupAsync()
    {
        try { await Media.DisposeAsync(); }
        catch(Exception error) { AppLog.Write("Preview cleanup: "+error.Message); }
    }
    private void OnChanged(ChangeKind kind) { Media.Synchronize(Engine.Project); Refresh(); }
    private void Restart() { if(!_closed) Engine.Execute(new(ControlAction.LaunchClip,_layer.Id)); }
    private void TogglePlayback()
    {
        if (_layer.ActiveClip is null || Media.Ended(_layer.Id)) Restart();
        else Engine.Execute(new(ControlAction.PauseLayer,_layer.Id));
    }
    private void Refresh()
    {
        if (_closed) return;
        var error=Surface.RenderError ?? Media.ErrorFor(_layer.Id);
        if (_snapshot.Kind is SourceKind.Video or SourceKind.Gif or SourceKind.Image && Media.FfmpegPath is null) error="FFmpeg is not configured. Install it explicitly to preview media.";
        var ended=_layer.ActiveClip is null || Media.Ended(_layer.Id);
        PlayButton.Content=ended ? "Play again" : _layer.Paused ? "Resume" : "Pause";
        LaunchButton.IsEnabled=_snapshot.CanLaunch && _snapshot.IsCurrent;
        _status.Text=error ?? (!_snapshot.IsCurrent ? "Original clip or source changed. Reopen Preview to use the current source." :
            ended ? "Preview ended" : _layer.Paused ? "Preview paused · beat effects continue" : $"Preview playing · independent tempo · {Engine.Transport.Bpm:0.#} BPM");
    }
}
