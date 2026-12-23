using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using SkiaSharp;
using VideoMixer.Core;
using VideoMixer.Desktop.Rendering;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyGeneratedRetroPalettes(Dictionary<string, object> checks)
    {
        var scratch = Directory.CreateTempSubdirectory("Fluxelier-generate-palette-");
        var library = Path.Combine(scratch.FullName, "library.json");
        var store = new RetroPaletteStore(library);
        var imagePath = Path.Combine(scratch.FullName, "Three inks.png");
        var known = new uint[] { 0xD14C1B, 0x1B973C, 0x1533EB };
        var ownsPlayback = false;

        void Check(bool condition, string name, object? details = null)
        {
            if (!condition) throw new IOException("Palette generation: " + name + (details is null ? "" : $" · {details}"));
            checks[name] = details ?? true;
        }

        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        static async Task WaitFor(Func<bool> condition)
        {
            for (var attempt = 0; attempt < 250; attempt++)
            {
                if (condition()) return;
                await Task.Delay(20);
            }
            throw new TimeoutException("A palette generation test control or frame was not ready.");
        }

        static async Task<RetroPaletteGeneratorWindow> OpenGenerator(RetroPaletteWindow editor)
        {
            await editor.PendingOperation.WaitAsync(TimeSpan.FromSeconds(5));
            Click(editor.GenerateButton);
            await WaitFor(() => editor.ActionDialog is RetroPaletteGeneratorWindow { IsVisible: true });
            return (RetroPaletteGeneratorWindow)editor.ActionDialog!;
        }

        async Task VerifyComparison(RetroPaletteGeneratorWindow generator)
        {
            const int chartWidth = 320, chartHeight = 180;
            var chart = Path.Combine(scratch.FullName, "Dither comparison.png");
            using (var bitmap = new SKBitmap(chartWidth, chartHeight, isOpaque: false))
            {
                for (var y = 0; y < chartHeight; y++)
                    for (var x = 0; x < chartWidth; x++)
                    {
                        var tone = x < 128 ? (byte)48 : x < 192 ? (byte)100 : (byte)176;
                        var alpha = x < 80 && y < 24 ? (byte)128 : (byte)255;
                        bitmap.SetPixel(x, y, new(tone, tone, tone, alpha));
                    }
                using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
                using var file = File.Create(chart);
                png.SaveTo(file);
            }

            (int Left, int Right, int Top, int Width, int Height) Panes(ThumbnailPixels frame)
            {
                var gap = Math.Min(frame.Width / 3, (int)Math.Round(RetroPaletteComparison.PaneGap * generator.RenderScaling));
                var half = (frame.Width - gap) / 2;
                var scale = Math.Min(half / (double)chartWidth, frame.Height / (double)chartHeight);
                var width = (int)Math.Round(chartWidth * scale);
                var height = (int)Math.Round(chartHeight * scale);
                var left = (half - width) / 2;
                return (left, half + gap + left, (frame.Height - height) / 2, width, height);
            }

            byte[] Midtones(ThumbnailPixels frame, bool mapped)
            {
                var pane = Panes(frame);
                var left = (mapped ? pane.Right : pane.Left) + (int)(pane.Width * .44);
                var top = pane.Top + (int)(pane.Height * .3);
                var width = Math.Max(1, (int)(pane.Width * .12));
                var height = Math.Max(1, (int)(pane.Height * .4));
                return Enumerable.Range(top, height).SelectMany(y => Enumerable.Range(left, width)
                    .Select(x => frame.Rgba[(y * frame.Width + x) * 4])).ToArray();
            }

            byte ToneAt(ThumbnailPixels frame, bool mapped, double x, double y, int component = 0)
            {
                var pane = Panes(frame);
                var left = mapped ? pane.Right : pane.Left;
                return frame.Rgba[((pane.Top + (int)(y * pane.Height)) * frame.Width + left + (int)(x * pane.Width)) * 4 + component];
            }

            int RowTransitions(ThumbnailPixels frame)
            {
                var pane = Panes(frame);
                var offset = (pane.Top + pane.Height / 2) * frame.Width + pane.Right + (int)(pane.Width * .44);
                var count = 0;
                for (var x = 1; x < (int)(pane.Width * .12); x++)
                    if (frame.Rgba[(offset + x) * 4] != frame.Rgba[(offset + x - 1) * 4]) count++;
                return count;
            }

            static bool Fits(Control control, Window window) =>
                control.TranslatePoint(default, window) is { } p && p.X >= 0 && p.Y >= 0 &&
                p.X + control.Bounds.Width <= window.Bounds.Width && p.Y + control.Bounds.Height <= window.Bounds.Height;

            var comparison = generator.Comparison;
            Point RootAt(double x, double y) => comparison.TranslatePoint(
                new Point(x / generator.RenderScaling, y / generator.RenderScaling), generator)!.Value;
            static ulong Timestamp() => (ulong)Environment.TickCount64;
            void Press(Pointer mouse, Point point) => comparison.RaiseEvent(new PointerPressedEventArgs(comparison, mouse, generator,
                point, Timestamp(), new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None));
            void Move(Pointer mouse, Point point) => comparison.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, comparison,
                mouse, generator, point, Timestamp(), new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), KeyModifiers.None));
            void Release(Pointer mouse, Point point) => comparison.RaiseEvent(new PointerReleasedEventArgs(comparison, mouse, generator,
                point, Timestamp(), new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));

            await generator.FromImage(chart).WaitAsync(TimeSpan.FromSeconds(5));
            generator.ColorCount.Value = 2;
            await generator.PendingOperation.WaitAsync(TimeSpan.FromSeconds(5));
            var off = await generator.Comparison.CaptureAsync();
            var original = Midtones(off, mapped: false);
            var quantized = Midtones(off, mapped: true);
            Check(original.All(pixel => pixel == 100) && quantized.All(pixel => pixel == 48),
                "The comparison shows the original tone beside the nearest palette color with dithering off",
                new
                {
                    off.Width, off.Height, generator.RenderScaling,
                    Source = string.Join(",", original.Distinct()), Mapped = string.Join(",", quantized.Distinct()),
                    Palette = string.Join(",", generator.PreviewColors.Select(color => color.ToString("X6")))
                });
            var pane = Panes(off);
            int AlphaAt(int left, double y) => off.Rgba[4 * ((pane.Top + (int)(pane.Height * y)) * off.Width +
                left + (int)(pane.Width * .10)) + 3];
            Check(AlphaAt(pane.Left, .06) == 128 && AlphaAt(pane.Right, .06) == 128 &&
                AlphaAt(pane.Left, .94) == 255 && AlphaAt(pane.Right, .94) == 255,
                "Both panels preserve the source alpha and upright frame orientation");
            using (var mouse = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true))
            {
                var middle = RootAt(pane.Left + pane.Width / 2d, pane.Top + pane.Height / 2d);
                Press(mouse, middle);
                Check(mouse.Captured is null, "Dragging is unavailable when the complete image fits at 100 percent");
            }

            generator.DitherMethod.SelectedIndex = 1;
            var bayer = await generator.Comparison.CaptureAsync();
            var full = Midtones(bayer, mapped: true).Count(pixel => pixel == 176);
            Check(Midtones(bayer, mapped: false).SequenceEqual(original) && full > 0 &&
                Midtones(bayer, mapped: true).All(pixel => pixel is 48 or 176),
                "Bayer dithering alters the mapped midtones while the original stays fixed");
            generator.DitherStrength.Value = .5;
            var half = Midtones(await generator.Comparison.CaptureAsync(), mapped: true);
            var alternate = half.Count(pixel => pixel == 176);
            Check(alternate > 0 && alternate < full, "A lower dither strength reduces alternate-color coverage in the preview");
            generator.DitherMethod.SelectedIndex = 4;
            var clustered = Midtones(await generator.Comparison.CaptureAsync(), mapped: true);
            Check(!clustered.SequenceEqual(half) && clustered.All(pixel => pixel is 48 or 176),
                "Selecting Clustered dots changes the preview pattern at the same strength");
            generator.DitherStrength.Value = 0;
            Check(Midtones(await generator.Comparison.CaptureAsync(), mapped: true).SequenceEqual(quantized),
                "Zero dither strength returns the undithered palette mapping");

            generator.Zoom.Value = 4;
            var zoomed = await generator.Comparison.CaptureAsync();
            Check(ToneAt(off, mapped: false, .78, .5) == 176 && ToneAt(off, mapped: true, .78, .5) == 176 &&
                ToneAt(zoomed, mapped: false, .78, .5) == 100 && ToneAt(zoomed, mapped: true, .78, .5) == 48,
                "The shared zoom crops the original and mapped panes to the same part of the frozen image");

            pane = Panes(zoomed);
            using (var mouse = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true))
            {
                var middleY = pane.Top + pane.Height / 2d;
                Press(mouse, RootAt(zoomed.Width / 2d, middleY));
                Check(mouse.Captured is null, "The space between the preview images does not start a drag");
                var rightMiddle = pane.Right + pane.Width / 2d;
                Press(mouse, RootAt(rightMiddle, middleY));
                Check(ReferenceEquals(mouse.Captured, comparison), "The mapped pane captures a left-button drag");
                var outside = RootAt(rightMiddle + pane.Width * 4, middleY + pane.Height * 4);
                Move(mouse, outside);
                var topLeft = await comparison.CaptureAsync();
                Check(ToneAt(topLeft, false, .1, .1, 3) == 128 && ToneAt(topLeft, true, .1, .1, 3) == 128 &&
                    ToneAt(topLeft, false, .5, .8) == 48 && ToneAt(topLeft, true, .5, .8) == 48,
                    "Dragging outside the mapped pane clamps both views at the same top-left image edge");

                Move(mouse, RootAt(rightMiddle, middleY));
                var reversed = await comparison.CaptureAsync();
                Check(ToneAt(reversed, false, .5, .5) == 176 && ToneAt(reversed, true, .5, .5) == 176,
                    "Reversing a drag from the bounds moves immediately across both panes");
                Release(mouse, RootAt(rightMiddle, middleY));
                Check(mouse.Captured is null, "Mouse release ends the shared drag");

                var leftMiddle = pane.Left + pane.Width / 2d;
                Press(mouse, RootAt(leftMiddle, middleY));
                Check(ReferenceEquals(mouse.Captured, comparison), "The original pane also captures a left-button drag");
                Move(mouse, RootAt(leftMiddle + pane.Width * 4, middleY));
                var leftEdge = await comparison.CaptureAsync();
                Check(ToneAt(leftEdge, false, .5, .5) == 48 && ToneAt(leftEdge, true, .5, .5) == 48,
                    "Dragging the original pane moves the mapped pane to the same edge");
                mouse.Capture(null);
                Move(mouse, RootAt(leftMiddle - pane.Width * 4, middleY));
                Check(ToneAt(await comparison.CaptureAsync(), false, .5, .5) == 48,
                    "Losing pointer capture ends panning even if another move arrives");
            }
            Click(generator.CenterViewButton);
            var centered = await comparison.CaptureAsync();
            Check(ToneAt(centered, false, .78, .5) == 100 && ToneAt(centered, true, .78, .5) == 48 && generator.Zoom.Value == 4,
                "Center returns both views to the image center at the current zoom");

            generator.DitherMethod.SelectedIndex = 1;
            generator.DitherStrength.Value = 1;
            generator.DitherCellSize.Value = 0;
            var fineCells = await generator.Comparison.CaptureAsync();
            generator.DitherCellSize.Value = 1;
            var largeCells = await generator.Comparison.CaptureAsync();
            var fineTransitions = RowTransitions(fineCells);
            var coarseTransitions = RowTransitions(largeCells);
            Check(coarseTransitions > 0 && coarseTransitions < fineTransitions &&
                Midtones(fineCells, mapped: false).SequenceEqual(Midtones(largeCells, mapped: false)),
                "Larger cells produce a coarser Bayer raster while the zoomed original stays fixed",
                new { FineTransitions = fineTransitions, CoarseTransitions = coarseTransitions });
            generator.DitherCellSize.Value = 0;
            generator.Zoom.Value = 1;
            Check(RowTransitions(await generator.Comparison.CaptureAsync()) > fineTransitions,
                "Resetting the zoom shows more cells across the same displayed region at a fixed cell size");

            generator.Width = generator.MinWidth;
            generator.Height = generator.MinHeight;
            await WaitFor(() => generator.Bounds.Width <= generator.MinWidth + 1 && generator.Bounds.Height <= generator.MinHeight + 1);
            Check(Fits(generator.Comparison, generator) && Fits(generator.Zoom, generator) &&
                Fits(generator.DitherMethod, generator) && Fits(generator.DitherStrength, generator) && Fits(generator.DitherCellSize, generator),
                "The comparison, zoom and dithering controls fit in the compact dialog");
        }

        async Task VerifyImage()
        {
            using (var bitmap = new SKBitmap(96, 48, isOpaque: false))
            {
                for (var y = 0; y < bitmap.Height; y++)
                    for (var x = 0; x < bitmap.Width; x++)
                    {
                        var index = x / 24;
                        var rgb = RgbColor.FromPacked(known[Math.Min(index, 2)]);
                        bitmap.SetPixel(x, y, new(rgb.Red, rgb.Green, rgb.Blue, index < 3 ? (byte)255 : (byte)0));
                    }
                using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
                using var file = File.Create(imagePath);
                png.SaveTo(file);
            }

            var editor = new RetroPaletteWindow(store, canApply: false);
            var opened = editor.ShowDialog<RetroPaletteData?>(this);
            try
            {
                var generator = await OpenGenerator(editor);
                Check(!generator.CaptureFrameButton.IsVisible && !generator.SaveButton.IsEnabled,
                    "Standalone generation offers an image source before enabling a save");
                generator.ColorCount.Value = 2;
                await generator.FromImage(imagePath).WaitAsync(TimeSpan.FromSeconds(5));
                Check(generator.PreviewColors.Length == 2 && generator.PreviewColors.All(known.Contains) &&
                    !File.Exists(library), "Image analysis previews the requested colors without saving");
                generator.ColorCount.Value = 1;
                generator.ColorCount.Value = 3;
                await generator.PendingOperation.WaitAsync(TimeSpan.FromSeconds(5));
                Check(generator.PreviewColors.Order().SequenceEqual(known.Order()) &&
                    known.Select(value => RgbColor.FromPacked(value).Hex).All(hex => generator.GetVisualDescendants()
                        .OfType<Border>().Any(swatch => AutomationProperties.GetName(swatch) == hex)),
                    "Changing the count recomputes swatches from the same image and omits transparent pixels");
                Check(generator.PaletteName.Text == "Three inks", "A palette extracted from a file suggests its image name");
                Click(generator.SaveButton);
                await editor.PendingOperation.WaitAsync(TimeSpan.FromSeconds(5));
                Check(editor.IsVisible && store.Palettes.Single().Name == "Three inks" &&
                    store.Palettes[0].Colors.Order().SequenceEqual(known.Order()),
                    "The image preview saves the exact generated colors directly to the library");

                generator = await OpenGenerator(editor);
                await generator.FromImage(imagePath).WaitAsync(TimeSpan.FromSeconds(5));
                Check(generator.PaletteName.Text == "Three inks (2)" && generator.PreviewColors.Order().SequenceEqual(known.Order()),
                    "The generator suggests a free name and reports the available colors when fewer than requested exist");
                await VerifyComparison(generator);
                generator.Close();
                await editor.PendingOperation.WaitAsync(TimeSpan.FromSeconds(5));
                Check(store.Palettes.Length == 1, "Closing a generated preview discards the draft");
            }
            finally
            {
                if (editor.IsVisible) editor.Close();
                await opened.WaitAsync(TimeSpan.FromSeconds(5));
                await editor.Cleanup.WaitAsync(TimeSpan.FromSeconds(5));
            }
        }

        async Task VerifyFrame()
        {
            var mixer = new MixerEngine();
            var row = mixer.Project.Layers[0];
            var native = _media.FfmpegPath is { };
            if (_media.FfmpegPath is { } ffmpeg)
            {
                var video = Path.Combine(scratch.FullName, "clip-frames.mkv");
                await CreateClipRangeFixture(ffmpeg, video);
                mixer.SetClip(row.Id, 0, new() { Name = "Held green video", Kind = SourceKind.Video, Source = video, Playback = new(1, 2) });
            }
            else
            {
                var shader = Path.Combine(scratch.FullName, "green.frag");
                await File.WriteAllTextAsync(shader, "void mainImage(out vec4 c, in vec2 p) { c = vec4(0.0, 1.0, 0.0, 1.0); }");
                mixer.SetClip(row.Id, 0, new() { Name = "Green test source", Kind = SourceKind.Shader, Source = shader });
            }
            _engine.Load(mixer.Project);
            ownsPlayback = true;
            var layer = _engine.Project.Layers[0];
            Select(layer.Id, 0, true);
            if (native) await WaitFor(() => (_media.FrameFor(layer.Id)?.Version ?? 0) > 0);
            _engine.Execute(new(ControlAction.PauseLayer, layer.Id));
            var held = _media.FrameFor(layer.Id);
            var playback = layer.PlaybackRevision;
            var address = new EffectAddress(EffectScope.Clip, layer.Id, layer.ActiveClip!.Id);
            _engine.AddEffect(address, EffectKind.Invert);
            var effect = _engine.AddEffect(address, EffectKind.RetroPalette)!;
            var method = new ControlTarget(ControlAction.EffectParameter, EffectId: effect.Id, ParameterKey: "ditherMethod");
            _engine.Execute(method, .4);
            _engine.Execute(method with { ParameterKey = "ditherStrength" }, .84);
            _engine.Execute(method with { ParameterKey = "ditherSize" }, .45);
            var history = _engine.UndoCount;
            var before = await _preview.ProbeAsync();
            var editing = EditRetroPalette(address, effect, store);
            RetroPaletteWindow? editor = null;
            try
            {
                await WaitFor(() => OwnedWindows.OfType<RetroPaletteWindow>().Any());
                editor = OwnedWindows.OfType<RetroPaletteWindow>().Single();
                var generator = await OpenGenerator(editor);
                Check(generator.DitherMethod.SelectedIndex == 2 && generator.DitherStrength.Value == .84 && generator.DitherCellSize.Value == .45,
                    "The generator starts with the effect's current dithering settings");
                generator.ColorCount.Value = 1;
                Click(generator.CaptureFrameButton);
                await generator.PendingOperation.WaitAsync(TimeSpan.FromSeconds(5));
                var rgb = RgbColor.FromPacked(generator.PreviewColors.Single());
                Check(rgb.Red > 240 && rgb.Green < 12 && rgb.Blue > 240,
                    "Frame capture samples the inverted colors before Retro Palette", native ? "Paused FFmpeg video" : "Held shader");
                generator.DitherMethod.SelectedIndex = 5;
                generator.DitherStrength.Value = .61;
                generator.DitherCellSize.Value = .78;
                generator.Zoom.Value = 4;
                _ = await generator.Comparison.CaptureAsync();
                Check(effect.CustomPalette is null && effect.Parameter("ditherMethod") == .4 &&
                    effect.Parameter("ditherStrength") == .84 && effect.Parameter("ditherSize") == .45 && _engine.UndoCount == history &&
                    (await _preview.ProbeAsync()).Fingerprint == before.Fingerprint &&
                    ReferenceEquals(_media.FrameFor(layer.Id), held), "Frame preview leaves the held frame and live effect intact");
                Click(generator.UseColorsButton);
                await editor.PendingOperation.WaitAsync(TimeSpan.FromSeconds(5));
                generator = await OpenGenerator(editor);
                Check(generator.DitherMethod.SelectedIndex == 5 && generator.DitherStrength.Value == .61 && generator.DitherCellSize.Value == .78,
                    "Use colors carries the selected dithering settings into the palette draft");
                generator.ColorCount.Value = 1;
                Click(generator.CaptureFrameButton);
                await generator.PendingOperation.WaitAsync(TimeSpan.FromSeconds(5));
                generator.PaletteName.Text = "Held frame";
                Click(generator.SaveButton);
                await editing.WaitAsync(TimeSpan.FromSeconds(5));
                var applied = effect.CustomPalette;
                var rendered = await _preview.ProbeAsync();
                Check(applied is { Name: "Held frame" } && applied.Colors.Single() == rgb.Packed &&
                    store.Palettes.Any(palette => palette.Name == "Held frame" && palette.Colors.Single() == rgb.Packed) &&
                    effect.Parameter("ditherMethod") == 1 && effect.Parameter("ditherStrength") == .61 && effect.Parameter("ditherSize") == .78 &&
                    _engine.UndoCount == history + 1 && rendered.Fingerprint != before.Fingerprint &&
                    Math.Abs(rendered.Red - rgb.Red) <= 3 && Math.Abs(rendered.Green - rgb.Green) <= 3 &&
                    Math.Abs(rendered.Blue - rgb.Blue) <= 3, "One action saves and applies the frame palette as one rendered set edit");
                _engine.Execute(new(ControlAction.EffectMix, EffectId: effect.Id), .31);
                Check(_engine.Undo() && effect.CustomPalette is null && effect.Parameter("ditherMethod") == .4 &&
                    effect.Parameter("ditherStrength") == .84 && effect.Parameter("ditherSize") == .45 && effect.Mix == .31 &&
                    layer.Paused && layer.PlaybackRevision == playback && ReferenceEquals(_media.FrameFor(layer.Id), held),
                    "Undo restores the stage while preserving the held source and other live controls");
            }
            finally
            {
                if (editor is { IsVisible: true }) editor.Close();
                await editing.WaitAsync(TimeSpan.FromSeconds(5));
                if (editor is not null) await editor.Cleanup.WaitAsync(TimeSpan.FromSeconds(5));
            }
        }

        try
        {
            await VerifyImage();
            await VerifyFrame();
        }
        finally
        {
            if (ownsPlayback)
            {
                _engine.StopAll();
                await WaitFor(() => _media.RetiringCount == 0);
            }
            foreach (var file in scratch.GetFiles()) file.Delete();
            scratch.Delete();
        }
    }
}
