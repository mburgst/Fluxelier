using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyThumbnails(Dictionary<string,object> checks, string directory)
    {
        void Check(bool result, string name) { if (!result) throw new IOException("Thumbnail test failed: "+name); checks[name] = true; }
        var demoPath = DemoLibrary.FindDirectory() ?? throw new IOException("Generate demos before running the GPU test.");
        var project = DemoLibrary.CreateStarterProject(demoPath);
        var demoClips = project.Layers.SelectMany(l => l.Clips).OfType<ClipDefinition>().Where(c => c.Kind != SourceKind.Generator).ToArray();
        Check(demoClips.Length == 24 && demoClips.Select(c => c.Kind).Distinct().Count() == 4,"Twenty-four original demo media files available");
        _selectedLayer = project.Layers[0].Id; _selectedSlot = 0; _engine.Load(project);
        async Task WaitForPosters()
        {
            for (var i = 0; i < 250; i++)
            {
                var visible = _engine.Project.Layers.SelectMany(l => l.Clips.Skip(BankOffset).Take(8)).OfType<ClipDefinition>();
                if (visible.All(c => _thumbnails.Get(c.Id) is not null)) return;
                await Task.Delay(40);
            }
            var errors = _engine.Project.Layers.SelectMany(l => l.Clips).OfType<ClipDefinition>()
                .Select(c => _thumbnails.ErrorFor(c.Id)).Where(e => e is not null);
            throw new IOException("Thumbnail timeout: "+string.Join("; ",errors));
        }
        await WaitForPosters();
        Check(new[] { SourceKind.Video,SourceKind.Gif,SourceKind.Image }.All(kind => _thumbnails.Get(demoClips.First(c => c.Kind == kind).Id) is not null),
            "Video GIF and image tiles have posters");
        Check(_engine.Project.Layers[0].Clips.OfType<ClipDefinition>().Count(c => _thumbnails.Get(c.Id) is not null) == 8,"All eight generator thumbnails render");
        Check(demoClips.Where(c => c.Kind == SourceKind.Shader).All(c => _thumbnails.Get(c.Id) is not null),"Local shader tile previews render");
        Check(demoClips.Where(c => c.Kind == SourceKind.Image).All(c => _thumbnails.Get(c.Id) is not null),"PNG JPEG BMP and WebP demo posters render");
        var transparent = await _preview.CaptureThumbnailAsync(demoClips.Last(),CancellationToken.None);
        Check(transparent.Rgba.Where((_,i) => i%4 == 3).Any(a => a < 10),"Shader thumbnail preserves transparency");
        var shaderLayer = _engine.Project.Layers[3]; var moved = shaderLayer.Clips[0]!;
        _engine.MoveClips(shaderLayer.Id,[moved.Id],shaderLayer.Id,9); _engine.SetSlotBank(1); await WaitForPosters();
        Check(_thumbnails.Get(moved.Id) is not null,"Moved demo shader preview follows its bank");
        _engine.MoveClips(shaderLayer.Id,[moved.Id],shaderLayer.Id,0);
        _engine.SetSlotBank(0); await WaitForPosters();
        await VerifyPosterCacheRefresh(directory,Check);
        Check(_thumbnails.CachedCount <= 128,"Thumbnail cache stays bounded");
        Check(_preview.RenderError is null,"Poster generation leaves live output healthy");
        foreach (var name in new[] { "Woven waves","Radar sweep","Diamond bloom","Cyan blueprint","Petal glass" })
        {
            var clip = demoClips.Single(c => c.Name == name); var owner = _engine.Project.Layers.Single(l => l.Clips.Contains(clip));
            _engine.StopAll();
            var blankPreview = await _preview.ProbeAsync(); var blankOutput = await _outputSurface!.ProbeAsync();
            _engine.Execute(new(ControlAction.LaunchClip,owner.Id,owner.Clips.IndexOf(clip)));
            for (var i = 0; i < 150 && (_media.FrameFor(owner.Id)?.Version ?? 0) == 0; i++) await Task.Delay(30);
            Check((_media.FrameFor(owner.Id)?.Version ?? 0) > 0 && _media.ErrorFor(owner.Id) is null &&
                (await _preview.ProbeAsync()).Fingerprint != blankPreview.Fingerprint && (await _outputSurface.ProbeAsync()).Fingerprint != blankOutput.Fingerprint,
                "New demo plays on both outputs: "+name);
        }
        _engine.StopAll(); _engine.Execute(new(ControlAction.LaunchClip,_engine.Project.Layers[0].Id));
        // Save the UI itself (the native GPU preview area may be blank in this control render).
        await Task.Delay(150);
        using var screenshot = new RenderTargetBitmap(new PixelSize((int)Bounds.Width,(int)Bounds.Height),new Vector(96,96));
        screenshot.Render(this);
        screenshot.Save(Path.Combine(directory,"matrix-preview.png"), PngBitmapEncoderOptions.Default);
        checks["Matrix screenshot"] = "matrix-preview.png";
    }

    private async Task VerifyPosterCacheRefresh(string directory, Action<bool,string> check)
    {
        var path = Path.Combine(directory,"poster-revision.png");
        File.Copy(Path.Combine(directory,"demo-image.png"),path,overwrite:true);
        var first = MediaImport.FromFile(path);
        var second = MixerEngine.CopyClip(first);
        using var cache = new ThumbnailCache(_preview,_media.FfmpegPath);
        async Task<Bitmap?> Poster()
        {
            for (var i = 0; i < 200 && cache.Get(first.Id) is null; i++) await Task.Delay(20);
            return cache.Get(first.Id);
        }

        cache.SetVisible([first,second]);
        var original = await Poster();
        check(original is not null && ReferenceEquals(original,cache.Get(second.Id)),"Repeated placements share their source poster");
        File.SetLastWriteTimeUtc(path,File.GetLastWriteTimeUtc(path).AddSeconds(5));
        cache.CheckFiles();
        for (var i = 0; i < 200 && ReferenceEquals(original,cache.Get(first.Id)); i++) await Task.Delay(20);
        var changed = await Poster();
        check(changed is not null && !ReferenceEquals(original,changed) && ReferenceEquals(changed,cache.Get(second.Id)),
            "The next background file check renews a shared poster");

        using var missingTools = new ThumbnailCache(_preview,null);
        var clips = new[] { "demo-image.png", "demo-video.mp4", "demo-animation.gif" }
            .Select(file => MediaImport.FromFile(Path.Combine(directory,file))).ToArray();
        var notifications = 0;
        missingTools.Changed += () => notifications++;
        missingTools.SetVisible(clips);
        for (var i = 0; i < 100 && clips.Any(clip => missingTools.ErrorFor(clip.Id) is null); i++) await Task.Delay(20);
        await Task.Delay(100);
        check(clips.All(clip => missingTools.ErrorFor(clip.Id) == "FFmpeg is missing.") && notifications is >= 1 and <= 3,
            "A burst of poster failures publishes one refresh for the batch and retains each error");
    }
}
