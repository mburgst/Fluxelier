using Silk.NET.OpenGL;
using SkiaSharp;
using VideoMixer.Core;

namespace VideoMixer.Desktop.Rendering;

public sealed partial class MixerSurface
{
    private sealed record TitleTexture(uint Texture, int Width, int Height, string Style, TitleGraphic Graphic, int Remaining);
    private readonly Dictionary<Guid, TitleTexture> _titleTextures = [];
    private readonly HashSet<Guid> _usedTitles = [];

    private unsafe void BindTitle(ClipDefinition clip, Guid id, double time)
    {
        var graphic = TitleGraphic.For(clip);
        var remaining = clip.Source is GeneratorCatalog.Countdown ? (int)Math.Ceiling(Math.Max(0, graphic.Seconds-time)) : 0;
        var scale = Math.Min(1, 960d/Math.Max(_width, _height));
        var width = Math.Max(16, (int)Math.Round(_width*scale));
        var height = Math.Max(16, (int)Math.Round(_height*scale));
        var existing = _titleTextures.GetValueOrDefault(id);
        var gl = _gl!;
        var texture = existing?.Texture ?? gl.GenTexture();
        BindInput(texture);
        _usedTitles.Add(id);
        var next = new TitleTexture(texture, width, height, clip.Source, graphic, remaining);
        if (next == existing) return;
        using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        DrawTitle(canvas, width, height, clip.Source, graphic, remaining);
        SetTextureOptions();
        gl.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
        gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba8, (uint)width, (uint)height,
            0, PixelFormat.Rgba, PixelType.UnsignedByte, (void*)bitmap.GetPixels());
        _titleTextures[id] = next;
    }

    private static void DrawTitle(SKCanvas canvas, int width, int height, string style, TitleGraphic graphic, int remaining)
    {
        canvas.Clear(SKColors.Transparent);
        var lower = style == GeneratorCatalog.LowerThird;
        var timer = style == GeneratorCatalog.Countdown;
        var unit = Math.Min(width, height);
        var available = width*(lower ? .70f : .88f);
        using var typeface = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold);
        using var font = new SKFont(typeface, unit*(timer ? .24f : lower ? .081f : .16f));
        var foreground = new SKColor((byte)(graphic.Color>>16),(byte)(graphic.Color>>8),(byte)graphic.Color);
        using var paint = new SKPaint { IsAntialias = true, Color = foreground };
        var title = timer ? $"{remaining/60:00}:{remaining%60:00}" : graphic.Text;
        var y = height*(lower ? .82f : .52f);
        using var badge = new SKPaint { IsAntialias = true, Color = new SKColor(12, 18, 30, 226) };
        var hasSubtitle = graphic.Subtitle.Length > 0;
        if (lower)
        {
            canvas.DrawRoundRect(new SKRect(width*.05f, height*.70f, width*.84f, height*.94f), unit*.025f, unit*.025f, badge);
            badge.Color = new SKColor(52, 220, 184);
            canvas.DrawRect(width*.05f, height*.73f, unit*.008f, height*.18f, badge);
        }
        var alignment = graphic.Alignment switch
        {
            TitleAlignment.Left => SKTextAlign.Left, TitleAlignment.Right => SKTextAlign.Right,
            TitleAlignment.Automatic when lower => SKTextAlign.Left, _ => SKTextAlign.Center
        };
        var x = alignment switch
        {
            SKTextAlign.Left => width*(lower ? .085f : .06f),
            SKTextAlign.Right => width*(lower ? .8f : .94f),
            _ => width*(lower ? .445f : .5f)
        };
        var titleSize = font.Size;
        var subtitle = timer && graphic.Text.Length > 0 ? graphic.Text : graphic.Subtitle;
        var subSize = unit*(lower ? .047f : .055f);
        if (!lower)
        {
            font.Size = subSize;
            var titleWidth = Math.Min(available, font.MeasureText(subtitle));
            font.Size = titleSize;
            titleWidth = Math.Max(titleWidth, Math.Min(available, font.MeasureText(title)));
            var left = alignment == SKTextAlign.Left ? x : alignment == SKTextAlign.Right ? x-titleWidth : x-titleWidth*.5f;
            var edge = unit*.04f;
            canvas.DrawRoundRect(new SKRect(left-edge, y-font.Size-edge, left+titleWidth+edge,
                y+unit*(hasSubtitle || timer && graphic.Text.Length > 0 ? .12f : .05f)), unit*.025f, unit*.025f, badge);
        }
        Fit(font, title, available);
        canvas.DrawText(title, x, y, alignment, font, paint);
        if (subtitle.Length == 0) return;
        font.Size = subSize;
        Fit(font, subtitle, available);
        canvas.DrawText(subtitle, x, y+unit*(lower ? .073f : .09f), alignment, font, paint);
    }

    private static void Fit(SKFont font, string text, float width)
    {
        var measured = font.MeasureText(text);
        if (measured > width) font.Size *= width/measured;
    }

    private void RetireUnusedTitles()
    {
        if (_usedTitles.Count == _titleTextures.Count) return;
        foreach (var id in _titleTextures.Keys.Where(id => !_usedTitles.Contains(id)).ToArray())
        {
            _gl!.DeleteTexture(_titleTextures[id].Texture);
            _titleTextures.Remove(id);
        }
    }
}
