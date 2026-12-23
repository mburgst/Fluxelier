using System.Diagnostics;
using Avalonia.Controls;
using VideoMixer.Core;
using VideoMixer.Desktop.Rendering;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyGradientMap(Dictionary<string,object> checks,string directory)
    {
        void Check(bool condition,string name)
        {
            if (!condition) throw new IOException("Gradient map: " + name);
            checks[name] = true;
        }

        var path = Path.Combine(directory,"gradient-map-fixture.frag");
        await File.WriteAllTextAsync(path, """
            void mainImage(out vec4 c, in vec2 p) {
                float band = floor(p.x * 6.0 / iResolution.x);
                float gray = min(band * .25, 1.0);
                float alpha = band == 2.0 ? .5 : band >= 5.0 ? 0.0 : 1.0;
                c = vec4(vec3(gray), alpha);
            }
            """);
        var engine = new MixerEngine(new(1,2));
        using var media = new MediaPool();
        var preview = new MixerSurface(engine,media,Stopwatch.StartNew()) { Width = 240, Height = 135 };
        var output = new MixerSurface(engine,media,Stopwatch.StartNew()) { Width = 384, Height = 216 };
        var window = new Window { Width = 660, Height = 260, Content = Ui.Row(preview,output) };
        var layer = engine.Project.Layers[0];
        engine.SetClip(layer.Id,0,MediaImport.FromFile(path));
        engine.Execute(new(ControlAction.LaunchClip,layer.Id,0));
        var clip = layer.ActiveClip!;
        var address = new EffectAddress(EffectScope.Clip,layer.Id,clip.Id);
        var effect = engine.AddEffect(address,EffectKind.GradientMap)!;
        effect.Amount = 1;
        foreach (var (key,value) in new (string,int)[]
        {
            ("shadowRed",1), ("shadowGreen",0), ("shadowBlue",0),
            ("midRed",0), ("midGreen",1), ("midBlue",0),
            ("highlightRed",0), ("highlightGreen",0), ("highlightBlue",1)
        })
            if (!EffectParameters.Set(effect,key,value)) throw new IOException("Missing gradient parameter " + key);
        var marker = engine.AddEffect(address,EffectKind.Invert)!;
        marker.Enabled = false;
        var revision = layer.PlaybackRevision;
        var edits = engine.UndoCount;

        window.Show(this);
        try
        {
            foreach (var (surface,name) in new[] { (preview,"preview"),(output,"output") })
            {
                var frame = await surface.CaptureEffectInputAsync(marker.Id,CancellationToken.None);
                Check(surface.RenderError is null && surface.LastEffectPasses == 1 &&
                    Matches(frame,0,255,0,0,255) && Matches(frame,1,128,128,0,255) &&
                    Matches(frame,2,0,128,0,128) && Matches(frame,3,0,128,127,255) &&
                    Matches(frame,4,0,0,255,255) && Matches(frame,5,0,0,0,0),
                    $"Gradient map interpolates three colors and preserves alpha in one pass · {name}");
            }

            var midpoint = new ControlTarget(ControlAction.EffectParameter,EffectId:effect.Id,ParameterKey:"midpoint");
            const double quarter = (.25 - .05) / .9;
            engine.EditEffect(midpoint,quarter);
            Check(effect.Parameter("midpoint") == quarter && engine.UndoCount == edits + 1 && layer.PlaybackRevision == revision,
                "Gradient midpoint edit retains the live clip and records one undo step");
            var shifted = await preview.CaptureEffectInputAsync(marker.Id,CancellationToken.None);
            Check(Matches(shifted,1,0,255,0,255),"Gradient midpoint moves the middle color stop");

            var presetPath = Path.Combine(directory,"gradient-map.vfx.json");
            await EffectPresetStorage.SaveAsync(presetPath,EffectPreset.Capture("Gradient map fixture",[effect],true));
            var preset = await EffectPresetStorage.LoadAsync(presetPath);
            var sessionPath = Path.Combine(directory,"gradient-map.mix.json");
            await ProjectStorage.SaveAsync(sessionPath,engine.Project);
            var restored = await ProjectStorage.LoadAsync(sessionPath,engine.Limits);
            var savedEffect = restored.Layers[0].Clips[0]!.Effects[0];
            Check(preset.Instantiate() is [var presetEffect] && presetEffect.Kind == EffectKind.GradientMap &&
                presetEffect.Parameter("midpoint") == quarter && presetEffect.Parameter("highlightBlue") == 1 &&
                savedEffect.Id == effect.Id && savedEffect.Kind == EffectKind.GradientMap &&
                savedEffect.Parameter("midpoint") == quarter && savedEffect.Parameter("shadowRed") == 1,
                "Gradient map palette and midpoint roundtrip through the session and preset files");

            effect.Mix = 0;
            var dry = await preview.CaptureEffectInputAsync(marker.Id,CancellationToken.None);
            Check(Matches(dry,1,64,64,64,255) && Matches(dry,2,64,64,64,128) && preview.LastEffectPasses == 0,
                "Gradient map zero wet mix restores the original and skips the pass");

            var looks = EffectPresetCatalog.All.Where(p => p.Effects.Any(stage => stage.Kind == EffectKind.GradientMap)).ToArray();
            var fingerprints = new HashSet<ulong>();
            foreach (var look in looks)
            {
                Check(engine.ApplyEffectPreset(address,look),$"Apply {look.Name} through the preset route");
                var sample = await preview.ProbeAsync();
                Check(preview.LastEffectPasses == 1 && preview.RenderError is null && sample.Brightness > 0,
                    $"Render {look.Name} in one pass");
                fingerprints.Add(sample.Fingerprint);
            }
            Check(looks.Length == 2 && fingerprints.Count == looks.Length,"Built-in gradient presets render distinct palettes");
        }
        finally { window.Close(); engine.StopAll(); }

        static bool Matches(ThumbnailPixels frame,int band,int red,int green,int blue,int alpha)
        {
            var x = (band * 2 + 1) * frame.Width / 12;
            var offset = (frame.Height / 2 * frame.Width + x) * 4;
            return Math.Abs(frame.Rgba[offset] - red) <= 3 && Math.Abs(frame.Rgba[offset + 1] - green) <= 3 &&
                Math.Abs(frame.Rgba[offset + 2] - blue) <= 3 && Math.Abs(frame.Rgba[offset + 3] - alpha) <= 3;
        }
    }
}
