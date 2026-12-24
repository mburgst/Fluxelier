using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private static ClipPlaybackWindow OpenPlaybackEditor() =>
        Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop
            ? desktop.Windows.OfType<ClipPlaybackWindow>().Single()
            : throw new InvalidOperationException("The playback editor needs the desktop lifetime.");

    private static async Task CreateClipRangeFixture(string executable, string path)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (var argument in new[] { "-hide_banner", "-loglevel", "error", "-nostdin", "-f", "lavfi", "-i",
            "color=red:s=96x54:r=30:d=1[r];color=lime:s=96x54:r=30:d=1[g];color=blue:s=96x54:r=30:d=1[b];[r][g][b]concat=n=3:v=1:a=0",
            "-c:v", "ffv1", "-y", path }) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException("Could not start FFmpeg for the clip range fixture.");
        var errors = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            await process.WaitForExitAsync();
            await errors;
            throw new TimeoutException("FFmpeg did not finish writing the clip range fixture.");
        }
        var diagnostics = await errors;
        if (process.ExitCode != 0) throw new IOException("Could not generate the clip range fixture: " + diagnostics);
    }

    private async Task VerifyClipPlayback(Dictionary<string,object> checks,string directory)
    {
        void Check(bool ok,string name) { if (!ok) throw new IOException("Clip playback test failed: "+name); checks[name] = true; }
        async Task Wait(Func<bool> ready)
        { for (var i=0;i<200&&!ready();i++) await Task.Delay(20); Check(ready(),"Clip playback awaited state "+checks.Count); }
        async Task Color(int channel,string name)
        {
            foreach (var (surface,label) in new[] { (_preview,"preview"),(_outputSurface!,"output") })
            {
                var p = await surface.ProbeAsync(); var rgb = new[] { p.Red,p.Green,p.Blue };
                Check(rgb[channel]>240 && rgb[(channel+1)%3]<10 && surface.RenderError is null,name+" · "+label);
            }
        }
        async Task Capture(Window window,string filename)
        {
            await Task.Delay(100);
            using var image = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width,(int)window.Bounds.Height),new Vector(96,96));
            image.Render(window); image.Save(Path.Combine(directory,filename),PngBitmapEncoderOptions.Default);
        }
        var path = Path.Combine(directory,"clip-ranges.mkv");
        await CreateClipRangeFixture(_media.FfmpegPath!, path);
        Check(true, "Generated original segment fixture");
        var fixture = new MixerEngine(); fixture.StopAll(); var fixtureLayer = fixture.Project.Layers[0];
        fixture.SetClip(fixtureLayer.Id,0,new() { Name = "Green excerpt",Kind = SourceKind.Video,Source = path,Playback = new(1,2,ClipPlayMode.OnceHold) });
        fixture.SetClip(fixtureLayer.Id,1,new() { Name = "Blue excerpt",Kind = SourceKind.Video,Source = path,Playback = new(2,3,ClipPlayMode.OnceHold) });
        _engine.Load(fixture.Project); var layer = _engine.Project.Layers[0];
        Select(layer.Id,0,true); await Wait(() => _media.Ended(layer.Id));
        await Color(1,"One-shot holds only the green excerpt");
        await Wait(() => _clipState.Text!.StartsWith("ENDED") && !_pause.IsEnabled);
        Select(layer.Id,1,true); await Wait(() => _media.Ended(layer.Id)); await Color(2,"Same resource plays its independent blue excerpt");
        Check(layer.Clips[0]!.ResourceId==layer.Clips[1]!.ResourceId,"Two excerpts share one media resource");
        RefreshVisibleThumbnails(); await Wait(() => _thumbnails.Get(layer.Clips[0]!.Id) is not null && _thumbnails.Get(layer.Clips[1]!.Id) is not null);
        Check(!ReferenceEquals(_thumbnails.Get(layer.Clips[0]!.Id),_thumbnails.Get(layer.Clips[1]!.Id)),"Different ranges have separate cached posters");
        var history = _engine.UndoCount;
        var cancelEdit = EditClipPlayback();
        var cancelled = OpenPlaybackEditor();
        cancelled.InPoint.Text = "0"; cancelled.Close(); await cancelEdit;
        Check(layer.Clips[1]!.Playback.InSeconds==2 && _engine.UndoCount==history,"Closing range editor discards uncommitted values");
        var edit = EditClipPlayback();
        var dialog = OpenPlaybackEditor();
        await Wait(() => dialog.ApplyButton.IsEnabled);
        dialog.InPoint.Text = "00:00:02.000"; dialog.ToEnd.IsChecked = false; dialog.OutPoint.Text = "00:00:01.000";
        dialog.ApplyButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(dialog.IsVisible && layer.Clips[1]!.Playback.InSeconds==2,"Invalid range stays in editor without modifying clip");
        dialog.OutPoint.Text = "00:00:09.000"; dialog.ApplyButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(dialog.IsVisible && dialog.Message.Text!.Contains("duration"),"Editor rejects Out beyond probed source duration");
        dialog.InPoint.Text = "00:00:01.100"; dialog.OutPoint.Text = "00:00:01.400"; dialog.Mode.SelectedIndex=0;
        await Capture(dialog,"clip-playback-editor.png");
        var before = _media.FrameFor(layer.Id)!;
        var beforeVersion = before.Version;
        dialog.ApplyButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await edit;
        await Wait(() => before.Version>=beforeVersion+15); Check(ReferenceEquals(before,_media.FrameFor(layer.Id)),"Applying clip range retains decoder frame identity");
        Check(layer.Clips[0]!.Playback==new ClipPlayback(1,2,ClipPlayMode.OnceHold) && _dirty,"Clip editor saves only its placement and marks session dirty");
        await Color(1,"Edited range loops green");
        _engine.Execute(new(ControlAction.PauseLayer,layer.Id)); await Task.Delay(80);
        var version=before.Version; await Task.Delay(80); Check(before.Version==version,"Pause freezes a trimmed loop");
        _engine.Undo(); await Wait(() => before.Version>version); await Color(2,"Range Undo restores blue while paused");
        Check(layer.Paused && ReferenceEquals(before,_media.FrameFor(layer.Id)),"Range Undo keeps pause and frame identity");
        _engine.SetClipPlayback(layer.Id,layer.ActiveClip!.Id,new(1,1.2,ClipPlayMode.OnceClear));
        _engine.Execute(new(ControlAction.LaunchClip,layer.Id,1)); _dirty=false;
        await Wait(() => layer.ActiveClip is null); Check(!_dirty,"Natural one-shot clear does not dirty the session");
        Check(await _preview.ProbeBrightnessAsync()<1 && await _outputSurface!.ProbeBrightnessAsync()<1,"One-shot clears both GPU surfaces");
        _engine.Undo(); Check(layer.ActiveClip is null && _media.FrameFor(layer.Id) is null,"Undo after one-shot end does not resurrect playback");
        Select(layer.Id,0,true); await Wait(() => _media.Ended(layer.Id));
        Width=1460; Height=930; await Capture(this,"clip-playback-inspector.png");
        checks["Clip range editor screenshot"]="clip-playback-editor.png";
        checks["Clip range inspector screenshot"]="clip-playback-inspector.png";
    }
}
