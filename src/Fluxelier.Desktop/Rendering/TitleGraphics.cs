using System.Globalization;
using Silk.NET.OpenGL;
using SkiaSharp;
using Fluxelier.Core;

namespace Fluxelier.Desktop.Rendering;

public sealed partial class MixerSurface
{
    /// <summary>Everything that changes the drawn letters. Color, place, speed and most motions belong to the shader.</summary>
    private sealed record TitleKey(string Generator, string Text, string Subtitle, string? Font, bool Light, TitleLook Look, TitleAlignment Alignment, double Size,
        bool Ticker, bool Waves, int Width, int Height);
    /// <param name="Margin">Room around the letters for an outline, a shadow or waves, in pixels of the picture like all lengths here.</param>
    private sealed record TitleSheet(uint Texture, TitleKey Key, float Margin, float Line, float BlockWidth, float BlockHeight, int Letters);
    private readonly Dictionary<Guid, TitleSheet> _titleTextures = [];
    private readonly HashSet<Guid> _usedTitles = [];
    internal int TitleDrawings { get; private set; }

    /// <param name="still">A poster shows the finished text, however it comes in.</param>
    private void BindTitle(ClipDefinition clip, Guid id, GpuProgram program, double time, double beat, bool still)
    {
        var graphic = TitleGraphic.For(clip);
        var motion = still || graphic.IsScaleMotion ? TitleMotion.Still : graphic.Motion;
        var scale = still ? 1f : (float)graphic.ScaleAt(time);
        var (lower, timer) = (clip.Source == GeneratorCatalog.LowerThird, clip.Source == GeneratorCatalog.Countdown);
        var remaining = timer ? (int)Math.Ceiling(Math.Max(0, graphic.Seconds - time)) : 0;
        var ticker = graphic.Motion == TitleMotion.Ticker;
        var key = new TitleKey(clip.Source, timer ? $"{remaining / 60:00}:{remaining % 60:00}" : graphic.Text, timer ? graphic.Text : graphic.Subtitle,
            graphic.Font, graphic.Light, graphic.Look, graphic.Alignment, graphic.Size, ticker, graphic.Motion == TitleMotion.Wave, _width, _height);
        _usedTitles.Add(id);
        var gl = _gl!;
        if (_titleTextures.GetValueOrDefault(id) is not { } sheet || sheet.Key != key)
        {
            var texture = _titleTextures.GetValueOrDefault(id)?.Texture ?? gl.GenTexture();
            // Known before it is filled, so a failure in between cannot lose the handle.
            _titleTextures[id] = new(texture, key with { Width = 0 }, 0, 0, 0, 0, 0);
            BindInput(texture);
            _titleTextures[id] = sheet = DrawTitle(key, texture);
        }
        else BindInput(sheet.Texture);

        var (width, height) = ((float)_width, (float)_height);
        var unit = Math.Min(width, height);
        // Scale the cached sheet and the box around the same alignment anchor.
        var blockWidth = sheet.BlockWidth * scale;
        var blockHeight = sheet.BlockHeight * scale;
        var margin = sheet.Margin * scale;
        var left = AlignmentOf(key) switch
        {
            SKTextAlign.Left => width * (lower ? .085f : .06f),
            SKTextAlign.Right => width * (lower ? .8f : .94f) - blockWidth,
            _ => width * (lower ? .445f : .5f) - blockWidth / 2
        };
        if (ticker) left = width * .06f;
        var top = height * (lower ? .82f : .5f) - blockHeight / 2;
        var (x, y) = ((float)graphic.X * width, (float)graphic.Y * height);
        (left, top) = (left + x, top + y);
        var (right, bottom) = (left + blockWidth, top + blockHeight);
        gl.Uniform4(program.Uniform("uSheet"), (left - margin) / width, (top - margin) / height,
            (blockWidth + 2 * margin) / width, (blockHeight + 2 * margin) / height);
        var edge = unit * .04f * scale;
        var box = graphic.Look != TitleLook.Box ? default
            : lower ? (width * .05f + x, Math.Min(height * .70f + y, top - edge * .6f), Math.Max(width * .84f + x, right + edge), Math.Max(height * .94f + y, bottom + edge * .6f))
            : ticker ? (0, top - edge * .5f, width, bottom + edge * .5f)
            : motion == TitleMotion.Credits ? (left - edge, 0, right + edge, height)
            : (left - edge, top - edge * .5f, right + edge, bottom + edge * .5f);
        gl.Uniform4(program.Uniform("uBox"), box.Item1 / width, box.Item2 / height, box.Item3 / width, box.Item4 / height);
        gl.Uniform3(program.Uniform("uBoxShape"), ticker || motion == TitleMotion.Credits ? 0 : .025f * scale, lower ? .008f : 0f, .886f);
        SetColor(program, "uTitleColor", graphic.Color);
        gl.Uniform4(program.Uniform("uMove"), (float)motion, (float)(time * graphic.SpeedFactor), (float)(beat - Math.Floor(beat)), sheet.Letters);
        gl.Uniform2(program.Uniform("uLine"), sheet.Line / (sheet.BlockHeight + 2 * sheet.Margin), height / (sheet.BlockHeight + 2 * sheet.Margin));
    }

