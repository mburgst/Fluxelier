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
    private async Task VerifyMaskAndColor(Dictionary<string,object> checks,string directory)
    {
        void Check(bool ok,string name) { if (!ok) throw new IOException("Mask/color test: "+name); checks[name] = true; }
        async Task Wait(Func<bool> ready)
        { for(var i=0;i<150&&!ready();i++) await Task.Delay(20); if(!ready()) throw new IOException("Mask/color UI timed out."); }
        async Task<ClipDefinition> Shader(string name,string body)
        {
            var path = Path.Combine(directory,name+".frag"); await File.WriteAllTextAsync(path,"void mainImage(out vec4 c,in vec2 p) { "+body+" }");
            return new() { Kind = SourceKind.Shader,Name = name,Source = path };
        }
        void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        async Task Color(double r,double g,double b,string name)
        {
            foreach (var (surface,label) in new[] { (_preview,"preview"),(_outputSurface!,"output") })
            {
                var p = await surface.ProbeAsync();
                Check(surface.RenderError is null && Math.Abs(p.Red-r*255)<3 && Math.Abs(p.Green-g*255)<3 && Math.Abs(p.Blue-b*255)<3,name+" · "+label);
            }
        }
        async Task Capture(Window window,string name)
        {
            await Task.Delay(60);
            using var bitmap = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width,(int)window.Bounds.Height),new Vector(96,96));
            bitmap.Render(window); bitmap.Save(Path.Combine(directory,name),PngBitmapEncoderOptions.Default);
        }
        var fixture = new MixerEngine(); fixture.StopAll();
        fixture.SetClip(fixture.Project.Layers[0].Id,0,await Shader("mask-background","c=vec4(.1,.2,.8,1);"));
        fixture.SetClip(fixture.Project.Layers[1].Id,0,await Shader("mask-foreground","c=vec4(.8,.4,.2,.5);"));
        fixture.SetClip(fixture.Project.Layers[1].Id,1,await Shader("color-quadrants","vec2 uv=p/iResolution.xy; c=uv.y>.5 ? (uv.x<.5 ? vec4(1,0,0,1) : vec4(0,1,0,1)) : (uv.x<.5 ? vec4(0,0,1,.5) : vec4(1,1,0,0));"));
        _engine.Load(fixture.Project); var back = _engine.Project.Layers[0]; var front = _engine.Project.Layers[1];
        _engine.Execute(new(ControlAction.LaunchClip,back.Id)); Select(front.Id,0,true);
        void Set(EffectDefinition fx,string? key,double value) => _engine.Execute(new(ControlAction.EffectParameter,EffectId:fx.Id,ParameterKey:key),value);
        foreach(var scope in new[] { EffectScope.Clip,EffectScope.Layer,EffectScope.Master })
        {
            var at = new EffectAddress(scope,front.Id,front.ActiveClip!.Id); var fx = _engine.AddEffect(at,EffectKind.ShapeMask)!;
            Set(fx,"width",0);
            if(scope==EffectScope.Master) await Color(0,0,0,"Empty master mask clears final image");
            else await Color(.1,.2,.8,"Empty mask reveals lower layer at "+scope);
            Set(fx,"invert",1); await Color(.45,.3,.5,"Inverting empty mask restores source at "+scope);
            _engine.RemoveEffect(at,fx.Id);
        }
        var address = new EffectAddress(EffectScope.Clip,front.Id,front.ActiveClip!.Id);
        var mask = _engine.AddEffect(address,EffectKind.ShapeMask)!;
        var anchor = _engine.AddEffect(address,EffectKind.Invert)!; anchor.Enabled = false;
        foreach(var shape in new[] { 0d,1d })
        {
            Set(mask,"shape",shape); Set(mask,"width",.65); Set(mask,"height",.6); Set(mask,"centerX",.4); Set(mask,"centerY",.6);
            Set(mask,"softness",.15); Set(mask,"rotation",.63); Set(mask,null,.7); _engine.Execute(new(ControlAction.EffectMix,EffectId:mask.Id),.6);
            foreach(var invert in new[] { 0d,1d })
            {
                Set(mask,"invert",invert);
                foreach(var (surface,label) in new[] { (_preview,"preview"),(_outputSurface!,"output") })
                {
                    var pixels = await surface.CaptureEffectInputAsync(anchor.Id,CancellationToken.None);
                    Check(pixels.Width<=512 && pixels.Height<=512,"Mask capture is bounded · "+label);
                    for(var yi=1;yi<8;yi++) for(var xi=1;xi<8;xi++)
                    {
                        var x = pixels.Width*xi/8; var y = pixels.Height*yi/8; var u = (x+.5)/pixels.Width; var v = 1-(y+.5)/pixels.Height;
                        var aspect = 16d/9; var px = (u-.4)*aspect; var py = v-.4; var angle = .13*2*Math.PI;
                        var rx = Math.Cos(angle)*px+Math.Sin(angle)*py; var ry = -Math.Sin(angle)*px+Math.Cos(angle)*py;
                        var hx = .65*aspect*.5; var hy = .6*.5; var dx = Math.Abs(rx)-hx; var dy = Math.Abs(ry)-hy;
                        var distance = shape==0 ? Math.Sqrt(Math.Pow(Math.Max(dx,0),2)+Math.Pow(Math.Max(dy,0),2))+Math.Min(Math.Max(dx,dy),0)
                            : (Math.Sqrt(rx*rx/(hx*hx)+ry*ry/(hy*hy))-1)*Math.Min(hx,hy);
                        var t = Math.Clamp((distance+.15)/.15,0,1); var keep = 1-t*t*(3-2*t); if(invert==1) keep=1-keep;
                        var factor = 1-(1-keep)*.7*.6; var i = (y*pixels.Width+x)*4;
                        Check(Math.Abs(pixels.Rgba[i+3]-128*factor)<5 && Math.Abs(pixels.Rgba[i]-102*factor)<5,
                            $"Mask alpha reference · {shape} · {invert} · {label} · {xi}/{yi}");
                    }
                }
            }
        }
        _engine.ReplaceEffects(address,[]); Select(front.Id,1,true); address = new(EffectScope.Clip,front.Id,front.ActiveClip!.Id);
        var key = _engine.AddEffect(address,EffectKind.ChromaKey)!; var before = await _preview.ProbeAsync();
        var snapshot = await _preview.CaptureEffectInputAsync(key.Id,CancellationToken.None);
        Check(ColorSampling.TryRead(snapshot,snapshot.Width*3/4,snapshot.Height/4,out var picked) && picked==new RgbColor(0,255,0),
            "Pipette captures green before Chroma removes it");
        Check(ColorSampling.TryRead(snapshot,snapshot.Width/4,snapshot.Height*3/4,out picked) && picked.Blue==255 && picked.Red==0,
            "Snapshot orientation and unpremultiplied half-alpha color are correct");
        Check(!ColorSampling.TryRead(snapshot,snapshot.Width*3/4,snapshot.Height*3/4,out _),"Snapshot rejects fully transparent pixels");
        Check((await _preview.ProbeAsync()).Fingerprint==before.Fingerprint,"Input capture leaves live output unchanged");
        var invertFx = _engine.AddEffect(address,EffectKind.Invert)!; _engine.MoveEffect(address,invertFx.Id,-1);
        snapshot = await _preview.CaptureEffectInputAsync(key.Id,CancellationToken.None);
        Check(ColorSampling.TryRead(snapshot,snapshot.Width*3/4,snapshot.Height/4,out picked) && picked==new RgbColor(255,0,255),"Pipette includes effects before the chosen stage");
        _engine.SetChainEnabled(address,false); snapshot = await _preview.CaptureEffectInputAsync(key.Id,CancellationToken.None);
        Check(ColorSampling.TryRead(snapshot,snapshot.Width*3/4,snapshot.Height/4,out picked) && picked==new RgbColor(0,255,0),"Bypassed chain can sample its unchanged input");
        _engine.SetChainEnabled(address,true); _engine.RemoveEffect(address,invertFx.Id);
        using(var cancelled = new CancellationTokenSource())
        {
            var task = _preview.CaptureEffectInputAsync(key.Id,cancelled.Token); cancelled.Cancel();
            try { await task; throw new IOException("Cancelled capture succeeded."); } catch(OperationCanceledException) { }
        }
        await _preview.CaptureEffectInputAsync(key.Id,CancellationToken.None);
        _engine.Execute(new(ControlAction.StopLayer,front.Id));
        try { await _preview.CaptureEffectInputAsync(key.Id,CancellationToken.None); throw new IOException("Inactive capture succeeded."); }
        catch(InvalidOperationException) { Check(_preview.RenderError is null,"Inactive pipette reports availability without poisoning renderer"); }
        Select(front.Id,1,true); _engine.ClearHistory(); _dirty = false; var revision = front.PlaybackRevision;
        var edit = EditEffectColor(key.Id, EffectColorSlot.Source); await Wait(() => OwnedWindows.OfType<EffectColorWindow>().FirstOrDefault()?.Snapshot is not null);
        var dialog = OwnedWindows.OfType<EffectColorWindow>().Single();
        dialog.Hex.Text = "bad hex"; await Task.Delay(30); Check(!dialog.ApplyButton.IsEnabled,"Color dialog rejects invalid hex input");
        dialog.Hex.Text = "#11223344"; await Task.Delay(30); Check(!dialog.ApplyButton.IsEnabled,"Color dialog does not silently truncate an alpha hex value");
        var rgbFields = dialog.GetVisualDescendants().OfType<NumericUpDown>().ToArray(); rgbFields[0].Value = null;
        Check(!dialog.ApplyButton.IsEnabled,"Color dialog rejects an empty RGB component");
        dialog.Hex.Text = "#112233"; await Task.Delay(30);
        Check(dialog.ApplyButton.IsEnabled && rgbFields[0].Value==17 && rgbFields[1].Value==34 && rgbFields[2].Value==51,"Valid hex restores synchronized RGB fields");
        Check(!_dirty && _engine.UndoCount==0 && RgbColor.FromEffect(key)==new RgbColor(0,255,0),"Color draft does not mutate live effect");
        var p = dialog.Snapshot!; var image = dialog.SnapshotImage; var scale = Math.Min(image.Bounds.Width/p.Width,image.Bounds.Height/p.Height);
        Check(dialog.Pick(new Point(image.Bounds.Width*.5-p.Width*scale*.25,image.Bounds.Height*.5-p.Height*scale*.25)) && dialog.Draft==new RgbColor(255,0,0),"Actual dialog pipette selects image color");
        Check(!dialog.Pick(new Point(-1,0)),"Pipette rejects letterbox and outside coordinates");
        await Capture(dialog,"key-color-picker.png"); dialog.Width = 520; dialog.Height = 560; await Task.Delay(80);
        var buttonBottom = dialog.ApplyButton.TranslatePoint(new Point(0,dialog.ApplyButton.Bounds.Height),dialog)!.Value.Y;
        Check(buttonBottom<=dialog.Bounds.Height-20 && dialog.ApplyButton.Bounds.Height>=40,"Compact color picker retains visible touch-sized Apply");
        Check(!dialog.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Content is StackPanel).AllowAutoHide,"Compact picker reserves scrollbar space outside its fields");
        await Capture(dialog,"key-color-picker-compact.png"); Click(dialog.ApplyButton); await edit;
        Check(_dirty && _engine.UndoCount==1 && RgbColor.FromEffect(key)==new RgbColor(255,0,0) && revision==front.PlaybackRevision,"Apply color commits one edit without retrigger");
        Set(key,"softness",.3); _engine.Undo(); Check(key.Parameter("softness")==.3 && RgbColor.FromEffect(key)==new RgbColor(0,255,0),"Color Undo preserves other live key settings");
        edit = EditEffectColor(key.Id, EffectColorSlot.Source); await Wait(() => OwnedWindows.OfType<EffectColorWindow>().Any()); dialog = OwnedWindows.OfType<EffectColorWindow>().Single();
        dialog.Hex.Text = "#ABCDEF"; dialog.Close(); await edit;
        Check(RgbColor.FromEffect(key)==new RgbColor(0,255,0),"Closing picker discards the draft during capture");

        edit = EditEffectColor(key.Id, EffectColorSlot.Source); await Wait(() => OwnedWindows.OfType<EffectColorWindow>().Any()); dialog = OwnedWindows.OfType<EffectColorWindow>().Single();
        _engine.RemoveEffect(address,key.Id); var history = _engine.UndoCount; Click(dialog.ApplyButton); await edit;
        Check(_engine.FindEffect(key.Id) is null && _engine.UndoCount==history,"Stale color dialog cannot commit to a removed effect");

        _inspector.SelectedIndex = 1; _effectRack.SelectScope(EffectScope.Clip);
        await Task.Delay(60);
        var catalog = (Flyout)_effectRack.CatalogButton.Flyout!;
        catalog.ShowAt(_effectRack.CatalogButton);
        var form = (Control)catalog.Content!;
        var search = form.GetVisualDescendants().OfType<TextBox>().Single(t => t.PlaceholderText=="Find an effect…");
        var add = form.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string=="+ Add");
        search.Text = "not-an-effect-xyz"; await Task.Delay(30); Check(!add.IsEnabled,"Empty effect search disables Add");
        search.Text = "shape mask"; await Task.Delay(30); Click(add);
        Check(front.ActiveClip!.Effects.Last().Kind==EffectKind.ShapeMask,"Filtered catalog adds the matching mask effect"); search.Text = "";
        _effectRack.GetVisualDescendants().OfType<Expander>().Single(e => (e.Header as string)?.StartsWith("Parameters") == true).IsExpanded = true;
        _effectRack.ChainScroll.Offset = default;
        SetStatus("Shape mask · rectangle / ellipse · MIDI and Undo");
        await Capture(this,"mask-effects.png");
        _engine.SetClip(front.Id,2,new() { Name = "Paused color fixture",Kind = SourceKind.Video,Source = Path.Combine(directory,"clip-ranges.mkv"),Playback = new(1,2) });
        Select(front.Id,2,true); await Wait(() => (_media.FrameFor(front.Id)?.Version ?? 0)>0);
        _engine.Execute(new(ControlAction.PauseLayer,front.Id)); var frame = _media.FrameFor(front.Id); var playbackRevision = front.PlaybackRevision;
        var videoKey = _engine.AddEffect(new(EffectScope.Clip,front.Id,front.ActiveClip!.Id),EffectKind.ChromaKey)!;
        snapshot = await _preview.CaptureEffectInputAsync(videoKey.Id,CancellationToken.None);
        Check(ColorSampling.TryRead(snapshot,snapshot.Width/2,snapshot.Height/2,out picked) && picked.Green>240,"Pipette captures paused video input");
        _engine.SetChromaColor(videoKey.Id,new(0,0,255)); _engine.Undo();
        Check(ReferenceEquals(frame,_media.FrameFor(front.Id)) && front.Paused && front.PlaybackRevision==playbackRevision,"Color edit and undo preserve paused decoder identity");
        checks["Key color picker screenshot"] = "key-color-picker.png"; checks["Shape mask editor screenshot"] = "mask-effects.png";
    }
}
