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
    private async Task VerifyShaderTextures(Dictionary<string,object> checks,string directory)
    {
        void Check(bool ok,string name) { if (!ok) throw new IOException("Texture GPU test failed: "+name); checks[name] = true; }
        var seed = new MixerEngine(); seed.SeedDemo(); _engine.Load(seed.Project); _engine.StopAll();
        var layer = _engine.Project.Layers[0]; var index = 0;
        static string Shader(string expression) => "void mainImage(out vec4 c,in vec2 p){c="+expression+";}";
        var texture = new ShaderTexture(3,2,2,[255,0,0,128,0,255,0,255,0,0,255,255,255,255,255,255],true,true,false,"Original pixel fixture","MIT");
        async Task<ClipDefinition> Play(string source,params ShaderTexture[] textures)
        {
            var asset = new ShaderAsset(1,source,textures); await _preview.ValidateShaderAsync(asset,default);
            var path = Path.Combine(directory,$"texture-fixture-{index++}.vmshader"); await File.WriteAllBytesAsync(path,asset.Serialize());
            var clip = MediaImport.FromFile(path); _engine.SetClip(layer.Id,0,clip); _engine.Execute(new(ControlAction.LaunchClip,layer.Id)); return clip;
        }
        async Task Expect(double red,double green,double blue,string name)
        {
            foreach (var surface in new[] { _preview,_outputSurface! })
            {
                var frame = await surface.ProbeAsync();
                Check(Math.Abs(frame.Red-red) < 3 && Math.Abs(frame.Green-green) < 3 && Math.Abs(frame.Blue-blue) < 3 && surface.RenderError is null,
                    name+(surface == _preview ? " · preview" : " · output"));
            }
        }
        var alphaClip = await Play(Shader("texture(iChannel3,vec2(0.25,0.25))"),texture);
        await Expect(128,0,0,"Channel 3 preserves straight alpha through composition");
        var poster = await _preview.CaptureThumbnailAsync(alphaClip,default);
        Check(poster.Rgba[0] is >= 126 and <= 130 && poster.Rgba[3] is >= 126 and <= 130,"Textured shader poster preserves premultiplied alpha");
        await Play(Shader("texture(iChannel3,vec2(0.25,0.25))"),texture with { FlipY=true });
        await Expect(0,0,255,"Texture vertical flip follows selected sampler setting");
        _engine.AddEffect(new(EffectScope.Clip,layer.Id,layer.ActiveClip!.Id),EffectKind.Invert);
        await Expect(255,255,0,"Clip effects apply after texture sampling");
        await Play(Shader("texture(iChannel3,vec2(1.25,0.25))"),texture);
        await Expect(128,0,0,"Repeat wraps texture coordinates");
        await Play(Shader("texture(iChannel3,vec2(1.25,0.25))"),texture with { Repeat=false });
        await Expect(0,255,0,"Clamp extends the texture edge");
        await Play(Shader("texture(iChannel3,vec2(0.5,0.25))"),texture with { Nearest=false });
        await Expect(96,96,0,"Linear texture filtering blends adjacent texels before alpha composition");
        var colors = new byte[][] { [255,0,0,255],[0,255,0,255],[0,0,255,255],[255,255,255,255] };
        var channels = Enumerable.Range(0,4).Select(c => texture with { Channel=c,Width=1,Height=1,Pixels=colors[c] }).ToArray();
        var all = await Play(Shader("(texture(iChannel0,vec2(0))+texture(iChannel1,vec2(0))+texture(iChannel2,vec2(0))+texture(iChannel3,vec2(0)))*0.25"),channels);
        await Expect(128,128,128,"Four independent channel bindings coexist with the compositor");
        Check(_preview.ResidentShaderTextures == 4 && _outputSurface!.ResidentShaderTextures == 4,"Only the active shader retains channel GPU textures");
        await Play(Shader("vec4(iChannelResolution[3].xy,1.0-iChannelTime[3],1.0)"),channels);
        await Expect(255,255,255,"Channel resolution and static channel time reach shaders");
        _engine.StopAll(); await _preview.ProbeAsync(); await _outputSurface!.ProbeAsync();
        Check(_preview.ResidentShaderTextures == 0 && _outputSurface.ResidentShaderTextures == 0,"Stopping releases channel textures on both GL contexts");
        await _preview.CaptureThumbnailAsync(all,default);
        Check(_preview.ResidentShaderTextures == 0,"Inactive textured thumbnails release their temporary channel textures");

        const string origin = "https://www.shadertoy.com/view/Xx9012";
        var dialog = new ShadertoyImportWindow("Texture import fixture",origin);
        var submission = dialog.ShowDialog<ShadertoyImportOptions?>(this); await Task.Delay(40);
        dialog.Source.Text = Shader("texture(iChannel0,p/iResolution.xy)");
        dialog.Textures.Paths[0].Text = Path.Combine(directory,"demo-image.png");
        dialog.Textures.Nearest[0].IsChecked = true; dialog.Textures.Repeat[0].IsChecked = false; dialog.Textures.Flip[0].IsChecked = false;
        dialog.Textures.Attribution[0].Text = "Original generated test image · MIT";
        dialog.GetVisualDescendants().OfType<Expander>().Single().IsExpanded = true;
        await Task.Delay(80);
        dialog.GetVisualDescendants().OfType<ScrollViewer>().First().Offset = new Vector(0,350); await Task.Delay(40);
        using (var image = new RenderTargetBitmap(new PixelSize((int)dialog.Bounds.Width,(int)dialog.Bounds.Height),new Vector(96,96)))
        { image.Render(dialog); image.Save(Path.Combine(directory,"shader-textures.png"),PngBitmapEncoderOptions.Default); }
        dialog.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Import shader").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var request = await submission;
        Check(request?.Textures is [{ Channel:0,Nearest:true,Repeat:false,FlipY:false }] && request.Textures[0].Attribution.Contains("MIT"),
            "Texture dialog submits local image sampler settings and attribution without an API key");
        var importer = new ShadertoyImporter(new ShadertoyApiSource(),Path.Combine(directory,"texture-import-"+Guid.NewGuid().ToString("N")));
        await ImportShadertoy(_engine.Project,layer.Id,0,request!,importer);
        var imported = layer.Clips[0]!;
        Check(imported.OriginUrl == origin && ShaderAsset.IsBundle(imported.Source) && layer.ActiveClip is null,"Manual texture import publishes a bundle without automatic playback");
        _engine.Execute(new(ControlAction.LaunchClip,layer.Id)); await Expect(119,231,187,"Imported local image texture renders through the complete UI import path");
        RestoreEdit(false); Check(File.Exists(imported.Source) && layer.ActiveClip is null,"Undo retains textured shader bundle without restoring stopped playback");
        RestoreEdit(true); Check(layer.Clips[0]!.Id == imported.Id && File.Exists(imported.Source),"Redo restores the same textured placement and local bundle");
        checks["Shader texture screenshot"] = "shader-textures.png";
    }
}