    private void SetColor(GpuProgram program, string name, uint color) =>
        _gl!.Uniform3(program.Uniform(name), (color >> 16 & 255) / 255f, (color >> 8 & 255) / 255f, (color & 255) / 255f);

    private void BindFill(ClipDefinition clip, GpuProgram program)
    {
        var fill = ColorFill.For(clip);
        SetColor(program, "uFillFrom", fill.Color);
        SetColor(program, "uFillTo", fill.Second);
        var angle = fill.Angle * Math.PI / 180;
        _gl!.Uniform4(program.Uniform("uFillShape"), (float)fill.Shape, (float)Math.Cos(angle), (float)Math.Sin(angle), 0f);
    }

    private static SKTextAlign AlignmentOf(TitleKey key) => key.Alignment switch
    {
        TitleAlignment.Left => SKTextAlign.Left,
        TitleAlignment.Right => SKTextAlign.Right,
        TitleAlignment.Automatic when key.Generator == GeneratorCatalog.LowerThird => SKTextAlign.Left,
        _ => SKTextAlign.Center
    };

    /// <summary>Draws the letters, their order and their background into the three colors of one texture.</summary>
    private unsafe TitleSheet DrawTitle(TitleKey key, uint texture)
    {
        var (lower, timer) = (key.Generator == GeneratorCatalog.LowerThird, key.Generator == GeneratorCatalog.Countdown);
        var unit = (float)Math.Min(key.Width, key.Height) * (float)key.Size;
        using var typeface = SKTypeface.FromFamilyName(key.Font ?? "Segoe UI", key.Light ? SKFontStyle.Normal : SKFontStyle.Bold);
        using var font = new SKFont(typeface, unit * (timer ? .24f : lower ? .081f : .16f)) { Edging = SKFontEdging.Antialias, Subpixel = true, Hinting = SKFontHinting.None };
        var texts = new TitleGraphic(key.Text).Lines.ToList();
        var subtitle = key.Subtitle;
        if (key.Ticker)
        {
            texts = [string.Join("   ·   ", texts.Append(subtitle).Select(text => text.Trim()).Where(text => text.Length > 0))];
            subtitle = "";
        }
        var room = key.Ticker ? float.MaxValue : key.Width * (lower ? .70f : .88f);
        var size = Fit(font, texts, room);
        var lines = texts.ConvertAll(text => (Text: text, Size: size));
        if (subtitle.Length > 0)
        {
            font.Size = unit * (lower ? .047f : .055f);
            lines.Add((subtitle, Fit(font, [subtitle], room)));
        }
        const float spacing = 1.2f, baseline = .93f;
        var placed = lines.ConvertAll(line =>
        {
            font.Size = line.Size;
            return (line.Text, line.Size, Width: font.MeasureText(line.Text));
        });
        var (blockWidth, blockHeight) = (Math.Max(1, placed.Max(line => line.Width)), placed.Sum(line => line.Size * spacing));
        var margin = 2 + size * (key.Look switch { TitleLook.Outline => .08f, TitleLook.Shadow => .22f, _ => .02f } + (key.Waves ? .2f : 0));
        var limit = Math.Min(_maxTextureSize, 8192);
        var (sheetWidth, sheetHeight) = (blockWidth + 2 * margin, blockHeight + 2 * margin);
        var scale = Math.Min(1, Math.Min(limit / sheetWidth, limit / sheetHeight));
        using var bitmap = new SKBitmap(Math.Max(1, (int)Math.Ceiling(sheetWidth * scale)), Math.Max(1, (int)Math.Ceiling(sheetHeight * scale)), SKColorType.Rgba8888, SKAlphaType.Opaque);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Black);
        canvas.Scale(bitmap.Width / sheetWidth, bitmap.Height / sheetHeight);

