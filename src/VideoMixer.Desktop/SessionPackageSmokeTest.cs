using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using VideoMixer.Core;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifySessionPackages(Dictionary<string, object> checks, string directory)
    {
        void Check(bool ok, string name) { if (!ok) throw new IOException("Session package UI test failed: " + name); checks[name] = true; }
        static async Task Wait(Func<bool> condition)
        { for (var i = 0; i < 100 && !condition(); i++) await Task.Delay(30); if (!condition()) throw new IOException("Package UI condition timed out."); }
        async Task Answer(string label)
        {
            await Wait(() => OwnedWindows.Any(w => w.Title == "Unsaved changes"));
            var dialog = OwnedWindows.Single(w => w.Title == "Unsaved changes");
            dialog.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        var root = Path.Combine(directory, "package-smoke-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        var originals = Path.Combine(root, "originals"); Directory.CreateDirectory(originals);
        foreach (var file in new[] { "demo-video.mp4", "demo-image.png", "demo-animation.gif" }) File.Copy(Path.Combine(directory, file), Path.Combine(originals, file));
        await File.WriteAllTextAsync(Path.Combine(originals, "own.frag"), "// Original MIT fixture\nvoid mainImage(out vec4 c,in vec2 p){c=vec4(p/iResolution.xy,0.7,1.0);}");
        await File.WriteAllBytesAsync(Path.Combine(originals, "own.vmshader"), new ShaderAsset(1,
            "void mainImage(out vec4 c,in vec2 p){c=texture(iChannel0,p/iResolution.xy);}",
            [new(0, 1, 1, [119, 231, 187, 255], true, true, false, "own.png", "Original MIT fixture")]).Serialize());
        File.Copy(Path.Combine(originals, "demo-image.png"), Path.Combine(originals, "unplaced.png"));
        var seed = new MixerEngine(); seed.SeedDemo(); seed.StopAll();
        var paths = new[] { "demo-video.mp4", "demo-image.png", "demo-animation.gif", "own.frag", "own.vmshader", "unplaced.png" }.Select(f => Path.Combine(originals, f)).ToArray();
        var ids = seed.AddResources(paths.Select(MediaImport.FromFile)).ResourceIds;
        seed.PlaceResources(ids.Take(5), seed.Project.Layers[1].Id, 0);
        _engine.Load(seed.Project); var layer = _engine.Project.Layers[1];
        _engine.Execute(new(ControlAction.LaunchClip, layer.Id, 0));
        await Wait(() => (_media.FrameFor(layer.Id)?.Version ?? 0) > 0);
        _engine.Execute(new(ControlAction.PauseLayer, layer.Id)); await Task.Delay(100);
        var project = _engine.Project; var active = layer.ActiveClip; var frame = _media.FrameFor(layer.Id); var history = _engine.UndoCount;
        _projectPath = Path.Combine(root, "current.mix.json"); var projectPath = _projectPath;
        var package = Path.Combine(root, "portable.mixpack");
        Check(await ExportPackageTo(package), "Package export completes through the desktop media job");
        Check(ReferenceEquals(project, _engine.Project) && ReferenceEquals(active, layer.ActiveClip) && ReferenceEquals(frame, _media.FrameFor(layer.Id)) && layer.Paused,
            "Package export preserves active paused playback and decoder frame");
        Check(_dirty && _projectPath == projectPath && _engine.UndoCount == history, "Package export preserves dirty state save path and history");
        Check(!_importing && !_cancelImport.IsVisible, "Package export clears busy and cancellation controls");
        var cache = Path.Combine(root, "cache");
        var opening = OpenSessionPath(package, cache); await Answer("Cancel");
        Check(!await opening && ReferenceEquals(project, _engine.Project) && ReferenceEquals(frame, _media.FrameFor(layer.Id)),
            "Cancelling package replacement retains the current session and playback");
        _engine.StopAll();
        foreach (var path in paths) await MediaCacheFilesForSmoke(path);
        opening = OpenSessionPath(package, cache); await Answer("Discard");
        Check(await opening && _engine.Project.Layers.All(l => l.ActiveClip is null), "Opening a package commits on the UI owner with every clip stopped");
        Check(!_dirty && _projectPath is null && !_fileDialogOpen && !_confirmingClose, "Package opening releases dialogs and keeps extracted sessions immutable");
        Check(_engine.Project.Resources.Count == 14 && _engine.Project.Resources.Where(r => r.Kind != SourceKind.Generator).All(r => File.Exists(r.Source)),
            "Package includes unplaced library entries and works without original files");
        layer = _engine.Project.Layers[1];
        for (var slot = 0; slot < 5; slot++)
        {
            _engine.Execute(new(ControlAction.LaunchClip, layer.Id, slot));
            if (layer.ActiveClip!.Kind != SourceKind.Shader) await Wait(() => (_media.FrameFor(layer.Id)?.Version ?? 0) > 0);
            Check(_media.ErrorFor(layer.Id) is null && await _preview.ProbeBrightnessAsync() > 1 && await _outputSurface!.ProbeBrightnessAsync() > 1,
                "Packaged media renders on preview and output: " + Path.GetExtension(paths[slot]));
        }
        Check((await _preview.CaptureThumbnailAsync(layer.ActiveClip!, default)) is not null, "Packaged shader texture produces a tile preview");
        using (var image = new RenderTargetBitmap(new PixelSize((int)Bounds.Width, (int)Bounds.Height), new Vector(96, 96)))
        { image.Render(this); image.Save(Path.Combine(directory, "session-package.png"), PngBitmapEncoderOptions.Default); }
        checks["Package screenshot"] = "session-package.png";
        _engine.StopAll();
    }

    private static async Task MediaCacheFilesForSmoke(string path)
    {
        // Only files copied/generated by this smoke operation, never user media.
        for (var attempt = 0; ; attempt++)
        {
            try { File.Delete(path); return; }
            catch (IOException) when (attempt < 5) { await Task.Delay(100); }
        }
    }
}
