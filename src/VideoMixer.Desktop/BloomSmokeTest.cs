using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.VisualTree;
using VideoMixer.Core;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyBloom(Dictionary<string,object> checks,string directory)
    {
        void Check(bool ok,string name) { if (!ok) throw new IOException("Bloom test: "+name); checks[name] = true; }
        async Task<ClipDefinition> Shader(string name,string body)
        {
            var path = Path.Combine(directory,name+".frag");
            await File.WriteAllTextAsync(path,"void mainImage(out vec4 c,in vec2 p) { "+body+" }");
            return new() { Kind=SourceKind.Shader,Name=name,Source=path };
        }
        async Task Color(double r,double g,double b,string name,int passes)
        {
            foreach(var (surface,label) in new[] { (_preview,"preview"),(_outputSurface!,"output") })
            {
                var p = await surface.ProbeAsync();
                Check(surface.RenderError is null && Math.Abs(p.Red-r*255)<3 && Math.Abs(p.Green-g*255)<3 && Math.Abs(p.Blue-b*255)<3,
                    name+" · "+label);
                Check(surface.LastEffectPasses==passes,name+" passes · "+label);
            }
        }
        void Set(EffectDefinition fx,string? key,double value) => _engine.Execute(new(ControlAction.EffectParameter,EffectId:fx.Id,ParameterKey:key),value);
        void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var fixture = new MixerEngine(); fixture.StopAll();
        fixture.SetClip(fixture.Project.Layers[0].Id,0,await Shader("bloom-backdrop","c=vec4(.1,.2,.8,1);"));
        fixture.SetClip(fixture.Project.Layers[1].Id,0,await Shader("bloom-alpha","c=vec4(.8,.4,.2,.5);"));
        fixture.SetClip(fixture.Project.Layers[1].Id,1,await Shader("bloom-patch","vec2 d=abs(p/iResolution.xy-.5); c=vec4(1,.7,.3,(d.x<.035 && d.y<.06) ? 1.0 : 0.0);"));
        fixture.SetClip(fixture.Project.Layers[1].Id,2,await Shader("bloom-transparent","c=vec4(1,1,1,0);"));
        _engine.Load(fixture.Project); var back = _engine.Project.Layers[0]; var front = _engine.Project.Layers[1];
        _engine.Execute(new(ControlAction.LaunchClip,back.Id)); Select(front.Id,0,true);

        foreach(var scope in new[] { EffectScope.Clip,EffectScope.Layer,EffectScope.Master })
        {
            var address = new EffectAddress(scope,front.Id,front.ActiveClip!.Id);
            var fx = _engine.AddEffect(address,EffectKind.Bloom)!;
            Set(fx,null,.5); Set(fx,"threshold",0); Set(fx,"softness",0);
            if(scope==EffectScope.Master) await Color(.675,.45,.75,"Bloom opaque composition at "+scope,4);
            else await Color(.6375,.375,.45,"Bloom alpha over backdrop at "+scope,4);
            _engine.Execute(new(ControlAction.EffectMix,EffectId:fx.Id),.5);
            if(scope==EffectScope.Master) await Color(.5625,.375,.625,"Bloom wet/dry at "+scope,4);
            else await Color(.54375,.3375,.475,"Bloom wet/dry at "+scope,4);
            Set(fx,"threshold",1); await Color(.45,.3,.5,"Bloom maximum threshold at "+scope,4);
            Set(fx,"threshold",0); _engine.Execute(new(ControlAction.EffectMix,EffectId:fx.Id),1);
            Set(fx,null,0); await Color(.45,.3,.5,"Bloom zero strength skips work at "+scope,0);
            Check(_preview.ReducedEffectBufferSize.Width==0 && _outputSurface!.ReducedEffectBufferSize.Width==0,"Zero strength releases scratch textures at "+scope);
            Set(fx,null,.5); _engine.SetChainEnabled(address,false);
            await Color(.45,.3,.5,"Bloom chain bypass at "+scope,0);
            _engine.SetChainEnabled(address,true); _engine.RemoveEffect(address,fx.Id);
        }

        var at = new EffectAddress(EffectScope.Clip,front.Id,front.ActiveClip!.Id);
        var bloom = _engine.AddEffect(at,EffectKind.Bloom)!; Set(bloom,null,.5); Set(bloom,"threshold",.3); Set(bloom,"softness",.4);
        // Independent smooth transition reference on a constant straight RGB input, then source-over composition.
        var light = .8*.2126+.4*.7152+.2*.0722; var t=(light-.3)/.4; var weight=t*t*(3-2*t);
        await Color(.45+.1875*weight,.3+.075*weight,.5-.05*weight,"Bloom soft threshold reference",4);
        _engine.RemoveEffect(at,bloom.Id);
        Select(front.Id,1,true); at = new(EffectScope.Clip,front.Id,front.ActiveClip!.Id);
        bloom = _engine.AddEffect(at,EffectKind.Bloom)!; Set(bloom,null,1); Set(bloom,"threshold",.2); Set(bloom,"softness",0); Set(bloom,"radius",1);
        var anchor = _engine.AddEffect(at,EffectKind.Invert)!; anchor.Enabled=false;
        ThumbnailPixels? last = null;
        foreach(var (surface,label) in new[] { (_preview,"preview"),(_outputSurface!,"output") })
        {
            var p = await surface.CaptureEffectInputAsync(anchor.Id,CancellationToken.None); last=p;
            int Channel(double x,double y,int c) => p.Rgba[((int)(y*p.Height)*p.Width+(int)(x*p.Width))*4+c];
            var east=Channel(.54,.5,3); var west=Channel(.46,.5,3);
            Check(east>8 && west>8 && Math.Abs(east-west)<18,"Bloom creates symmetric halo beyond source alpha · "+label);
            Check(Channel(.5,.57,3)>8,"Bloom vertical blur spreads coverage · "+label);
            Check(Channel(.65,.5,3)==0 && Channel(.5,.7,3)==0,"Bloom has bounded transparent surroundings · "+label);
            Check(Channel(.5,.5,3)==255,"Bloom preserves opaque source coverage · "+label);
            Check(p.Rgba.Chunk(4).All(pixel => pixel[0]<=pixel[3] && pixel[1]<=pixel[3] && pixel[2]<=pixel[3]),"Bloom output stays premultiplied · "+label);
            var allocations=surface.ReducedEffectTargetAllocationCount;
            await surface.ProbeAsync(); await surface.ProbeAsync();
            Check(allocations==surface.ReducedEffectTargetAllocationCount,"Bloom reuses textures between frames · "+label);
            Check(surface.ReducedEffectBufferSize.Width is > 0 and <=960 && surface.ReducedEffectBufferSize.Height is >0 and <=540,"Bloom buffers are bounded · "+label);
        }
        SaveEffectPixels(last!,Path.Combine(directory,"bloom-halo.png"));
        Set(bloom,"radius",0);
        var zeroRadius=await _preview.CaptureEffectInputAsync(anchor.Id,CancellationToken.None);
        Check(zeroRadius.Rgba[((int)(.5*zeroRadius.Height)*zeroRadius.Width+(int)(.56*zeroRadius.Width))*4+3]==0,"Zero radius does not spread the halo");
        Set(bloom,"radius",1);
        var original=await _preview.ProbeAsync();
        var second = _engine.AddEffect(at,EffectKind.Bloom)!; Set(second,"threshold",0); Set(second,"softness",0); Set(second,null,.5);
        var allocationsBefore=_preview.ReducedEffectTargetAllocationCount;
        Check((await _preview.ProbeAsync()).Fingerprint!=original.Fingerprint && _preview.LastEffectPasses==8,"Consecutive Bloom stages compose in order");
        Check(allocationsBefore==_preview.ReducedEffectTargetAllocationCount,"Multiple Bloom instances share two scratch textures");
        _engine.RemoveEffect(at,second.Id); anchor.Enabled=true;
        var beforeOrder=await _preview.ProbeAsync(); _engine.MoveEffect(at,anchor.Id,-1);
        Check((await _preview.ProbeAsync()).Fingerprint!=beforeOrder.Fingerprint,"Bloom respects order with color effects");
        _engine.MoveEffect(at,anchor.Id,1); anchor.Enabled=false;

        var outputWidth=_outputWindow!.Width; var outputHeight=_outputWindow.Height;
        var oldSize=_outputSurface!.ReducedEffectBufferSize; _outputWindow.Width=700; _outputWindow.Height=420; await Task.Delay(100);
        await _outputSurface.ProbeAsync();
        Check(_outputSurface.RenderError is null && _outputSurface.ReducedEffectBufferSize!=oldSize,"Bloom reallocates safely after output resize");
        _outputWindow.Width=outputWidth; _outputWindow.Height=outputHeight; await Task.Delay(100);
        await _outputSurface.ProbeAsync();
        Check(_outputSurface.ReducedEffectBufferSize==oldSize,"Bloom restores buffer dimensions after resize");
        _outputWindow.Close(); OpenOutput(); await Task.Delay(100); await _outputSurface!.ProbeAsync();
        Check(_outputSurface.RenderError is null && _outputSurface.ReducedEffectBufferSize.Width>0,"Bloom recreates resources after reopening output");

        var halationSurfaces = new[] { (_preview, "preview"), (_outputSurface!, "output") };
        var sharedAllocations = halationSurfaces.Select(c => c.Item1.ReducedEffectTargetAllocationCount).ToArray();
        var halation = _engine.AddEffect(at, EffectKind.Halation)!;
        _engine.MoveEffect(at, halation.Id, -1);
        Set(halation, null, 1);
        Set(halation, "radius", 1);
        for (var i = 0; i < halationSurfaces.Length; i++)
        {
            var (surface, label) = halationSurfaces[i];
            await surface.ProbeAsync();
            Check(surface.RenderError is null && surface.LastEffectPasses == 8 &&
                surface.ReducedEffectTargetAllocationCount == sharedAllocations[i],
                "Halation and Bloom share the two scratch targets · " + label);
        }

        bloom.Enabled = false;
        static (byte Red, byte Green, byte Blue, byte Alpha) At(ThumbnailPixels frame, double x, double y)
        {
            var offset = ((int)(y * frame.Height) * frame.Width + (int)(x * frame.Width)) * 4;
            return (frame.Rgba[offset], frame.Rgba[offset + 1], frame.Rgba[offset + 2], frame.Rgba[offset + 3]);
        }
        foreach (var (surface, label) in halationSurfaces)
        {
            var frame = await surface.CaptureEffectInputAsync(anchor.Id, CancellationToken.None);
            var edge = At(frame, .54, .5);
            var core = At(frame, .5, .5);
            Check(edge.Red > 12 && edge.Red > edge.Green && edge.Green > edge.Blue && edge.Alpha > 12 &&
                At(frame, .65, .5).Alpha == 0 && core is (255, >=177 and <=180, >=75 and <=78, 255),
                "Halation adds a local red-orange rim around an unchanged highlight · " + label);
            Check(frame.Rgba.Chunk(4).All(p => p[0] <= p[3] && p[1] <= p[3] && p[2] <= p[3]),
                "Halation maintains premultiplied color · " + label);
        }
        Set(halation, "threshold", 1);
        await Color(1, .7, .3, "Halation maximum threshold leaves the highlight intact", 4);
        foreach (var (surface, label) in halationSurfaces)
        {
            var frame = await surface.CaptureEffectInputAsync(anchor.Id, CancellationToken.None);
            Check(At(frame, .54, .5).Alpha == 0, "Halation maximum threshold removes the rim · " + label);
        }
        Set(halation, "threshold", .68);
        Set(halation, null, 0);
        await Color(1, .7, .3, "Halation zero strength skips all passes", 0);
        Check(halationSurfaces.All(c => c.Item1.ReducedEffectBufferSize.Width == 0),
            "Inactive Halation releases the shared targets");
        _engine.RemoveEffect(at, halation.Id);
        bloom.Enabled = true;

        // The real parameter slider still uses grouped edits and keeps the current paused source.
        Select(front.Id,1,false); _inspector.SelectedIndex=1; _effectRack.SelectScope(EffectScope.Clip); await Task.Delay(60);
        var extras=_effectRack.GetVisualDescendants().OfType<Expander>().Single(e => e.Header as string=="Parameters · 3"); extras.IsExpanded=true;
        await Task.Delay(60); // Let the expanded control template create its visual children.
        _engine.Execute(new(ControlAction.PauseLayer,front.Id)); var revision=front.PlaybackRevision;
        _engine.ClearHistory(); _dirty=false;
        var slider=_effectRack.GetVisualDescendants().OfType<Slider>().Single(s => ToolTip.GetTip(s) as string=="Radius");
        slider.Value=.7; _engine.EndEditGroup();
        Check(bloom.Parameter("radius")==.7 && _dirty && _engine.UndoCount==1 && front.Paused && front.PlaybackRevision==revision,"Bloom slider edits live without retrigger");
        _engine.Undo(); Check(bloom.Parameter("radius")==1 && front.Paused,"Bloom slider Undo restores radius and keeps pause");
        _engine.MoveEffect(at,bloom.Id,1); await Task.Delay(40);
        Check(_effectRack.GetVisualDescendants().OfType<Expander>().Single(e => e.Header as string=="Parameters · 3").IsExpanded,"Expanded parameters survive effect reordering");
        _engine.MoveEffect(at,bloom.Id,-1); _engine.RemoveEffect(at,anchor.Id); await Task.Delay(40);
        Check(_effectRack.GetVisualDescendants().OfType<Expander>().Single(e => e.Header as string=="Parameters · 3").IsExpanded,"Expanded parameters survive removing another effect");
        _effectRack.ChainScroll.Offset=default;
        SetStatus("Bloom · threshold / transition / radius · Undo and MIDI"); await Task.Delay(60);
        using(var screenshot=new RenderTargetBitmap(new PixelSize((int)Bounds.Width,(int)Bounds.Height),new Vector(96,96)))
        { screenshot.Render(this); screenshot.Save(Path.Combine(directory,"bloom-effects.png"),PngBitmapEncoderOptions.Default); }
        var chainActions = (Flyout)_effectRack.ChainActionsButton.Flyout!;
        chainActions.ShowAt(_effectRack.ChainActionsButton);
        await Task.Delay(60);
        var menu = (Control)chainActions.Content!;
        var presetBox=menu.GetVisualDescendants().OfType<ComboBox>().Single(c => c.ItemsSource==EffectPresetCatalog.All);
        presetBox.SelectedItem=EffectPresetCatalog.All.Single(p => p.Name=="Neon halo");
        Click(menu.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string=="Replace"));
        Check(front.ActiveClip!.Effects.Count==3 && front.ActiveClip.Effects.Any(f => f.Kind==EffectKind.Bloom),"Neon halo preset applies through actual UI");
        await _preview.ProbeAsync(); Check(_preview.RenderError is null,"Neon halo UI preset renders");

        // Fully transparent input and inactive clips cannot leave a previous glow in pooled buffers.
        Select(front.Id,2,true); at=new(EffectScope.Clip,front.Id,front.ActiveClip!.Id);
        bloom=_engine.AddEffect(at,EffectKind.Bloom)!; Set(bloom,"threshold",0); Set(bloom,"softness",0);
        await Color(.1,.2,.8,"Transparent source cannot leak previous Bloom",4);
        _engine.Execute(new(ControlAction.StopLayer,front.Id)); await Color(.1,.2,.8,"Stopped Bloom clip leaves backdrop intact",0);
        Check(_preview.ReducedEffectBufferSize.Width==0 && _outputSurface!.ReducedEffectBufferSize.Width==0,"Inactive Bloom releases both context buffers");
        checks["Bloom editor screenshot"]="bloom-effects.png"; checks["Bloom RGBA fixture screenshot"]="bloom-halo.png";
    }
    private static unsafe void SaveEffectPixels(ThumbnailPixels pixels,string path)
    {
        fixed(byte* data=pixels.Rgba)
        {
            using var bitmap=new Bitmap(PixelFormat.Rgba8888,AlphaFormat.Premul,(IntPtr)data,new PixelSize(pixels.Width,pixels.Height),new Vector(96,96),pixels.Width*4);
            bitmap.Save(path,PngBitmapEncoderOptions.Default);
        }
    }
}