        var count = placed.Sum(line => StringInfo.ParseCombiningCharacters(line.Text).Length);
        using var order = new SKPaint { IsAntialias = false };
        using var letters = new SKPaint { IsAntialias = true, Color = new(255, 0, 0), BlendMode = SKBlendMode.Plus };
        using var blur = key.Look == TitleLook.Shadow ? SKMaskFilter.CreateBlur(SKBlurStyle.Normal, size * .07f) : null;
        using var behind = new SKPaint { IsAntialias = true, Color = new(0, 0, (byte)(key.Look == TitleLook.Shadow ? 215 : 255)), BlendMode = SKBlendMode.Plus, MaskFilter = blur };
        if (key.Look == TitleLook.Outline) (behind.Style, behind.StrokeWidth, behind.StrokeJoin) = (SKPaintStyle.Stroke, size * .13f, SKStrokeJoin.Round);
        var (index, top) = (0, margin);
        foreach (var line in placed)
        {
            font.Size = line.Size;
            var left = margin + AlignmentOf(key) switch { SKTextAlign.Left => 0, SKTextAlign.Right => blockWidth - line.Width, _ => (blockWidth - line.Width) / 2 };
            var starts = StringInfo.ParseCombiningCharacters(line.Text);
            var from = left;
            for (var letter = 0; letter < starts.Length; letter++, index++)
            {
                var to = left + (letter + 1 < starts.Length ? font.MeasureText(line.Text[..starts[letter + 1]]) : line.Width);
                order.Color = new(0, (byte)(1 + (count <= 254 ? index : (int)((long)index * 253 / (count - 1)))), 0);
                canvas.DrawRect(new SKRect(from, top, to, top + line.Size * spacing), order);
                from = to;
            }
            var floor = top + line.Size * baseline;
            if (key.Look == TitleLook.Outline) canvas.DrawText(line.Text, left, floor, SKTextAlign.Left, font, behind);
            else if (key.Look == TitleLook.Shadow) canvas.DrawText(line.Text, left + size * .03f, floor + size * .045f, SKTextAlign.Left, font, behind);
            canvas.DrawText(line.Text, left, floor, SKTextAlign.Left, font, letters);
            top += line.Size * spacing;
        }
        canvas.Flush();
        TitleDrawings++;
        SetTextureOptions();
        _gl!.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
        _gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba8, (uint)bitmap.Width, (uint)bitmap.Height,
            0, PixelFormat.Rgba, PixelType.UnsignedByte, (void*)bitmap.GetPixels());
        return new(texture, key, margin, size * spacing, blockWidth, blockHeight, count);
    }

    /// <summary>Makes the font small enough for the longest line and returns its size.</summary>
    private static float Fit(SKFont font, IEnumerable<string> lines, float width)
    {
        var widest = lines.Max(line => font.MeasureText(line));
        if (widest > width) font.Size *= width / widest;
        return font.Size;
    }

    private void RetireUnusedTitles()
    {
        if (_usedTitles.Count == _titleTextures.Count) return;
        foreach (var (id, title) in _titleTextures)
        {
            if (_usedTitles.Contains(id)) continue;
            _gl!.DeleteTexture(title.Texture);
            _titleTextures.Remove(id);
        }
    }
}
