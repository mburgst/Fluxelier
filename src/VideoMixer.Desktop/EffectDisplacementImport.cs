using Avalonia.Platform.Storage;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task ChooseDisplacementImage(EffectAddress address, EffectDefinition effect)
    {
        if (_fileDialogOpen || _importing || !CanEdit()) return;
        var project = _engine.Project;
        var editRevision = _engine.PerformanceLockRevision;
        var previous = effect.DisplacementMap;
        _fileDialogOpen = true;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Choose displacement image",
                FileTypeFilter = [new FilePickerFileType("Images") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.webp", "*.gif"] }]
            });
            if (files.Count == 0 || _closing || !ReferenceEquals(project, _engine.Project) || !CanEdit(editRevision)) return;
            if (files[0].TryGetLocalPath() is not { } path)
            {
                SetStatus("Choose a local image file.");
                return;
            }
            await LoadDisplacementImage(address, effect, previous, path);
        }
        catch (Exception error) { ShowError(error); }
        finally { _fileDialogOpen = false; }
    }

    private Task<bool> LoadDisplacementImage(EffectAddress address, EffectDefinition effect, DisplacementMap? previous, string path) =>
        PrepareMediaJob("Preparing displacement map", token => Task.Run(() => ReadDisplacementImage(path, token), token), image =>
        {
            if (!_engine.SetEffectDisplacementMap(address, effect, previous, new(image, null)))
                throw new InvalidOperationException("The selected displacement effect changed. Choose the file again.");
            SetStatus($"Displacement map · {image.Name} · {image.Width} × {image.Height} · Undo available");
        });

    private static DisplacementImage ReadDisplacementImage(string path, CancellationToken cancellation)
    {
        var pixels = EffectImageDecoder.Read(path, cancellation);
        var (width, height) = (pixels.Width, pixels.Height);
        var offsets = new byte[width * height * 2];
        for (var index = 0; index < offsets.Length; index += 2)
        {
            var source = index * 2;
            // The input is premultiplied. Composite each channel over neutral 128 so transparent map pixels have no offset.
            var neutral = ((255 - pixels.Rgba[source + 3]) * 128 + 127) / 255;
            offsets[index] = (byte)(pixels.Rgba[source] + neutral);
            offsets[index + 1] = (byte)(pixels.Rgba[source + 1] + neutral);
        }

        var name = new string(Path.GetFileName(path).Where(ch => !char.IsControl(ch)).Take(128).ToArray());
        while (true)
        {
            cancellation.ThrowIfCancellationRequested();
            if (DisplacementImage.Encode(name, width, height, offsets) is { } image) return image;
            var smallerWidth = Math.Max(1, width * 3 / 4);
            var smallerHeight = Math.Max(1, height * 3 / 4);
            offsets = ResizeOffsets(offsets, width, height, smallerWidth, smallerHeight, cancellation);
            (width, height) = (smallerWidth, smallerHeight);
        }
    }

    private static byte[] ResizeOffsets(byte[] pixels, int width, int height, int smallerWidth, int smallerHeight,
        CancellationToken cancellation)
    {
        var result = new byte[smallerWidth * smallerHeight * 2];
        for (var y = 0; y < smallerHeight; y++)
        {
            cancellation.ThrowIfCancellationRequested();
            var top = y * height / smallerHeight;
            var bottom = (y + 1) * height / smallerHeight;
            for (var x = 0; x < smallerWidth; x++)
            {
                var left = x * width / smallerWidth;
                var right = (x + 1) * width / smallerWidth;
                var red = 0;
                var green = 0;
                for (var sy = top; sy < bottom; sy++)
                    for (var sx = left; sx < right; sx++)
                    {
                        var source = (sy * width + sx) * 2;
                        red += pixels[source];
                        green += pixels[source + 1];
                    }
                var count = (right - left) * (bottom - top);
                var destination = (y * smallerWidth + x) * 2;
                result[destination] = (byte)((red + count / 2) / count);
                result[destination + 1] = (byte)((green + count / 2) / count);
            }
        }
        return result;
    }
}
