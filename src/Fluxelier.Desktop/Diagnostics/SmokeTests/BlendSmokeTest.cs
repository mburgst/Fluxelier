using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyBlending(Dictionary<string, object> checks, string directory)
    {
        void Check(bool ok, string name) { if (!ok) throw new IOException("Blend test failed: " + name); checks[name] = true; }
        async Task Expect(double[] expected, string name)
        {
            foreach (var (surface, label) in new[] { (_preview, "preview"), (_outputSurface!, "output") })
            {
                var pixel = await surface.ProbeAsync();
                Check(surface.RenderError is null && new[] { pixel.Red, pixel.Green, pixel.Blue }.Zip(expected).All(p => Math.Abs(p.First-p.Second*255)<4),
                    name+" · "+label);
            }
        }
        // Independently calculated RGB reference values for backdrop (.2,.6,.8), source (.7,.3,.4).
        var expected = new Dictionary<BlendMode,double[]> {
            [BlendMode.Normal]=[.7,.3,.4], [BlendMode.Add]=[.9,.9,1.2], [BlendMode.Multiply]=[.14,.18,.32],
            [BlendMode.Screen]=[.76,.72,.88], [BlendMode.Darken]=[.2,.3,.4], [BlendMode.Lighten]=[.7,.6,.8],
            [BlendMode.Overlay]=[.28,.44,.76], [BlendMode.SoftLight]=[.2992,.504,.768], [BlendMode.HardLight]=[.52,.36,.64],
            [BlendMode.ColorDodge]=[2d/3,6d/7,1], [BlendMode.ColorBurn]=[0,0,.5], [BlendMode.LinearBurn]=[0,0,.2],
            [BlendMode.LinearLight]=[.6,.2,.6], [BlendMode.VividLight]=[1d/3,1d/3,.75], [BlendMode.PinLight]=[.4,.6,.8],
            [BlendMode.HardMix]=[0,0,1], [BlendMode.Difference]=[.5,.3,.4], [BlendMode.Exclusion]=[.62,.54,.56],
            [BlendMode.Subtract]=[0,.3,.4], [BlendMode.Divide]=[2d/7,1,1],
            [BlendMode.Hue]=[.9055,.3055,.4555], [BlendMode.Saturation]=[.3006667,.5673333,.7006667],
            [BlendMode.Color]=[.771,.371,.471], [BlendMode.Luminosity]=[.129,.529,.729],
            [BlendMode.AlphaMatte]=[.2,.6,.8], [BlendMode.LumaMatte]=[.078452,.235356,.313808]
        };
        var fixture = new MixerEngine(); var back = fixture.Project.Layers[0]; var front = fixture.Project.Layers[1];
        async Task<ClipDefinition> Solid(string name, string rgba)
        {
            var path = Path.Combine(directory,"blend-"+name+".frag");
            await File.WriteAllTextAsync(path, "void mainImage(out vec4 c,in vec2 p){c=vec4("+rgba+");}");
            return MediaImport.FromFile(path);
        }
        fixture.SetClip(back.Id,0,await Solid("back",".2,.6,.8,1.0"));
        fixture.SetClip(front.Id,0,await Solid("front",".7,.3,.4,1.0"));
        fixture.SetClip(front.Id,1,await Solid("alpha",".7,.3,.4,.5"));
        fixture.SetClip(front.Id,2,await Solid("clear","1.0,1.0,1.0,0.0"));
        fixture.Execute(new(ControlAction.LaunchClip,back.Id));
        fixture.Execute(new(ControlAction.LaunchClip,front.Id));
        _engine.Load(fixture.Project);
        foreach (var descriptor in BlendCatalog.All)
        {
            _engine.Execute(new(ControlAction.LayerOpacity,front.Id),1);
            _engine.SetClipBlend(front.Id,front.Clips[0]!.Id,descriptor.Mode);
            _engine.Execute(new(ControlAction.LaunchClip,front.Id,0));
            await Expect(expected[descriptor.Mode].Select(v=>Math.Min(1,v)).ToArray(),"Blend RGB "+descriptor.Name);
            _engine.SetClipBlend(front.Id,front.Clips[1]!.Id,descriptor.Mode);
            _engine.Execute(new(ControlAction.LaunchClip,front.Id,1));
            _engine.Execute(new(ControlAction.LayerOpacity,front.Id),.4);
            // A matte at 40% leaves 60% unmasked and gates the rest by the source coverage.
            var matte = descriptor.Mode is BlendMode.AlphaMatte or BlendMode.LumaMatte;
            await Expect(new[] {.2,.6,.8}.Zip(expected[descriptor.Mode],(b,v)=>(matte ? .6 : .8)*b+.2*v).ToArray(),"Blend alpha and opacity "+descriptor.Name);
            _engine.SetClipBlend(front.Id,front.Clips[2]!.Id,descriptor.Mode);
            _engine.Execute(new(ControlAction.LaunchClip,front.Id,2));
            if (matte) await Expect([.12,.36,.48],"Transparent matte attenuates backdrop "+descriptor.Name);
            else await Expect([.2,.6,.8],"Transparent blend preserves backdrop "+descriptor.Name);
        }
        // Blend precedes master effects and the final master fader.
        _engine.Execute(new(ControlAction.LayerOpacity,front.Id),1);
        _engine.SetClipBlend(front.Id,front.Clips[0]!.Id,BlendMode.Screen);
        _engine.Execute(new(ControlAction.LaunchClip,front.Id,0));
        _engine.AddEffect(new(EffectScope.Master),EffectKind.Invert);
        _engine.Execute(new(ControlAction.MasterOpacity),.5);
        await Expect([.12,.14,.06],"Blend then master effects then master gain");
        await VerifyMediaCompositeBlending(checks, directory);
        await VerifyPackedVideoCompositing(checks, directory);
        _engine.Load(DemoLibrary.CreateStarterProject(DemoLibrary.FindDirectory()!));
        Select(_engine.Project.Layers[0].Id,0,false);
    }

    private async Task VerifyClipInspector(Dictionary<string, object> checks, string directory)
    {
        void Check(bool ok, string name) { if (!ok) throw new IOException("Clip inspector test failed: "+name); checks[name]=true; }
        static async Task Wait(Func<bool> ready)
        { for(var i=0;i<100&&!ready();i++) await Task.Delay(20); if(!ready()) throw new IOException("Inspector UI timed out."); }
        async Task Answer(string answer)
        {
            await Wait(()=>OwnedWindows.Any(w=>w.Title=="Unsaved changes"));
            OwnedWindows.Single(w=>w.Title=="Unsaved changes").GetVisualDescendants().OfType<Button>()
                .Single(b=>b.Content as string==answer).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        _inspector.SelectedIndex=0;
        var layer=_engine.Project.Layers[3]; var first=layer.Clips[0]!; var second=layer.Clips[1]!;
        Select(layer.Id,0,true);
        var revision=layer.PlaybackRevision;
        _dirty=false; _blend.SelectedItem=BlendCatalog.Get(BlendMode.Screen);
        Check(first.Blend==BlendMode.Screen&&second.Blend==BlendMode.Normal&&_dirty&&layer.PlaybackRevision==revision,
            "Inspector blend edits only the selected clip without retriggering");
        Select(layer.Id,1,true); _blend.SelectedItem=BlendCatalog.Get(BlendMode.Add);
        Select(layer.Id,0,true);
        Check(_blend.SelectedItem is BlendDescriptor { Mode: BlendMode.Screen }&&second.Blend==BlendMode.Add,
            "Switching clips restores each blend selection");
        var mediaLayer=_engine.Project.Layers[1];
        Select(mediaLayer.Id,0,true);
        await Wait(()=>(_media.FrameFor(mediaLayer.Id)?.Version??0)>0);
        _engine.Execute(new(ControlAction.PauseLayer,mediaLayer.Id)); var frame=_media.FrameFor(mediaLayer.Id);
        _blend.SelectedItem=BlendCatalog.Get(BlendMode.Screen); _engine.Undo(); _engine.Redo();
        Check(ReferenceEquals(frame,_media.FrameFor(mediaLayer.Id))&&mediaLayer.Paused,
            "Blend edit undo and redo preserve paused decoder identity");
        Select(layer.Id,1,false);
        Check(!_pause.IsEnabled&&_launchClip.IsEnabled&&_clipState.Text!.StartsWith("SELECTED"),
            "Inactive clip cannot pause a different live clip");
        Select(layer.Id,7,false); // Still an occupied shader; empty slot is on the next layer.
        Select(_engine.Project.Layers[4].Id,0,false);
        Check(!_clipAppearance.IsEnabled&&!_launchClip.IsEnabled&&!_clipActions.IsEnabled,
            "Empty clip slots disable clip editing and playback");
        Select(layer.Id,0,false);
        _projectPath=Path.Combine(directory,"blend-settings.mix.json");
        Check(await SaveProject()&&!_dirty,"Saving an existing session path clears dirty state");
        var saved=await ProjectStorage.LoadAsync(_projectPath,_engine.Limits);
        Check(saved.Layers[3].Clips[0]!.Blend==BlendMode.Screen&&saved.Layers[3].Clips[1]!.Blend==BlendMode.Add,
            "Session file retains independent shader blend modes");
        _blend.SelectedItem=BlendCatalog.Get(BlendMode.Exclusion);
        Close(); await Answer("Cancel"); await Wait(()=>!_confirmingClose);
        Check(IsVisible&&_dirty&&!_closing&&first.Blend==BlendMode.Exclusion,"Exit prompts and Cancel keeps unsaved blend edits running");
        var discarding=ConfirmDiscard(); await Answer("Discard");
        Check(await discarding&&(await ProjectStorage.LoadAsync(_projectPath,_engine.Limits)).Layers[3].Clips[0]!.Blend==BlendMode.Screen,
            "Discard confirmation does not write unsaved blend edits");
        var saving=ConfirmDiscard(); await Answer("Save");
        Check(await saving&&!_dirty&&(await ProjectStorage.LoadAsync(_projectPath,_engine.Limits)).Layers[3].Clips[0]!.Blend==BlendMode.Exclusion,
            "Save confirmation persists blend edits to the current session file");
        _blend.SelectedItem=BlendCatalog.Get(BlendMode.Screen);
        await Task.Delay(100);
        Check(_master.Bounds is { Width: >= 110, Height: >= 44 }&&FitsIn(_master,this)&&FitsIn(_blackout,this),
            "Compact master fader keeps a wide touch area beside Blackout");
        using(var bitmap=new RenderTargetBitmap(new PixelSize((int)Bounds.Width,(int)Bounds.Height),new Vector(96,96)))
        { bitmap.Render(this); bitmap.Save(Path.Combine(directory,"clip-inspector.png"),PngBitmapEncoderOptions.Default); }
        var windowState=WindowState; var width=Width; var height=Height;
        WindowState=WindowState.Normal; Width=1100; Height=720;
        Select(mediaLayer.Id, 0, false);
        await Task.Delay(120);
        Check(new[] { _previewClip, _launchClip, _pause }.All(b => b.Bounds.Width >= 80 && b.Bounds.Height >= 40 && FitsIn(b, _inspector)) && _selected.Bounds.Width > 60 &&
            Math.Abs(_previewClip.TranslatePoint(default,this)!.Value.Y-_launchClip.TranslatePoint(default,this)!.Value.Y)<1 &&
            Math.Abs(_pause.TranslatePoint(default,this)!.Value.Y-_launchClip.TranslatePoint(default,this)!.Value.Y)<1,
            "Compact clip inspector keeps identity and touch-sized playback actions visible");
        var viewport = InspectorViewport(_clipInspectorScroll);
        var videoActions = _clipPlaybackCard.GetVisualDescendants().OfType<Button>().Where(button => !button.Classes.Contains("cuePad")).ToArray();
        Check(FitsIn(_blend, _inspector) && FitsIn(_clipFx, _inspector) && _clipFx.Bounds.Height >= 40 &&
            videoActions.Length == 3 && videoActions.All(button => button.Bounds is { Width: >= 74, Height: >= 40 } && FitsIn(button, viewport)),
            "Compact video inspector shows blend, effects, trim, poster and excerpts at the top");
        using(var bitmap=new RenderTargetBitmap(new PixelSize((int)Bounds.Width,(int)Bounds.Height),new Vector(96,96)))
        { bitmap.Render(this); bitmap.Save(Path.Combine(directory,"clip-inspector-compact.png"),PngBitmapEncoderOptions.Default); }

        var blendPosition = _blend.TranslatePoint(default, _inspector);
        _padSettings.IsExpanded = true;
        await Task.Delay(80);
        Check(_color.Focus(NavigationMethod.Tab), "Pad settings accept keyboard focus in the compact clip inspector");
        await Task.Delay(60);
        Check(_clipInspectorScroll.Offset.Y > 0 && FitsIn(_color, viewport) && _blend.TranslatePoint(default, _inspector) == blendPosition,
            "Clip settings scroll into view on focus while the blend selector stays in place");
        FindTile(mediaLayer.Id, 1)!.Focus(NavigationMethod.Pointer);
        Select(mediaLayer.Id, 1, false);
        await Task.Delay(50);
        Check(_clipInspectorScroll.Offset.Y == 0 && videoActions.All(button => FitsIn(button, viewport)),
            "Selecting another video returns the clip settings to the top");
        _padSettings.IsExpanded = false;
        Select(mediaLayer.Id, 0, false);
        await VerifyCompactEffectInspector(checks, directory, mediaLayer);

        Width=width; Height=height; WindowState=windowState;
        Select(layer.Id, 0, false);
        _inspector.SelectedIndex = SetTab; await Task.Delay(60);
        Check(this.GetVisualDescendants().OfType<Button>().Any(b=>b.Content as string=="Layer effects"),
            "Set tab contains layer and session controls");
        _inspector.SelectedIndex=0; _projectPath=null;
    }
}
