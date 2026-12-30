using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    /// <summary>Text, color and imported shaders as clips: their settings in the Clip tab and the picture that follows.</summary>
    private async Task VerifyGenerators(Dictionary<string, object> checks, string directory)
    {
        void Check(bool ok, string name, object? detail = null)
        {
            if (!ok) throw new IOException($"Generators: {name} {detail}");
            checks[name] = true;
        }
        async Task Wait(Func<bool> ready, string name)
        {
            for (var tries = 0; tries < 200 && !ready(); tries++) await Task.Delay(25);
            Check(ready(), name, _status.Text);
        }
        async Task Capture(string file)
        {
            await Task.Delay(150);
            using var bitmap = new RenderTargetBitmap(new PixelSize((int)Bounds.Width, (int)Bounds.Height), new Vector(96, 96));
            bitmap.Render(this);
            bitmap.Save(Path.Combine(directory, file), PngBitmapEncoderOptions.Default);
            checks[file] = file;
        }

        var state = (WindowState, Width, Height);
        try
        {
            _engine.Load(new MixerEngine().Project);
            WindowState = WindowState.Normal;
            (Width, Height) = (1100, 720);
            await Task.Delay(120);
            var layer = _engine.Project.Layers[0];
            Select(layer.Id, 0, launch: false);

            AddGenerator(GeneratorCatalog.Color);
            var color = layer.Clips[0]!;
            await Task.Delay(80);
            Check(_inspector is { IsVisible: true, SelectedIndex: ClipTab } && _colorCard.IsVisible && !_textCard.IsVisible && !_clipPlaybackCard.IsVisible, "A new color clip opens its own settings");
            Launch(layer, 0);
            _engine.ClearHistory();
            _colorClip.Picker.Hex.Text = "#2040C0";
            var plain = await _preview.ProbeAsync();
            Check(color.Fill?.Color == 0x2040C0 && Math.Abs(plain.Red - 32) < 3 && Math.Abs(plain.Green - 64) < 3 && Math.Abs(plain.Blue - 192) < 3, "The picture follows the chosen color", plain);
            _engine.SetColorFill(layer.Id, color, new(0xFF0000, 0x0000FF, FillShape.Linear, 90));
            await Task.Delay(60);
            var (top, bottom) = (await _preview.ProbeAtAsync(.5, .04), await _preview.ProbeAtAsync(.5, .96));
            Check(top.Red > 230 && top.Blue < 25 && bottom.Blue > 230 && bottom.Red < 25 && _colorClip.Shape.SelectedIndex == 1, "Two colors change from the top to the bottom", new { top, bottom });
            var beforeSwap = _engine.UndoCount;
            SmokeClick(SmokeButton(_colorClip, "Swap stops"));
            var swapped = await _preview.ProbeAtAsync(.5, .04);
            Check(color.Fill is { Color: 0x0000FF, Second: 0xFF0000, Shape: FillShape.Linear, Angle: 90 } &&
                _colorClip.Picker.Hex.Text == "#0000FF" && swapped.Blue > 230 && swapped.Red < 25 &&
                _engine.UndoCount == beforeSwap + 1, "Swap stops keeps the direction and updates the picker and picture");
            Check(_engine.Undo() && color.Fill is { Color: 0xFF0000, Second: 0x0000FF }, "One undo restores both stops");
            await SmokeCapture(_colorCard, Path.Combine(directory, "color-stops.png"));
            checks["color-stops.png"] = "color-stops.png";
            _engine.SetColorFill(layer.Id, color, new(0x00FF00, 0x000000, FillShape.Round));
            var (middle, corner) = (await _preview.ProbeAtAsync(.5, .5), await _preview.ProbeAtAsync(.02, .02));
            Check(middle.Green > 240 && corner.Green < 20, "A round change starts in the middle", new { middle, corner });
            await Capture("color-clip.png");

            AddGenerator(GeneratorCatalog.Text);
            var text = layer.Clips[1]!;
            await Wait(() => _textClip.TextField.IsKeyboardFocusWithin, "A new text clip waits for its text");
            Check(_textCard.IsVisible && !_colorCard.IsVisible && _textClip.TextField.SelectedText == "Your text", "The example text is selected", _textClip.TextField.SelectedText);
            _engine.ClearHistory();
            async Task Type(string typed) { _textClip.TextField.Text = typed; await Task.Delay(30); }
            foreach (var typed in new[] { "F", "Flux", "Fluxelier\nlive" }) await Type(typed);
            Check(text.TitleGraphic is { Lines: ["Fluxelier", "live"] } && _engine.UndoCount == 1, "Typing changes the clip in one step", _engine.UndoCount);
            await Type("");
            Check(text.TitleGraphic!.Text == "Fluxelier\nlive", "An empty field keeps the last text");
            await Type("Fluxelier\nlive");
            await Wait(() => _thumbnails.Get(text.Id) is not null, "The clip shows its text in the matrix");

            Launch(layer, 1);
            var box = await _preview.ProbeAtAsync(.02, .02);
            Check(_preview.RenderError is null && box.Red + box.Green + box.Blue < 6, "The picture around the text stays empty", box);
            var still = await _preview.ProbeAsync();
            await Task.Delay(120);
            Check(still.Fingerprint == (await _preview.ProbeAsync()).Fingerprint && _preview.TitleDrawings > 0, "A still text stands still", still);
            var drawings = _preview.TitleDrawings;
            void Change(TitleGraphic next) => Check(_engine.SetTitleGraphic(layer.Id, text, text.TitleGraphic, next), "The clip accepts " + next.Motion + " " + next.Look);
            Change(text.TitleGraphic! with { MotionSeconds = 2.4, MotionLoop = true });
            foreach (var motion in Enum.GetValues<TitleMotion>().Where(motion => motion != TitleMotion.Still))
            {
                Change(text.TitleGraphic! with { Motion = motion, Look = TitleLook.Outline, Color = 0xFFFFFF });
                Launch(layer, 1);
                await Task.Delay(motion is TitleMotion.Ticker or TitleMotion.Credits ? 900 : 90);
                var early = await _preview.ProbeAsync();
                await Task.Delay(180);
                var late = await _preview.ProbeAsync();
                Check(_preview.RenderError is null && early.Fingerprint != late.Fingerprint, "The text moves: " + motion, new { early, late });
            }
            Check(_preview.TitleDrawings - drawings <= 10, "Moving letters are not drawn again and again", _preview.TitleDrawings - drawings);
            Change(text.TitleGraphic! with { Motion = TitleMotion.Still, Look = TitleLook.Box, X = .3, Size = .5 });
            await Task.Delay(80);
            async Task<double> Letters(params double[] places)
            {
                var light = 0d;
                foreach (var place in places) light += (await _preview.ProbeAtAsync(place, .455)).Brightness;
                return light;
            }
            var (moved, empty) = (await Letters(.72, .75, .78, .81, .84, .87), await Letters(.2, .3, .4, .5, .6));
            Check(moved > 20 && empty < moved / 3, "Size and place move the text", new { moved, empty });
            await Capture("text-clip.png");
            void ChooseMotion(TitleMotion motion) => _textClip.Motion.SelectedItem =
                _textClip.Motion.Items.OfType<ComboBoxItem>().Single(item => Equals(item.Tag, motion));
            ValueBar Bar(string label) => _textClip.GetVisualDescendants().OfType<ValueBar>().Single(bar => bar.Label == label);
            ChooseMotion(TitleMotion.ScaleDown);
            var loop = _textClip.GetVisualDescendants().OfType<CheckBox>().Single(box => Equals(box.Content, "Loop"));
            var duration = Bar("Duration");
            var scale = Bar("End scale");
            Check(loop.IsVisible && duration.IsVisible && scale.IsVisible && !Bar("Speed").IsVisible, "Scale controls replace speed");
            duration.Value = duration.Parse("1.8")!.Value;
            scale.Value = scale.Parse("35")!.Value;
            loop.IsChecked = false;
            Check(text.TitleGraphic is { Motion: TitleMotion.ScaleDown, MotionLoop: false, MotionScale: .35, MotionSeconds: 1.8 },
                "Duration, scale and one-shot playback reach the text clip", text.TitleGraphic);
            ChooseMotion(TitleMotion.Wave);
            Check(!loop.IsVisible && !duration.IsVisible && !scale.IsVisible && Bar("Speed").IsVisible, "Wave brings back the speed control");
            ChooseMotion(TitleMotion.Bounce);
            loop.IsChecked = true;
            Check(scale.Label == "Start scale" && text.TitleGraphic is { Motion: TitleMotion.Bounce, MotionLoop: true, MotionScale: .35 },
                "Bounce starts small and can loop");
            var style = text.TitleGraphic!;
            var edits = _engine.UndoCount;
            SmokeClick(SmokeButton(_textClip, "Copy style"));
            Check(_engine.UndoCount == edits, "Copy style leaves the set untouched");
            await SmokeCapture(_textCard, Path.Combine(directory, "title-motion.png"));
            checks["title-motion.png"] = "title-motion.png";

            var revision = layer.PlaybackRevision;
            SmokeClick(SmokeButton(_textClip, "Reset"));
            Check(text.TitleGraphic == new TitleGraphic(style.Text, style.Subtitle, style.Seconds) &&
                layer.PlaybackRevision == revision && _engine.UndoCount == edits + 1, "Reset preserves the text and playback");
            Check(_engine.Undo() && text.TitleGraphic == style, "Undo restores all style fields");
            Change(new TitleGraphic("Encore", "Friday night"));
            edits = _engine.UndoCount;
            SmokeClick(SmokeButton(_textClip, "Paste style"));
            Check(text.TitleGraphic == (style with { Text = "Encore", Subtitle = "Friday night" }) &&
                layer.PlaybackRevision == revision && _engine.UndoCount == edits + 1, "Paste transfers motion without changing either line");
            Check(_engine.Undo() && text.TitleGraphic == new TitleGraphic("Encore", "Friday night"), "One undo restores the entire previous style");

            AddGenerator(GeneratorCatalog.Countdown);
            await Task.Delay(120);
            Check(layer.Clips[2] is { Source: GeneratorCatalog.Countdown } && _textClip.Motion.ItemCount == 2, "A countdown only offers the motions that it can show");

            var countdown = layer.Clips[2]!;
            var timer = new TitleGraphic("Doors open", Seconds: 187) { Motion = TitleMotion.Beat };
            Check(_engine.SetTitleGraphic(layer.Id, countdown, countdown.TitleGraphic, timer), "Set the countdown before copying a style");
            SmokeClick(SmokeButton(_textClip, "Paste style"));
            Check(countdown.TitleGraphic is { Text: "Doors open", Seconds: 187, Motion: TitleMotion.Beat } pasted &&
                pasted.Size == style.Size && pasted.X == style.X && !duration.IsVisible,
                "A countdown keeps its own time and motion when the copied motion is unavailable");
            SmokeClick(SmokeButton(_textClip, "Reset"));
            Check(countdown.TitleGraphic == new TitleGraphic("Doors open", Seconds: 187), "Reset keeps countdown content");

            var folder = Directory.CreateDirectory(Path.Combine(directory, "isf")).FullName;
            await File.WriteAllTextAsync(Path.Combine(folder, "Halves.fs"), """
                /*{ "ISFVSN": "2", "INPUTS": [
                    { "NAME": "edge", "TYPE": "point2D", "DEFAULT": [0.5, 0.5], "MIN": [0, 0], "MAX": [1, 1] },
                    { "NAME": "tint", "TYPE": "color", "DEFAULT": [0, 0.5, 1, 1] } ] }*/
                void main() { if (isf_FragNormCoord.x > edge.x) discard; gl_FragColor = tint; }
                """);
            await File.WriteAllTextAsync(Path.Combine(folder, "Swap.fs"), """
                /*{ "ISFVSN": "2", "INPUTS": [ { "NAME": "inputImage", "TYPE": "image" } ] }*/
                varying vec2 place;
                void main() { gl_FragColor = IMG_NORM_PIXEL(inputImage, place).bgra; }
                """);
            await File.WriteAllTextAsync(Path.Combine(folder, "Swap.vs"), "varying vec2 place; void main() { isf_vertShaderInit(); place = vec2(1.0 - isf_FragNormCoord.x, isf_FragNormCoord.y); }");
            await File.WriteAllTextAsync(Path.Combine(folder, "Broken.fs"), "/*{ \"INPUTS\": [] }*/ void main() { gl_FragColor = missing; }");
            await ImportPaths([.. new[] { "Halves.fs", "Broken.fs" }.Select(name => Path.Combine(folder, name))], layer.Id, 4);
            var halves = layer.Clips[4]!;
            Check(halves.Name == "Halves" && layer.Clips.ElementAtOrDefault(5) is null && _status.Text!.Contains("Broken", StringComparison.Ordinal), "An ISF shader becomes a clip, a broken one is left out", _status.Text);
            await Wait(() => _inspector.SelectedIndex == EffectsTab && _effectRack.GetVisualDescendants().OfType<ValueBar>().Any(bar => bar.Label == "edge · X"), "Its controls open in the Effects tab");
            await Wait(() => _thumbnails.Get(halves.Id) is not null, "The shader has a picture in the matrix");
            Launch(layer, 4);
            var (left, right) = (await _preview.ProbeAtAsync(.25, .5), await _preview.ProbeAtAsync(.75, .5));
            Check(_preview.RenderError is null && Math.Abs(left.Green - 127) < 4 && left.Blue > 250 && right.Blue < 3, "The shader draws with its controls", new { left, right, _preview.RenderError });

            var above = _engine.Project.Layers[1];
            await ImportPaths([Path.Combine(folder, "Swap.fs")], above.Id, 0);
            Check(above.Clips[0] is { } swap && GeneratorCatalog.IsAdjustment(swap), "A shader that needs a picture becomes an adjustment clip");
            Launch(above, 0);
            (left, right) = (await _preview.ProbeAtAsync(.25, .5), await _preview.ProbeAtAsync(.75, .5));
            Check(_preview.RenderError is null && left.Red < 3 && right.Red > 250 && Math.Abs(right.Green - 127) < 4, "It changes the layers below with its own coordinates", new { left, right, _preview.RenderError });
            Select(layer.Id, 4, launch: false);
            ShowInspector(ClipTab);
            await Task.Delay(80);
            Check(!_colorCard.IsVisible && Equals(_clipFx.Content, "Shader controls"), "The Clip tab leads to the controls of the shader", _clipFx.Content);
            await Capture("isf-clip.png");

            var panel = _engine.Project.Layers[2];
            var source = Path.Combine(folder, "Split.frag");
            var invalid = Path.Combine(folder, "Invalid.glsl");
            await File.WriteAllTextAsync(source, """
                #version 300 es
                precision mediump float;
                uniform vec2 u_resolution;
                uniform float brightness = 0.25;
                uniform vec3 tint = vec3(1.0, 0.5, 0.25);
                in vec2 v_texcoord;
                layout(location = 0) out vec4 picture;
                void main() {
                    // Probe positions are in the fitted preview. Paint constant halves in canvas coordinates.
                    float x = gl_FragCoord.x / u_resolution.x;
                    float a = mix(0.25, 0.75, step(0.5, v_texcoord.x));
                    float b = mix(0.25, 0.75, step(0.5, x));
                    picture = abs(x - v_texcoord.x) < 0.003 ? vec4(tint.r * brightness, a, b, 1.0) : vec4(1.0);
                }
                """);
            await File.WriteAllTextAsync(invalid, "void main() { gl_FragColor = missing; }");
            await ImportPaths([source, invalid], panel.Id, 0);
            Check(panel.Clips[0]?.Effects[0].Isf is { FromGlsl: true, NeedsImage: false } && panel.Clips[1] is null &&
                _status.Text!.Contains("Invalid", StringComparison.Ordinal), "Only a compiled GLSL fragment reaches the matrix", _status.Text);
            ValueBar? Brightness() => _effectRack.GetVisualDescendants().OfType<ValueBar>().SingleOrDefault(bar => bar.Label == "brightness");
            await Wait(() => _inspector.SelectedIndex == EffectsTab && Brightness()?.IsEffectivelyVisible == true, "GLSL uniforms open in the effect inspector");
            Launch(panel, 0);
            (left, right) = (await _preview.ProbeAtAsync(.25, .5), await _preview.ProbeAtAsync(.75, .5));
            Check(_preview.RenderError is null && Math.Abs(left.Red - 64) < 4 && Math.Abs(left.Green - 64) < 4 &&
                Math.Abs(right.Green - 191) < 4 && Math.Abs(left.Blue - 64) < 4 && Math.Abs(right.Blue - 191) < 4,
                "GLSL uses its default value, normalized coordinates and resolution", new { left, right, _preview.RenderError });
            var panelRevision = panel.PlaybackRevision;
            var brightness = Brightness()!;
            Check(brightness.Format(brightness.Value) == .25.ToString("0.####") &&
                brightness.Parse("0,12345") == .12345 && brightness.Parse("0.12345") == .12345 &&
                brightness.Parse("-1") == 0 && brightness.Parse("2") == 1, "GLSL controls display fractions and accept precise typed values");
            brightness.Value = brightness.Parse("0.75")!.Value;
            _engine.EndEditGroup();
            var brighter = await _preview.ProbeAtAsync(.25, .5);
            Check(Math.Abs(brighter.Red - 191) < 4 && panel.PlaybackRevision == panelRevision, "Changing an imported control keeps playback", brighter);
            Check(_engine.Undo() && Math.Abs((await _preview.ProbeAtAsync(.25, .5)).Red - 64) < 4,
                "Undo restores the GLSL uniform");
            ShowInspector(ClipTab);
            Check(Equals(_clipFx.Content, "GLSL controls") && _clipState.Text!.Contains("GLSL"), "The clip identifies the embedded GLSL generator");
            SmokeClick(_clipFx);
            await Wait(() => _effectRack.GetVisualDescendants().OfType<TextBlock>().Any(label =>
                label.IsEffectivelyVisible && label.Text == "GLSL · Generator · Saved in set"), "The shader card identifies the saved source");
            var card = _effectRack.GetVisualDescendants().OfType<TextBlock>()
                .Single(label => label.Text == "GLSL · Generator · Saved in set").GetVisualAncestors().OfType<Border>().First();
            await SmokeCapture(card, Path.Combine(directory, "glsl-controls.png"));
            checks["glsl-controls.png"] = "glsl-controls.png";

            var filterLayer = _engine.Project.Layers[3];
            var filterFile = Path.Combine(folder, "Flip.glsl");
            await File.WriteAllTextAsync(filterFile, """
                #ifdef GL_ES
                precision highp float;
                #endif
                varying vec2 uv;
                uniform sampler2D u_tex0;
                void main(void) { gl_FragColor = texture2D(u_tex0, vec2(1.0 - uv.x, uv.y)); }
                """);
            await ImportPaths([filterFile], filterLayer.Id, 0);
            Check(filterLayer.Clips[0] is { } adjusted && GeneratorCatalog.IsAdjustment(adjusted), "GLSL with one image becomes an adjustment clip", _status.Text);
            Launch(filterLayer, 0);
            (left, right) = (await _preview.ProbeAtAsync(.25, .5), await _preview.ProbeAtAsync(.75, .5));
            Check(_preview.RenderError is null && Math.Abs(left.Green - 191) < 4 && Math.Abs(right.Blue - 64) < 4,
                "GLSL samples the layers below using legacy texture coordinates", new { left, right, _preview.RenderError });
        }
        finally
        {
            (WindowState, Width, Height) = state;
            ShowInspector(ClipTab);
        }

        void Launch(LayerState owner, int slot) => _engine.Execute(new(ControlAction.LaunchClip, owner.Id, slot));
    }
}
