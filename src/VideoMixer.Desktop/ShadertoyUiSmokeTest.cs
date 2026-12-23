using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using VideoMixer.Core;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyShadertoy(Dictionary<string,object> checks,string directory)
    {
        void Check(bool ok,string name) { if (!ok) throw new IOException("Shadertoy UI test failed: "+name); checks[name] = true; }
        static void Click(Window window,string label) => window.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void Capture(Window window,string name)
        {
            using var image = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width,(int)window.Bounds.Height),new Vector(96,96));
            image.Render(window); image.Save(Path.Combine(directory,name),PngBitmapEncoderOptions.Default);
        }
        const string link = "https://www.shadertoy.com/view/Xx1234";
        // Original MIT fixture, not a downloaded third-party shader. Exercise every supported uniform.
        const string code = "void mainImage(out vec4 c, in vec2 p) { vec2 uv=p/iResolution.xy; c=vec4(tint(uv),0.4+0.3*sin(float(iFrame)*iTimeDelta+iTime+iFrameRate/60.0+iMouse.x),0.7); }";
        const string common = "// Original VideoMixer MIT fixture\nvec2 tint(vec2 uv) { return vec2(0.3)+0.5*uv; }";
        var seed = new MixerEngine(); seed.SeedDemo(); _engine.Load(seed.Project);
        var layer = _engine.Project.Layers[0]; var active = layer.ActiveClip!;
        _engine.Execute(new(ControlAction.PauseLayer,layer.Id));
        OpenLibrary(); var library = _libraryWindow!;
        Click(library,"Shadertoy…"); await Task.Delay(40);
        var dialog = library.OwnedWindows.OfType<ShadertoyImportWindow>().Single();
        Check(dialog.Mode.SelectedIndex == 0 && dialog.Source.IsEffectivelyVisible && dialog.Common.IsEffectivelyVisible && !dialog.Key.IsEffectivelyVisible,
            "Shadertoy opens with separate Image and Common fields and no API key requirement");
        var initialSize = dialog.Bounds.Size;
        dialog.Width = dialog.MinWidth; dialog.Height = dialog.MinHeight;
        dialog.Link.Text = "https://example.org/no"; Click(dialog,"Import shader");
        Check(dialog.IsVisible && !_importing,"Shadertoy dialog rejects unrelated URLs before starting a job");
        await Task.Delay(80);
        var form = dialog.Link.GetVisualAncestors().OfType<ScrollViewer>().Single();
        var import = dialog.GetVisualDescendants().OfType<Button>().Single(button => button.Content as string == "Import shader");
        var error = dialog.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Name == "ImportValidationMessage");
        var actionPosition = import.TranslatePoint(default,dialog);
        form.ScrollToEnd(); await Task.Delay(40);
        Check(Math.Abs(dialog.Bounds.Height - dialog.MinHeight) < 2 && form.Offset.Y > 0 && import.Bounds.Height >= 44 &&
            actionPosition == import.TranslatePoint(default,dialog) && error.IsEffectivelyVisible && !string.IsNullOrWhiteSpace(error.Text) &&
            error.TranslatePoint(default,dialog) is { } errorTop &&
            form.TranslatePoint(new Point(0,form.Bounds.Height),dialog) is { } formBottom && errorTop.Y >= formBottom.Y &&
            import.TranslatePoint(new Point(import.Bounds.Width,import.Bounds.Height),dialog) is { } actionBottom &&
            actionBottom.X <= dialog.Bounds.Width && actionBottom.Y <= dialog.Bounds.Height,
            "Compact Shadertoy dialog scrolls the source form independently of validation and touch-sized actions");
        form.ScrollToHome();
        dialog.Width = initialSize.Width; dialog.Height = initialSize.Height;
        dialog.Link.Text = link; Click(dialog,"Import shader");
        Check(dialog.IsVisible && !_importing,"Manual Shadertoy import requires pasted code instead of silently using the API");
        dialog.Mode.SelectedIndex = 1; dialog.Key.Text = ""; await Task.Delay(80); Capture(dialog,"shadertoy-import.png");
        dialog.Mode.SelectedIndex = 0; dialog.Source.Text = "void mainImage(out vec4 c, in vec2 p) { c=texture(iChannel0,p); }";
        Click(dialog,"Import shader");
        Check(dialog.IsVisible && !_importing,"Shadertoy dialog rejects channel shaders before GPU work");
        dialog.Source.Text = code; dialog.Common.Text = common; await Task.Delay(80); Capture(dialog,"shadertoy-source.png");
        Click(dialog,"Cancel"); await Task.Delay(40);
        Check(!_fileDialogOpen && _engine.Project.Resources.Count == 8,"Cancelling Shadertoy source dialog leaves session unchanged");
        using (var transfer = new DataTransfer())
        {
            transfer.Add(DataTransferItem.CreateText(link));
            var over = new DragEventArgs(DragDrop.DragOverEvent,transfer,library,new Point(30,30),KeyModifiers.None); library.RaiseEvent(over);
            Check(over.DragEffects == DragDropEffects.Copy,"Shadertoy link drag offers Copy into library");
            library.RaiseEvent(new DragEventArgs(DragDrop.DropEvent,transfer,library,new Point(30,30),KeyModifiers.None));
            await Task.Delay(40); dialog = library.OwnedWindows.OfType<ShadertoyImportWindow>().Single();
            Check(dialog.Link.Text == link,"Shadertoy link drop prefills source URL"); Click(dialog,"Cancel"); await Task.Delay(40);
        }
        var manualDialog = new ShadertoyImportWindow("Offline dialog check",link);
        var submission = manualDialog.ShowDialog<ShadertoyImportOptions?>(library); await Task.Delay(40);
        manualDialog.Source.Text = code; manualDialog.Common.Text = common; manualDialog.Key.Text = "unused-test-key";
        Click(manualDialog,"Import shader"); var manualRequest = await submission;
        Check(manualRequest is not null && manualRequest.ApiKey == "" && manualRequest.SourceText == code && manualRequest.CommonSource == common && manualRequest.Url == link,
            "Manual shader dialog preserves separate passes and origin without forwarding an API key");
        await VerifyShadertoyChromeCopy(library, link, code, common, Click, Check);
        var provider = new ShadertoyFixture(common,code);
        var cache = Path.Combine(directory,"shadertoy-ui-cache-"+Guid.NewGuid().ToString("N"));
        var importer = new ShadertoyImporter(provider,cache);
        var before = _engine.UndoCount; var paused = await _preview.ProbeAsync();
        await ImportShadertoy(_engine.Project,null,0,new(link,SourceText:"void mainImage(out vec4 c,in vec2 p) { c=missingFunction(p); }"),importer);
        Check(_engine.Project.Resources.Count == 8 && _engine.UndoCount == before && !Directory.Exists(cache),
            "GPU compile failure leaves Shadertoy session history and cache untouched");
        Check(_status.Text?.Contains("does not compile") == true && _preview.RenderError is null &&
            (await _preview.ProbeAsync()).Fingerprint == paused.Fingerprint,"Shader compiler diagnostics do not disturb running preview");
        await ImportShadertoy(_engine.Project,null,0,new(link),importer);
        if (!_engine.Project.Resources.Any(r => r.OriginUrl == link)) throw new IOException("Shadertoy fixture import failed: "+_status.Text);
        var resource = _engine.Project.Resources.Single(r => r.OriginUrl == link);
        Check(provider.Fetches == 1 && _engine.Project.Resources.Count == 9 && ReferenceEquals(layer.ActiveClip,active),
            "Shadertoy Image and Common import to library without auto launch");
        var cachedDialog = new ShadertoyImportWindow("Cached dialog check", "https://shadertoy.com/embed/Xx1234?gui=true", importer.HasLocalCopyAsync);
        var cachedSubmission = cachedDialog.ShowDialog<ShadertoyImportOptions?>(library);
        for (var i = 0; i < 100 && cachedDialog.LocalCopyStatus.Text?.StartsWith("Local copy found",StringComparison.Ordinal) != true; i++)
            await Task.Delay(30);
        Check(cachedDialog.Mode.SelectedIndex == 0 && cachedDialog.LocalCopyStatus.IsEffectivelyVisible &&
            cachedDialog.LocalCopyStatus.Text?.StartsWith("Local copy found",StringComparison.Ordinal) == true,
            "Manual dialog automatically detects an existing verified local shader by normalized URL");
        Click(cachedDialog,"Import shader");
        var cachedRequest = await cachedSubmission.WaitAsync(TimeSpan.FromSeconds(4));
        if (cachedRequest is not { LocalOnly:true, SourceText:"", CommonSource:"", Url:link })
            throw new IOException("Shadertoy UI test failed: detected copy does not submit a local-only request");
        await ImportShadertoy(_engine.Project,layer.Id,0,cachedRequest,importer);
        var clip = layer.Clips[0]!;
        Check(provider.Fetches == 1 && clip.ResourceId == resource.Id && ClipPresentation.TypeLabel(clip) == "SHADERTOY" &&
            layer.ActiveSlot == 1 && ReferenceEquals(active,layer.ActiveClip),"Cached Shadertoy placement shifts existing clips right and preserves playback");
        for (var i = 0; i < 100 && _thumbnails.Get(clip.Id) is null; i++) await Task.Delay(30);
        Check(_thumbnails.Get(clip.Id) is not null,"Imported Shadertoy tile has a GPU source preview");
        var poster = await _preview.CaptureThumbnailAsync(clip,CancellationToken.None);
        Check(poster.Rgba.Where((_,i) => i%4 == 3).Any(a => a is > 150 and < 220),"Shadertoy thumbnail preserves shader alpha");
        library.SetSearch("Original shader fixture"); await Task.Delay(80); Capture(library,"shadertoy-library.png");
        RestoreEdit(false); Check(ReferenceEquals(layer.Clips[0],active) && File.Exists(resource.Source),"Undo shader placement keeps local source for redo");
        RestoreEdit(true); _engine.StopAll(); _engine.Execute(new(ControlAction.LaunchClip,layer.Id));
        Check(await _preview.ProbeBrightnessAsync() > 10 && await _outputSurface!.ProbeBrightnessAsync() > 10 &&
            _preview.RenderError is null && _outputSurface.RenderError is null,"Shadertoy Common and all supported uniforms render on both GPU surfaces");
        _engine.Execute(new(ControlAction.PauseLayer,layer.Id));
        paused = await _preview.ProbeAsync(); var pausedOutput = await _outputSurface!.ProbeAsync(); await Task.Delay(120);
        Check((await _preview.ProbeAsync()).Fingerprint == paused.Fingerprint && (await _outputSurface.ProbeAsync()).Fingerprint == pausedOutput.Fingerprint,
            "Virtual Shadertoy frame counter pauses with clip time on both outputs");
        var full = _engine.Project.Layers[7];
        _engine.InsertClips(full.Id,0,Enumerable.Range(0,64).Select(_ => resource.CreateClip()).ToArray()); before = _engine.UndoCount;
        await ImportShadertoy(_engine.Project,full.Id,0,new("https://www.shadertoy.com/view/Xx5678"),importer);
        Check(provider.Fetches == 1 && before == _engine.UndoCount && full.Clips.Count == 64,
            "Full layer rejects Shadertoy before fetch with no spill or history mutation");
        library.Close(); checks["Shadertoy import screenshots"] = new[] { "shadertoy-import.png","shadertoy-source.png","shadertoy-library.png" };
    }

    private static async Task VerifyShadertoyChromeCopy(Window owner, string link, string image, string common,
        Action<Window,string> click, Action<bool,string> check)
    {
        const string embed = "https://shadertoy.com/embed/Xx1234?gui=true";
        uint sequence = 1;
        var reads = 0;
        var opened = new List<string>();
        string? clipboard = image;
        TaskCompletionSource<string?>? pendingRead = null;
        ShadertoyImportWindow GuideDialog() => new("Guided Chrome dialog check", embed, null, chromeLink => opened.Add(chromeLink.Url),
            () => sequence, () => { reads++; return pendingRead?.Task ?? Task.FromResult<string?>(clipboard); });
        var dialog = GuideDialog();
        var submission = dialog.ShowDialog<ShadertoyImportOptions?>(owner);
        await Task.Delay(60);
        click(dialog,"Copy from Chrome…");
        await Task.Delay(275);
        check(opened.SequenceEqual([link]) && reads == 0 && string.IsNullOrEmpty(dialog.Source.Text),
            "Guided Shadertoy copy opens the canonical Chrome page and ignores the preexisting clipboard");

        clipboard = "Unrelated copied text";
        sequence++;
        await WaitUntil(() => reads >= 1);
        check(reads == 1 && string.IsNullOrEmpty(dialog.Source.Text), "Guided Image rejects unrelated clipboard text");

        pendingRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
        sequence++;
        await WaitUntil(() => reads >= 2);
        dialog.Link.Text = "https://www.shadertoy.com/view/Xx5678";
        pendingRead.TrySetResult(image);
        pendingRead = null;
        await Task.Delay(275);
        check(reads == 2 && string.IsNullOrEmpty(dialog.Source.Text), "Changing the Shadertoy URL discards in-flight clipboard content");

        dialog.Link.Text = embed;
        click(dialog,"Copy from Chrome…");
        clipboard = image;
        sequence++;
        await WaitUntil(() => dialog.Source.Text == image);
        check(reads == 3 && dialog.Source.Text == image && string.IsNullOrEmpty(dialog.Common.Text),
            "Guided copy assigns Image once and waits for a new Common copy");
        clipboard = common;
        sequence++;
        await WaitUntil(() => dialog.Common.Text == common);
        check(reads == 4 && dialog.Common.Text == common && opened.SequenceEqual([link,link]),
            "Guided copy accepts Common as the next clipboard revision without clicking the dialog or reopening Chrome");
        click(dialog,"Import shader");
        var request = await submission.WaitAsync(TimeSpan.FromSeconds(4));
        check(request is { ApiKey:"" } && request.Url == link && request.SourceText == image && request.CommonSource == common,
            "Guided Shadertoy hands both distinct passes to local import");

        const string imageOnly = "void mainImage(out vec4 c, in vec2 p) { c=vec4(p/iResolution.xy,0.0,1.0); }";
        dialog = GuideDialog();
        submission = dialog.ShowDialog<ShadertoyImportOptions?>(owner);
        await Task.Delay(60);
        click(dialog,"Copy from Chrome…");
        clipboard = imageOnly;
        sequence++;
        await WaitUntil(() => dialog.Source.Text == imageOnly);
        sequence++;
        await WaitUntil(() => reads >= 6);
        check(reads == 6 && dialog.Source.Text == imageOnly && string.IsNullOrEmpty(dialog.Common.Text),
            "Automatic Common capture rejects a repeated Image copy");
        click(dialog,"Import shader");
        var imageOnlyRequest = await submission.WaitAsync(TimeSpan.FromSeconds(4));
        check(imageOnlyRequest is { ApiKey:"", CommonSource:"" } && imageOnlyRequest.Url == link && imageOnlyRequest.SourceText == imageOnly,
            "Guided Shadertoy can import Image while the optional Common step is active");

        static async Task WaitUntil(Func<bool> predicate)
        {
            for (var i = 0; i < 80 && !predicate(); i++) await Task.Delay(30);
        }
    }

    private sealed class ShadertoyFixture(string common,string image) : IShadertoySource
    {
        public int Fetches;
        public Task<string> FetchAsync(ShadertoyLink link,string apiKey,CancellationToken cancellation)
        {
            Fetches++; cancellation.ThrowIfCancellationRequested();
            return Task.FromResult(JsonSerializer.Serialize(new { Shader = new {
                info = new { id=link.Id,name="Original shader fixture",username="VideoMixer",license="MIT",description="Offline GPU test fixture" },
                renderpass = new[] { new { type="image",code=image,inputs=Array.Empty<object>() },new { type="common",code=common,inputs=Array.Empty<object>() } }
            } }));
        }
    }
}
