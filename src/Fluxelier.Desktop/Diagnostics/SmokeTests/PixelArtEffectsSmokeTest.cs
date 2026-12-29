using System.Collections.Immutable;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Fluxelier.Core;
using Fluxelier.Desktop.Rendering;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyPixelSortingAndRetroPalette(Dictionary<string, object> checks, string directory, bool verifySorting = true)
    {
        var engine = new MixerEngine(new(1, 2));
        using var media = new MediaPool();
        var preview = new MixerSurface(engine, media, Stopwatch.StartNew());
        var output = new MixerSurface(engine, media, Stopwatch.StartNew());
        var contexts = new[] { (Surface: preview, Label: "preview"), (Surface: output, Label: "output") };
        var window = new Window { Width = 850, Height = 320, Content = Ui.Row(preview, output) };
        var layer = engine.Project.Layers[0];
        var address = new EffectAddress(EffectScope.Layer, layer.Id);
        var sorting = engine.AddEffect(address, EffectKind.PixelSorting)!;
        var palette = engine.AddEffect(address, EffectKind.RetroPalette)!;
        var marker = engine.AddEffect(address, EffectKind.Invert)!;
        sorting.Enabled = verifySorting;
        palette.Enabled = marker.Enabled = false;

        async Task<ClipDefinition> Shader(string name, string body)
        {
            var path = Path.Combine(directory, name + ".frag");
            await File.WriteAllTextAsync(path, "void mainImage(out vec4 c, in vec2 point) { " + body + " }");
            return new() { Name = name, Kind = SourceKind.Shader, Source = path };
        }

        if (verifySorting)
            engine.SetClip(layer.Id, 0, await Shader("pixel-sorting-chart", """
                vec2 uv = point / iResolution.xy;
                vec2 p = vec2(uv.x, 1.0 - uv.y);
                float position = p.x < .32 ? p.x : p.y;
                const float levels[6] = float[6](.68, .38, .16, .91, .55, .45);
                float level = levels[min(int(position * 25.0), 5)];
                float alpha = p.y < .8 ? 1.0 : (p.x >= .08 && p.x < .12 ? 0.0 : .5);
                c = vec4(vec3(level), alpha);
                """));
        engine.SetClip(layer.Id, 1, await Shader("retro-palette-chart", """
            vec2 uv = point / iResolution.xy;
            const vec3 swatches[8] = vec3[8](
                vec3(.69,.32,.03), vec3(.414,.22,.17), vec3(.03,.79,.02), vec3(.38,.96,.96),
                vec3(.49,.98,.04), vec3(.35), vec3(.32,.68,.96), vec3(.47));
            float alpha = uv.y > .84 ? (uv.x > .8 ? 0.0 : .5) : 1.0;
            c = vec4(swatches[min(int(uv.x * 8.0), 7)], alpha);
            """));

        void Check(bool condition, string name, object? measured = null)
        {
            if (!condition) throw new IOException("Pixel art effects: " + name + (measured is null ? "" : $" ({measured})"));
            checks[name] = measured ?? true;
        }

        void Set(EffectDefinition effect, string? key, double value) =>
            engine.Execute(new(ControlAction.EffectParameter, EffectId: effect.Id, ParameterKey: key), value);

        Task<ThumbnailPixels[]> Capture(Guid? before = null) => Task.WhenAll(contexts.Select(c =>
            c.Surface.CaptureEffectInputAsync(before ?? marker.Id, CancellationToken.None)));

        static (int Red, int Green, int Blue, int Alpha) At(ThumbnailPixels frame, double x, double y)
        {
            var offset = ((int)(y * frame.Height) * frame.Width + (int)(x * frame.Width)) * 4;
            return (frame.Rgba[offset], frame.Rgba[offset + 1], frame.Rgba[offset + 2], frame.Rgba[offset + 3]);
        }

        static bool SamePixels(ThumbnailPixels[] a, ThumbnailPixels[] b) =>
            Enumerable.Range(0, a.Length).All(i => a[i].Rgba.AsSpan().SequenceEqual(b[i].Rgba));

        static bool Premultiplied(ThumbnailPixels frame) =>
            frame.Rgba.Chunk(4).All(p => p[0] <= p[3] && p[1] <= p[3] && p[2] <= p[3]);

        static bool HalfStrength(ThumbnailPixels dry, ThumbnailPixels half, ThumbnailPixels full) =>
            Enumerable.Range(0, dry.Rgba.Length).All(i => Math.Abs(2 * half.Rgba[i] - dry.Rgba[i] - full.Rgba[i]) <= 3);

        async Task VerifySorting()
        {
            engine.Execute(new(ControlAction.LaunchClip, layer.Id, 0));
            var revision = layer.PlaybackRevision;
            Set(sorting, "threshold", .30);
            Set(sorting, "maxLength", 1);
            var dry = await Capture(sorting.Id);
            var horizontal = await Capture();
            Check(contexts.All(c => c.Surface.LastEffectPasses == 3 && c.Surface.RenderError is null &&
                c.Surface.ReducedEffectTargetAllocationCount == 2), "Pixel Sorting uses three passes on the two shared reduced targets");
            Set(sorting, "maxLength", 3d / 19);
            var shortStreak = await Capture();
            Set(sorting, "maxLength", 1);
            Set(sorting, "direction", 1);
            var vertical = await Capture();
            Set(sorting, "direction", 0);
            Set(sorting, "threshold", 0);
            var allBright = await Capture();
            Set(sorting, "threshold", .30);
            Set(sorting, null, .5);
            var half = await Capture();
            Set(sorting, null, 1);

            for (var i = 0; i < contexts.Length; i++)
            {
                var label = contexts[i].Label;
                var left = At(horizontal[i], .02, .5);
                var right = At(horizontal[i], .14, .5);
                Check(left.Red is >= 95 and <= 100 && At(horizontal[i], .06, .5).Red is >= 171 and <= 176 &&
                    At(horizontal[i], .10, .5) == At(dry[i], .10, .5) && right.Red is >= 138 and <= 143 &&
                    At(horizontal[i], .18, .5).Red is >= 230 and <= 234,
                    "Pixel Sorting orders horizontal runs and preserves the below-threshold barrier · " + label,
                    new { LeftRed = left.Red, RightRed = right.Red });
                Check(At(shortStreak[i], .02, .5) == At(dry[i], .02, .5) &&
                    At(allBright[i], .02, .5).Red is >= 38 and <= 44 && At(allBright[i], .10, .5).Red is >= 138 and <= 143 &&
                    layer.PlaybackRevision == revision, "Pixel Sorting changes maximum length and threshold on the current clip · " + label);
                Check(At(vertical[i], .64, .02).Red is >= 95 and <= 100 && At(vertical[i], .64, .06).Red is >= 171 and <= 176 &&
                    At(vertical[i], .64, .10) == At(dry[i], .64, .10) &&
                    At(vertical[i], .64, .14).Red is >= 138 and <= 143 && At(vertical[i], .64, .18).Red is >= 230 and <= 234,
                    "Pixel Sorting orders vertical runs from the top · " + label);
                Check(At(allBright[i], .10, .92) == (0, 0, 0, 0) && At(allBright[i], .02, .92).Red is >= 46 and <= 51 &&
                    Premultiplied(allBright[i]) && HalfStrength(dry[i], half[i], horizontal[i]),
                    "Pixel Sorting respects transparent boundaries and blends by Strength · " + label);
            }

            var bloom = engine.AddEffect(address, EffectKind.Bloom)!;
            await Capture();
            Check(contexts.All(c => c.Surface.LastEffectPasses == 7 && c.Surface.ReducedEffectTargetAllocationCount == 2),
                "Pixel Sorting and Bloom reuse the same reduced targets");
            engine.RemoveEffect(address, bloom.Id);
            Set(sorting, null, 0);
            Check(SamePixels(dry, await Capture()) &&
                contexts.All(c => c.Surface.LastEffectPasses == 0 && c.Surface.ReducedEffectBufferSize.Width == 0),
                "Pixel Sorting strength zero skips all work and releases unused reduced targets");
        }

        static int Rgb((int Red, int Green, int Blue, int Alpha) p) => (p.Red << 16) | (p.Green << 8) | p.Blue;

        static int[] DitherSwatch(ThumbnailPixels frame)
        {
            var left = (int)(.90 * frame.Width);
            var right = (int)(.98 * frame.Width);
            var top = (int)(.2 * frame.Height);
            return (from row in Enumerable.Range(top, frame.Height / 4)
                    from x in Enumerable.Range(left, right - left)
                    let offset = (row * frame.Width + x) * 4
                    select (frame.Rgba[offset] << 16) | (frame.Rgba[offset + 1] << 8) | frame.Rgba[offset + 2]).ToArray();
        }

        async Task VerifyPalette()
        {
            sorting.Enabled = false;
            palette.Enabled = true;
            engine.Execute(new(ControlAction.LaunchClip, layer.Id, 1));
            // In the standalone rendering suite this is the first draw in both
            // contexts. Finish GL startup before timing an interactive color capture.
            if (!verifySorting)
            {
                await Task.WhenAll(preview.ProbeAsync(), output.ProbeAsync());
                Check(contexts.All(view => view.Surface.RenderError is null), "Palette inputs render on both surfaces");
            }
            var dry = await Capture(palette.Id);
            var expected = new[] { 0xAA5500, 0x68372B, 0x00CD00, 0x55FFFF, 0x80FF00, 0x42633A, 0x55AAFF };
            for (var mode = 0; mode < expected.Length; mode++)
            {
                Set(palette, "palette", mode / 6d);
                var mapped = await Capture();
                var x = (mode + .5) / 8;
                Check(mapped.All(f => Rgb(At(f, x, .5)) == expected[mode]) &&
                    contexts.All(c => c.Surface.RenderError is null && c.Surface.LastEffectPasses == 1),
                    $"Retro Palette selects the fixed colors for palette {mode + 1}", expected[mode].ToString("X6"));
            }

            Set(palette, "palette", 5d / 6);
            var patterns = new List<ThumbnailPixels[]> { await Capture() };
            for (var method = 1; method <= 5; method++)
            {
                Set(palette, "ditherMethod", method / 5d);
                patterns.Add(await Capture());
            }
            await Task.Delay(100);
            Check(SamePixels(patterns[5], await Capture()), "Retro Palette random dithering is stable between rendered frames");
            Set(palette, "ditherSize", 1);
            var coarse = await Capture();
            Check(!SamePixels(patterns[5], coarse), "Retro Palette dither cell size changes the displayed pattern");
            Set(palette, "ditherStrength", 0);
            var noDither = await Capture();
            Check(SamePixels(patterns[0], noDither), "Retro Palette dither strength zero selects the nearest palette color");

            for (var i = 0; i < contexts.Length; i++)
            {
                var pixels = patterns.Select(p => DitherSwatch(p[i])).ToArray();
                var label = contexts[i].Label;
                Check(pixels[0].All(value => value == 0x829852) &&
                    pixels.Skip(1).All(pattern => pattern.Distinct().Order().SequenceEqual(new[] { 0x42633A, 0x829852 })) &&
                    pixels.Skip(1).Select(p => new string(p.Select(value => value == 0x829852 ? '1' : '0').ToArray())).Distinct().Count() == 5,
                    "Retro Palette dithering methods draw distinct patterns from palette colors · " + label);
                Check(patterns.All(p => Premultiplied(p[i]) && Enumerable.Range(0, dry[i].Rgba.Length / 4)
                    .All(pixel => p[i].Rgba[pixel * 4 + 3] == dry[i].Rgba[pixel * 4 + 3])),
                    "Retro Palette dithering preserves input alpha · " + label);
            }

            Set(palette, null, .5);
            var half = await Capture();
            Check(Enumerable.Range(0, contexts.Length).All(i => HalfStrength(dry[i], half[i], noDither[i])),
                "Retro Palette strength blends the whole effect");
            Set(palette, null, 0);
            Check(SamePixels(dry, await Capture()) && contexts.All(c => c.Surface.LastEffectPasses == 0),
                "Retro Palette strength zero skips the pass");
        }

        async Task<RetroPaletteData> SaveAndRecallCustomPalette()
        {
            var library = Path.Combine(directory, $"palette-smoke-{Guid.NewGuid():N}.json");
            async Task<(RetroPaletteWindow Editor, Task<RetroPaletteData?> Result)> OpenEditor()
            {
                var editor = new RetroPaletteWindow(new(library), null);
                var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                editor.Opened += (_, _) => opened.SetResult();
                var result = editor.ShowDialog<RetroPaletteData?>(this);
                await opened.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await editor.PendingOperation.WaitAsync(TimeSpan.FromSeconds(5));
                return (editor, result);
            }
            static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            try
            {
                var (editor, result) = await OpenEditor();
                editor.PaletteName.Text = "Night print";
                editor.ColorInput(0).Text = "#303035";
                editor.ColorInput(1).Text = "#A39CA7";
                Click(editor.AddColorButton);
                editor.ColorInput(2).Text = "mistyped";
                Click(editor.SaveAndApplyButton);
                Check(editor.IsVisible && !File.Exists(library), "Custom retro palette blocks an invalid hex color before saving");
                editor.ColorInput(2).Text = "#F32";
                Click(editor.SaveAndApplyButton);
                await editor.PendingOperation.WaitAsync(TimeSpan.FromSeconds(5));
                var saved = await result.WaitAsync(TimeSpan.FromSeconds(5));
                Check(saved is not null && saved.Name == "Night print" &&
                    saved.Colors.SequenceEqual(new uint[] { 0x303035, 0xA39CA7, 0xFF3322 }) && File.Exists(library),
                    "Custom retro palette saves three authored colors and a name from the editor");

                (editor, result) = await OpenEditor();
                editor.SavedPalettes.SelectedIndex = 0;
                Check(editor.PaletteName.Text == "Night print" && editor.ColorInput(2).Text == "#FF3322",
                    "The editor recalls the named palette in a fresh window");
                Click(editor.ApplyButton);
                var restored = await result.WaitAsync(TimeSpan.FromSeconds(5));
                Check(restored is not null && restored.Colors.SequenceEqual(saved!.Colors),
                    "Applying a saved palette returns its complete color snapshot");
                return restored!;
            }
            finally
            {
                File.Delete(library);
                File.Delete(library + ".lock");
            }
        }

        async Task VerifyCustomPalette()
        {
            var custom = await SaveAndRecallCustomPalette();
            Set(palette, null, 1);
            Set(palette, "palette", 4d / 6);
            Set(palette, "ditherMethod", 0);
            Set(palette, "ditherStrength", 1);
            Set(palette, "ditherSize", 0);
            var system = await Capture();
            var dry = await Capture(palette.Id);
            var reducedAllocations = contexts.Select(c => c.Surface.ReducedEffectTargetAllocationCount).ToArray();
            Check(engine.SetEffectRetroPalette(address, palette, null, custom), "Custom retro palette applies to the current stage");
            var nearest = await Capture();
            var patterns = new List<ThumbnailPixels[]>();
            for (var method = 1; method <= 5; method++)
            {
                Set(palette, "ditherMethod", method / 5d);
                patterns.Add(await Capture());
            }
            for (var i = 0; i < contexts.Length; i++)
            {
                var label = contexts[i].Label;
                var pixels = patterns.Select(p => DitherSwatch(p[i])).ToArray();
                Check(DitherSwatch(nearest[i]).All(value => value == 0xA39CA7) &&
                    pixels.All(pattern => pattern.Distinct().Order().SequenceEqual(new[] { 0x303035, 0xA39CA7 })) &&
                    pixels.Select(pattern => new string(pattern.Select(value => value == 0xA39CA7 ? '1' : '0').ToArray())).Distinct().Count() == 5,
                    "All five dithering methods use the custom colors and retain their distinct patterns · " + label);
                var allowed = custom.Colors.Select(color => (int)color).ToHashSet();
                Check(patterns.Prepend(nearest).All(p => Premultiplied(p[i]) && p[i].Rgba.Chunk(4).Select((pixel, index) =>
                    pixel[3] == dry[i].Rgba[index * 4 + 3] && (pixel[3] != 255 || allowed.Contains(Rgb((pixel[0], pixel[1], pixel[2], pixel[3])))))
                    .All(valid => valid)), "Custom palettes preserve input alpha and emit only palette entries at full strength · " + label);
            }
            Check(contexts.All(c => c.Surface.LastEffectPasses == 1 && c.Surface.RenderError is null) &&
                contexts.Select(c => c.Surface.ReducedEffectTargetAllocationCount).SequenceEqual(reducedAllocations),
                "Custom retro palette runs in one pass using the existing GL targets");

            Set(palette, "palette", 5d / 6);
            Check(SamePixels(patterns[^1], await Capture()), "Custom palettes use their own RGB colors even with Game Boy selected underneath");
            var single = new RetroPaletteData("Single ink", [0x63814C]);
            Check(engine.SetEffectRetroPalette(address, palette, custom, single) &&
                (await Capture()).All(frame => DitherSwatch(frame).All(value => value == 0x63814C)),
                "A one-color palette dithers without introducing any other color");
            var full = new RetroPaletteData("32 colors", Enumerable.Range(0, 31).Select(i => (uint)(i + 16))
                .Append(0x777777u).ToImmutableArray());
            Set(palette, "ditherMethod", 0);
            Check(engine.SetEffectRetroPalette(address, palette, single, full) &&
                (await Capture()).All(frame => DitherSwatch(frame).All(value => value == 0x777777)),
                "The shader uses the last of all 32 custom colors");
            Set(palette, "palette", 4d / 6);
            Check(engine.SetEffectRetroPalette(address, palette, full, null) && SamePixels(system, await Capture()),
                "Clearing custom colors immediately restores the selected system palette in both GL contexts");
        }

        window.Show(this);
        try
        {
            // Read native pixels for one-pixel dither patterns, even with display scaling.
            preview.Width = 320 / window.RenderScaling;
            preview.Height = 180 / window.RenderScaling;
            output.Width = 480 / window.RenderScaling;
            output.Height = 270 / window.RenderScaling;
            if (verifySorting) await VerifySorting();
            await VerifyPalette();
            await VerifyCustomPalette();
        }
        finally { engine.StopAll(); window.Close(); }
        await VerifyRetroPaletteLibrary(checks);
    }
}
