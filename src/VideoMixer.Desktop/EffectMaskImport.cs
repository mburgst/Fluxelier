using Avalonia.Platform.Storage;
using SkiaSharp;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task ChooseEffectMask(EffectAddress address, EffectDefinition effect)
    {
        if (_fileDialogOpen || _importing || !CanEdit()) return;
        var project = _engine.Project;
        var editRevision = _engine.PerformanceLockRevision;
        var previous = effect.ImageMask;
        _fileDialogOpen = true;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Choose image / text mask",
                FileTypeFilter = [new FilePickerFileType("PNG image") { Patterns = ["*.png"] }]
            });
            if (files.Count == 0 || _closing || !ReferenceEquals(_engine.Project, project) || !CanEdit(editRevision)) return;
            if (files[0].TryGetLocalPath() is not { } path)
            {
                SetStatus("Choose a local PNG file.");
                return;
            }
            await LoadEffectMask(address, effect, previous, path);
        }
        catch (Exception error) { ShowError(error); }
        finally { _fileDialogOpen = false; }
    }

    private Task<bool> LoadEffectMask(EffectAddress address, EffectDefinition effect, ImageMaskData? previous, string path) =>
        PrepareMediaJob("Preparing PNG mask", token => Task.Run(() => PngMaskImporter.Read(path, token), token), image =>
        {
            if (!_engine.SetEffectImageMask(address, effect, previous, image))
                throw new InvalidOperationException("The selected mask effect changed. Choose the file again.");
            SetStatus($"Mask set · {image.Name} · {image.Width} × {image.Height} · Undo available");
        });
}

internal static class PngMaskImporter
{
    private const int MaximumFileBytes = 64 * 1024 * 1024;
    private const long MaximumSourcePixels = 40_000_000;

    public static ImageMaskData Read(string path, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        using var input = File.OpenRead(path);
        if (input.Length is 0 or > MaximumFileBytes) throw new InvalidDataException("Choose a PNG up to 64 MiB.");
        using var codec = SKCodec.Create(input);
        if (codec is null || codec.EncodedFormat != SKEncodedImageFormat.Png)
            throw new InvalidDataException("The selected file is not a PNG image.");
        var info = codec.Info;
        if (info.Width < 1 || info.Height < 1 || (long)info.Width * info.Height > MaximumSourcePixels)
            throw new InvalidDataException("Choose a PNG up to 40 megapixels.");

        var layout = new SKImageInfo(info.Width, info.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var source = new SKBitmap(layout);
        if (source.GetPixels() == IntPtr.Zero || codec.GetPixels(layout, source.GetPixels(), source.RowBytes, SKCodecOptions.Default) != SKCodecResult.Success)
            throw new InvalidDataException("The PNG image could not be decoded completely.");

        var name = new string(Path.GetFileName(path).Where(ch => !char.IsControl(ch)).Take(128).ToArray());
        var side = Math.Min(ImageMaskData.MaximumDimension, Math.Max(layout.Width, layout.Height));
        while (true)
        {
            cancellation.ThrowIfCancellationRequested();
            var ratio = side / (double)Math.Max(layout.Width, layout.Height);
            var width = Math.Max(1, (int)Math.Round(layout.Width * ratio));
            var height = Math.Max(1, (int)Math.Round(layout.Height * ratio));
            using var resized = ratio == 1 ? null :
                source.Resize(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul),
                    new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear))
                    ?? throw new InvalidDataException("The PNG image could not be resized.");
            var bitmap = resized ?? source;
            var pixels = bitmap.GetPixelSpan();
            var coverage = new byte[width * height * 2];
            for (var y = 0; y < height; y++)
                for (var x = 0; x < width; x++)
                {
                    var src = y * bitmap.RowBytes + x * 4;
                    var dst = (y * width + x) * 2;
                    coverage[dst] = pixels[src + 3];
                    coverage[dst + 1] = (byte)((54 * pixels[src] + 183 * pixels[src + 1] + 19 * pixels[src + 2] + 128) >> 8);
                }
            if (ImageMaskData.Encode(name, width, height, coverage) is { } mask) return mask;
            side = side * 3 / 4;
        }
    }
}
