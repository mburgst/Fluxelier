using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using SkiaSharp;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyDisplacement(Dictionary<string, object> checks, string directory)
    {
        void Check(bool success, string name)
        {
            if (!success) throw new IOException("Displacement test: " + name);
            checks[name] = true;
        }
        async Task Wait(Func<bool> ready)
        {
            for (var attempt = 0; attempt < 160 && !ready(); attempt++) await Task.Delay(25);
            if (!ready()) throw new TimeoutException("The displacement inspector did not become ready.");
        }
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        var fixture = new MixerEngine();
        var layer = fixture.Project.Layers[0];
        var source = Path.Combine(directory, "displacement-gradient.frag");
        await File.WriteAllTextAsync(source, "void mainImage(out vec4 c, in vec2 p) { c=vec4(p/iResolution.xy,0.0,0.5); }");
        var clip = new ClipDefinition { Name = "Displacement gradient", Kind = SourceKind.Shader, Source = source };
        fixture.SetClip(layer.Id, 0, clip);
        _engine.Load(fixture.Project);
        Select(layer.Id, 0, true);
        OpenEffectInspector(EffectScope.Clip);

        var address = new EffectAddress(EffectScope.Clip, layer.Id, clip.Id);
        var catalog = (Flyout)_effectRack.CatalogButton.Flyout!;
        catalog.ShowAt(_effectRack.CatalogButton);
        var form = (Control)catalog.Content!;
        var search = form.GetVisualDescendants().OfType<TextBox>().Single(box => box.PlaceholderText == "Find an effect…");
        var add = form.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "+ Add"));
        var choices = form.GetVisualDescendants().OfType<ComboBox>().Single(box => AutomationProperties.GetName(box) == "Effect to add");
        search.Text = "displacement";
        await Wait(() => choices.SelectedItem is EffectDescriptor { Kind: EffectKind.Displacement } && add.IsEnabled);
        Click(add);
        search.Text = "";
        var effect = _engine.EffectsAt(address)!.Single();
        var anchor = _engine.AddEffect(address, EffectKind.Invert)!;
        _engine.Execute(new(ControlAction.EffectEnabled, EffectId: anchor.Id));
        var revision = layer.PlaybackRevision;
        var surfaces = new[] { (_preview, "preview"), (_outputSurface!, "output") };
        var oldTop = await Task.WhenAll(surfaces.Select(item => item.Item1.ProbeAtAsync(.25, .25)));
        var oldBottom = await Task.WhenAll(surfaces.Select(item => item.Item1.ProbeAtAsync(.25, .75)));
        var oldRight = await Task.WhenAll(surfaces.Select(item => item.Item1.ProbeAtAsync(.75, .5)));
        Check(effect.DisplacementMap is null && surfaces.All(item => item.Item1.LastEffectPasses == 0), "An unconfigured map passes the input through");

        var imagePath = Path.Combine(directory, "displacement-red-green.png");
        using (var bitmap = new SKBitmap(12, 12, isOpaque: false))
        {
            for (var y = 0; y < bitmap.Height; y++)
                for (var x = 0; x < bitmap.Width; x++)
                    bitmap.SetPixel(x, y, x >= 6 ? SKColors.Transparent : y < 6 ? new(255, 128, 0) : new(128, 255, 0));
            using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            await using var file = File.Create(imagePath);
            png.SaveTo(file);
        }
        _engine.ClearHistory();
        Check(await LoadDisplacementImage(address, effect, null, imagePath) && _engine.UndoCount == 1,
            "Image import links one portable map in one edit");
        var offsets = effect.DisplacementMap!.Image!.ReadPixels();
        Check(offsets.Take(2).SequenceEqual(new byte[] { 255, 128 }) && offsets.Skip(12).Take(2).SequenceEqual(new byte[] { 128, 128 }) &&
            offsets.Skip(12 * 6 * 2).Take(2).SequenceEqual(new byte[] { 128, 255 }), "Imported image packs red, green and transparent neutral offsets");
        void Strength(double strength) => _engine.Execute(new(ControlAction.EffectParameter, EffectId: effect.Id), strength);
        void Mix(double mix) => _engine.Execute(new(ControlAction.EffectMix, EffectId: effect.Id), mix);

        Strength(1);
        for (var index = 0; index < surfaces.Length; index++)
        {
            var (surface, label) = surfaces[index];
            var top = await surface.ProbeAtAsync(.25, .25);
            var bottom = await surface.ProbeAtAsync(.25, .75);
            var right = await surface.ProbeAtAsync(.75, .5);
            Check(surface.RenderError is null && Math.Abs(top.Red - oldTop[index].Red - 14.34) < 3 && Math.Abs(top.Green - oldTop[index].Green) < 2,
                "Red map displaces horizontally with the top-down image orientation · " + label);
            Check(Math.Abs(bottom.Green - oldBottom[index].Green - 25.5) < 3 && Math.Abs(bottom.Red - oldBottom[index].Red) < 2,
                "Green map displaces vertically · " + label);
            Check(Math.Abs(right.Red - oldRight[index].Red) < 2 && Math.Abs(right.Green - oldRight[index].Green) < 2 &&
                surface.ResidentDisplacementTextures == 1 && surface.LastEffectPasses == 1, "Transparent map pixels stay neutral with one pass and map texture · " + label);
            var snapshot = await surface.CaptureEffectInputAsync(anchor.Id, CancellationToken.None);
            Check(snapshot.Rgba[(snapshot.Width * (snapshot.Height / 4) + snapshot.Width / 4) * 4 + 3] is >= 126 and <= 129,
                "Displacement preserves sampled premultiplied alpha · " + label);
        }
        Strength(.5);
        var half = await _preview.ProbeAtAsync(.25, .25);
        Check(Math.Abs(half.Red - oldTop[0].Red - 7.17) < 3, "Strength scales the distance of each offset");
        Strength(0);
        var off = await _preview.ProbeAtAsync(.25, .25);
        Check(off.Fingerprint == oldTop[0].Fingerprint && _preview.ResidentDisplacementTextures == 0, "Zero strength releases the map and passes the input through");
        Strength(1);
        Mix(0);
        await _preview.ProbeAsync();
        Check(_preview.LastEffectPasses == 0 && _preview.ResidentDisplacementTextures == 0, "Zero wet/dry skips the displacement pass");
        Mix(1);

        var generator = _effectRack.GetVisualDescendants().OfType<ComboBox>()
            .Single(box => AutomationProperties.GetName(box) == "Displacement generator");
        foreach (var name in DisplacementMap.Generators)
        {
            generator.SelectedItem = name;
            await Wait(() => effect.DisplacementMap?.Generator == name);
            await Task.WhenAll(surfaces.Select(item => item.Item1.ProbeAsync()));
            Check(surfaces.All(item => item.Item1.RenderError is null && item.Item1.LastEffectPasses == 1 &&
                item.Item1.ResidentDisplacementTextures == 0), $"{name} runs as a map in one pass on both surfaces");
        }
        generator.SelectedItem = "Plasma";
        await Wait(() => effect.DisplacementMap?.Generator == "Plasma");
        var start = await _preview.ProbeAtAsync(.4, .4);
        var animated = false;
        for (var attempt = 0; attempt < 20 && !animated; attempt++)
        {
            await Task.Delay(35);
            animated = (await _preview.ProbeAtAsync(.4, .4)).Fingerprint != start.Fingerprint;
        }
        Check(animated && layer.PlaybackRevision == revision, "Generator map animates on the existing clip clock without restarting playback");
        var clear = _effectRack.GetVisualDescendants().OfType<Button>()
            .Single(button => AutomationProperties.GetName(button) == "Clear displacement map");
        Click(clear);
        Check(effect.DisplacementMap is null && _engine.Undo() && effect.DisplacementMap?.Generator == "Plasma",
            "Clear and Undo restore the previous map choice");
    }
}
