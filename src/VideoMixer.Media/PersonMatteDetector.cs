using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Microsoft.ML.OnnxRuntime;

namespace VideoMixer.Media;

/// <summary>Top-left, row-major person probabilities and normalized bounds of the confident foreground.</summary>
public sealed record PersonMatte(ImmutableArray<byte> Pixels, float Left, float Top, float Right, float Bottom)
{
    public const int Size = 192;
}

/// <summary>CPU segmentation for a single worker. Returned masks own their pixels.</summary>
public sealed class PersonMatteDetector : IDisposable
{
    private const string ModelFile = "human_segmentation_pphumanseg_2023mar.onnx";
    private const string ModelHash = "552D8A984054E59B5D773D24B9B12022B22046CEB2BBC4C9AAEACEB36A9DDF24";
    private const int Size = PersonMatte.Size;
    private const int Area = Size * Size;
    private const float Foreground = .55f;
    private const float ConfidentForeground = .82f;
    private readonly InferenceSession _session;
    private readonly float[] _input = new float[3 * Area];
    private readonly float[] _upright = new float[Area];
    private readonly OrtValue[] _sourceValues;
    private bool _disposed;

    public PersonMatteDetector(string? modelsDirectory = null)
    {
        var directory = modelsDirectory ?? Path.Combine(AppContext.BaseDirectory, "PersonModels");
        var model = BundledInferenceModel.Read(directory, ModelFile, 6_163_938, ModelHash);
        using var options = BundledInferenceModel.CreateCpuOptions();
        _session = new InferenceSession(model, options);
        try { _sourceValues = [OrtValue.CreateTensorValueFromMemory(_input, [1, 3, Size, Size])]; }
        catch { _session.Dispose(); throw; }
    }

    public PersonMatte? Detect(ReadOnlySpan<byte> rgba, int width, int height, CancellationToken cancellation = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (width <= 0 || height <= 0 || (long)width * height > int.MaxValue / 4 || rgba.Length != width * height * 4)
            throw new ArgumentException("Expected one tightly packed RGBA frame.", nameof(rgba));
        cancellation.ThrowIfCancellationRequested();
        PrepareInput(rgba, width, height, cancellation);

        using var run = new RunOptions();
        using var registration = cancellation.UnsafeRegister(static state => ((RunOptions)state!).Terminate = true, run);
        try
        {
            using (var upright = Evaluate(run))
                upright[0].GetTensorDataAsSpan<float>().Slice(Area, Area).CopyTo(_upright);

            // Evaluate the same frame upside down so inverted poses can retain arms and hair.
            for (var channel = 0; channel < 3; channel++) Array.Reverse(_input, channel * Area, Area);
            cancellation.ThrowIfCancellationRequested();
            using var rotated = Evaluate(run);
            var inverted = rotated[0].GetTensorDataAsSpan<float>().Slice(Area, Area);
            cancellation.ThrowIfCancellationRequested();
            return SelectMask(inverted);
        }
        catch (OnnxRuntimeException) when (cancellation.IsCancellationRequested)
        {
            cancellation.ThrowIfCancellationRequested();
            throw;
        }
    }

    private IDisposableReadOnlyCollection<OrtValue> Evaluate(RunOptions run) =>
        _session.Run(run, _session.InputNames, _sourceValues, _session.OutputNames);

    private void PrepareInput(ReadOnlySpan<byte> rgba, int width, int height, CancellationToken cancellation)
    {
        // The pinned model expects RGB stretched to its square input, laid out as three normalized planes.
        for (var y = 0; y < Size; y++)
        {
            cancellation.ThrowIfCancellationRequested();
            var sourceY = Math.Clamp((y + .5f) * height / Size - .5f, 0, height - 1f);
            var y0 = (int)sourceY;
            var y1 = Math.Min(height - 1, y0 + 1);
            for (var x = 0; x < Size; x++)
            {
                var sourceX = Math.Clamp((x + .5f) * width / Size - .5f, 0, width - 1f);
                var x0 = (int)sourceX;
                var x1 = Math.Min(width - 1, x0 + 1);
                var first = (y0 * width + x0) * 4;
                var second = (y0 * width + x1) * 4;
                var third = (y1 * width + x0) * 4;
                var fourth = (y1 * width + x1) * 4;
                for (var channel = 0; channel < 3; channel++)
                {
                    var top = rgba[first + channel] + (rgba[second + channel] - rgba[first + channel]) * (sourceX - x0);
                    var bottom = rgba[third + channel] + (rgba[fourth + channel] - rgba[third + channel]) * (sourceX - x0);
                    _input[channel * Area + y * Size + x] = (top + (bottom - top) * (sourceY - y0)) / 127.5f - 1f;
                }
            }
        }
    }

    private PersonMatte? SelectMask(ReadOnlySpan<float> inverted)
    {
        var uprightForeground = 0;
        var invertedForeground = 0;
        var uprightConfident = 0;
        var invertedConfident = 0;
        var overlap = 0;
        for (var i = 0; i < Area; i++)
        {
            var a = _upright[i];
            var b = inverted[Area - 1 - i];
            if (a >= Foreground) uprightForeground++;
            if (b >= Foreground) invertedForeground++;
            if (a >= ConfidentForeground) uprightConfident++;
            if (b >= ConfidentForeground) invertedConfident++;
            if (a >= Foreground && b >= Foreground) overlap++;
        }

        var uprightCredible = Credible(uprightForeground, uprightConfident);
        var invertedCredible = Credible(invertedForeground, invertedConfident);
        if (!uprightCredible && !invertedCredible) return null;

        float invertedWeight;
        if (!invertedCredible) invertedWeight = 0;
        else if (!uprightCredible) invertedWeight = 1;
        else if (overlap * 2 < uprightForeground + invertedForeground - overlap)
            invertedWeight = invertedConfident > uprightConfident ? 1 : 0;
        else
        {
            // Favor the view with more unambiguous foreground. Blend close, overlapping
            // views to avoid visible jumps when their confidence changes during a turn.
            var confidenceDifference = (float)(invertedConfident - uprightConfident) /
                Math.Max(uprightConfident, invertedConfident);
            invertedWeight = Math.Clamp(.5f + confidenceDifference / .16f, 0, 1);
        }

        var pixels = new byte[Area];
        var left = Size;
        var top = Size;
        var right = 0;
        var bottom = 0;
        for (var i = 0; i < Area; i++)
        {
            var score = _upright[i] * (1 - invertedWeight) + inverted[Area - 1 - i] * invertedWeight;
            pixels[i] = float.IsFinite(score) ? (byte)Math.Clamp(MathF.Round(score * 255f), 0, 255) : (byte)0;
            if (!(score >= Foreground)) continue;
            var x = i % Size;
            var y = i / Size;
            left = Math.Min(left, x);
            top = Math.Min(top, y);
            right = Math.Max(right, x + 1);
            bottom = Math.Max(bottom, y + 1);
        }
        return new PersonMatte(ImmutableCollectionsMarshal.AsImmutableArray(pixels), (float)left / Size, (float)top / Size,
            (float)right / Size, (float)bottom / Size);

        static bool Credible(int foreground, int confident) => confident >= 100 && confident * 2 >= foreground;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _sourceValues[0].Dispose();
        _session.Dispose();
        Array.Clear(_input);
        Array.Clear(_upright);
    }
}
