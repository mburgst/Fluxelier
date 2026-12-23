using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyColorReplace(Dictionary<string, object> checks, string directory)
    {
        void Check(bool success, string name, Rendering.FrameProbe? pixel = null)
        {
            if (!success) throw new IOException("Color Replace: " + name + (pixel is null ? "" :
                $" (RGB {pixel.Red:F1}, {pixel.Green:F1}, {pixel.Blue:F1})"));
            checks[name] = true;
        }
        async Task Wait(Func<bool> ready)
        {
            for (var attempt = 0; attempt < 200 && !ready(); attempt++) await Task.Delay(25);
            if (!ready()) throw new TimeoutException("Color Replace editor did not become ready.");
        }
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        var path = Path.Combine(directory, "color-replace-input.frag");
        await File.WriteAllTextAsync(path, """
            void mainImage(out vec4 c, in vec2 p) {
                float x = p.x / iResolution.x;
                c = x < .25 ? vec4(0,1,1,1) : x < .5 ? vec4(0,.75,1,1) : x < .75 ? vec4(1,1,0,1) : vec4(0,1,1,.5);
            }
            """);
        var fixture = new MixerEngine();
        var layer = fixture.Project.Layers[0];
        var clip = new ClipDefinition { Name = "Color Replace fixture", Kind = SourceKind.Shader, Source = path };
        fixture.SetClip(layer.Id, 0, clip);
        var address = new EffectAddress(EffectScope.Clip, layer.Id, clip.Id);
        fixture.AddEffect(address, EffectKind.Invert);
        _engine.Load(fixture.Project);
        Select(layer.Id, 0, true);
        OpenEffectInspector(EffectScope.Clip);
        var catalog = (Flyout)_effectRack.CatalogButton.Flyout!;
        catalog.ShowAt(_effectRack.CatalogButton);
        var form = (Control)catalog.Content!;
        var search = form.GetVisualDescendants().OfType<TextBox>().Single(box => box.PlaceholderText == "Find an effect…");
        var choices = form.GetVisualDescendants().OfType<ComboBox>().Single(box => AutomationProperties.GetName(box) == "Effect to add");
        search.Text = "color replace";
        var add = form.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "+ Add"));
        await Wait(() => choices.SelectedItem is EffectDescriptor { Kind: EffectKind.ColorReplace } && add.IsEnabled);
        Click(add);
        search.Text = "";
        var effect = _engine.EffectsAt(address)!.Single(stage => stage.Kind == EffectKind.ColorReplace);
        var anchor = _engine.AddEffect(address, EffectKind.Invert)!;
        _engine.Execute(new(ControlAction.EffectEnabled, EffectId: anchor.Id));
        _engine.ClearHistory();
        var revision = layer.PlaybackRevision;

        async Task<EffectColorWindow> OpenPicker(string label)
        {
            await Wait(() => _effectRack.GetVisualDescendants().OfType<Button>().Any(button => AutomationProperties.GetName(button) == label));
            Click(_effectRack.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == label));
            await Wait(() => OwnedWindows.OfType<EffectColorWindow>().Any(window => window.Snapshot is not null));
            return OwnedWindows.OfType<EffectColorWindow>().Single();
        }
        var source = await OpenPicker("Source color");
        await Wait(() => source.SnapshotImage.Bounds.Width > 0);
        var pixels = source.Snapshot!;
        var bounds = source.SnapshotImage.Bounds;
        var scale = Math.Min(bounds.Width / pixels.Width, bounds.Height / pixels.Height);
        Check(source.Pick(new(bounds.Width / 2 - pixels.Width * scale * .375, bounds.Height / 2)) &&
            source.Draft == new RgbColor(255, 0, 0), "Source pipette reads the color after the preceding Invert stage");
        Check(_engine.UndoCount == 0 && RgbColor.FromEffect(effect) == new RgbColor(0, 255, 0), "Pipette only edits a draft until Apply");
        Click(source.ApplyButton);
        await Wait(() => !_editingEffectColor);
        Check(_engine.UndoCount == 1 && RgbColor.FromEffect(effect) == new RgbColor(255, 0, 0), "Source color commits as one edit");

        var replacement = await OpenPicker("Replacement color");
        replacement.Hex.Text = "#00FF00";
        replacement.Close();
        await Wait(() => !_editingEffectColor);
        Check(_engine.UndoCount == 1 && RgbColor.FromEffect(effect, EffectColorSlot.Replacement) == new RgbColor(255, 0, 255),
            "Cancel discards the replacement color draft");
        replacement = await OpenPicker("Replacement color");
        replacement.Hex.Text = "#00FF00";
        Click(replacement.ApplyButton);
        await Wait(() => !_editingEffectColor);
        Check(_engine.UndoCount == 2 && RgbColor.FromEffect(effect, EffectColorSlot.Replacement) == new RgbColor(0, 255, 0) &&
            layer.PlaybackRevision == revision, "Replacement color commits independently without restarting the clip");

        void Set(string? key, double value) => _engine.Execute(new(ControlAction.EffectParameter, EffectId: effect.Id, ParameterKey: key), value);
        async Task Expect(double x, double r, double g, double b, string name)
        {
            foreach (var (surface, label) in new[] { (_preview, "preview"), (_outputSurface!, "output") })
            {
                var pixel = await ProbeProgramPicture(surface, x);
                Check(surface.RenderError is null && Math.Abs(pixel.Red - r * 255) < 4 && Math.Abs(pixel.Green - g * 255) < 4 &&
                    Math.Abs(pixel.Blue - b * 255) < 4, $"{name} · {label}", pixel);
            }
        }
        Set(null, 0);
        Set("softness", 0);
        await Expect(.125, 0, 1, 0, "A zero-tolerance match takes the exact replacement color");
        await Expect(.375, 1, .25, 0, "A nearby shade stays original outside a hard match");
        await Expect(.625, 0, 0, 1, "An unrelated color stays original");
        var sample = await _preview.CaptureEffectInputAsync(anchor.Id, CancellationToken.None);
        var index = ((sample.Height / 2) * sample.Width + sample.Width * 7 / 8) * 4;
        Check(sample.Rgba[index] == 0 && sample.Rgba[index + 1] is >= 126 and <= 129 && sample.Rgba[index + 2] == 0 &&
            sample.Rgba[index + 3] is >= 126 and <= 129, "Replacing a half-transparent pixel preserves alpha and premultiplication");

        Set(null, .08);
        Set("softness", .12);
        var t = (64 / (255 * Math.Sqrt(3)) - .08) / .12;
        var original = t * t * (3 - 2 * t);
        await Expect(.375, original, 1 - original * .75, 0, "Feather transitions gradually between replacement and original");
        Set(null, .17);
        Set("softness", 0);
        await Expect(.375, 0, 1, 0, "Higher tolerance includes the nearby shade");
        _engine.Execute(new(ControlAction.EffectMix, EffectId: effect.Id), .25);
        await Expect(.125, .75, .25, 0, "Wet/dry blends the selected color without changing alpha");
        _engine.Execute(new(ControlAction.EffectMix, EffectId: effect.Id), 0);
        await Expect(.125, 1, 0, 0, "Zero wet/dry bypasses the replacement");
    }
}
