using System.Collections.Immutable;
using System.Numerics;
using Microsoft.ML.OnnxRuntime;

namespace VideoMixer.Media;

/// <summary>Camera-relative coordinates with a top-left origin. Cropped joints may lie outside the image.</summary>
public readonly record struct HandPoint(float X, float Y);

public sealed record HandLandmarkResult(ImmutableArray<HandPoint> Points, float Confidence);

/// <summary>CPU inference for one hand. Create, call and dispose on a single worker.</summary>
public sealed class HandLandmarkDetector : IDisposable
{
    private const string PalmFile = "palm_detection_mediapipe_2023feb.onnx";
    private const string HandFile = "handpose_estimation_mediapipe_2023feb.onnx";
    private const string PalmHash = "78FF51C38496B7FC8B8EBDB6CC8C1ABB02FA6C38427C6848254CDABA57FCCE7C";
    private const string HandHash = "DB0898AE717B76B075D9BF563AF315B29562E11F8DF5027A1EF07B02BEF6D81C";
    private const int PalmInputSize = 192, HandInputSize = 224, AnchorCount = 2016, LandmarkCount = 21;
    private const float MinimumPalmScore = .60f, MinimumHandScore = .80f;
    private static readonly string[] Inputs = ["input_1"];
    private static readonly string[] Outputs = ["Identity", "Identity_1"];
    private readonly Stage _palm, _hand;
    private bool _disposed;

    public HandLandmarkDetector(string? modelsDirectory = null)
    {
        var directory = modelsDirectory ?? Path.Combine(AppContext.BaseDirectory, "HandModels");
        using var options = BundledInferenceModel.CreateCpuOptions();
        // These are bundled assets, not arbitrary user-supplied ONNX graphs. Load the exact bytes checked.
        // The pinned models' input and output contracts are given by the OpenCV Zoo 2023feb graphs.
        var palm = new Stage(BundledInferenceModel.Read(directory, PalmFile, 3_905_734, PalmHash), PalmInputSize, options);
        try
        {
            _hand = new Stage(BundledInferenceModel.Read(directory, HandFile, 4_099_621, HandHash), HandInputSize, options);
            _palm = palm;
        }
        catch
        {
            palm.Dispose();
            throw;
        }
    }

    public HandLandmarkResult? Detect(ReadOnlySpan<byte> rgba, int width, int height, CancellationToken cancellation = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (width <= 0 || height <= 0 || (long)width * height > int.MaxValue / 4 || rgba.Length != width * height * 4)
            throw new ArgumentException("Expected one tightly packed RGBA frame.", nameof(rgba));
        cancellation.ThrowIfCancellationRequested();

        var scale = (float)PalmInputSize / Math.Max(width, height);
        var fittedWidth = (int)Math.Clamp(Math.Round(width * (double)PalmInputSize / Math.Max(width, height)), 1, PalmInputSize);
        var fittedHeight = (int)Math.Clamp(Math.Round(height * (double)PalmInputSize / Math.Max(width, height)), 1, PalmInputSize);
        var padding = new Vector2((PalmInputSize - fittedWidth) / 2, (PalmInputSize - fittedHeight) / 2);
        Array.Clear(_palm.Input);
        PackRgb(rgba, width, height, _palm.Input, PalmInputSize, (int)padding.X, (int)padding.Y,
            fittedWidth, fittedHeight, Vector2.Zero, new((float)width / fittedWidth, 0), new(0, (float)height / fittedHeight));

        using var run = new RunOptions();
        using var registration = cancellation.UnsafeRegister(static state => ((RunOptions)state!).Terminate = true, run);
        try
        {
            using var palms = _palm.Run(run);
            var boxes = palms[0].GetTensorDataAsSpan<float>();
            var scores = palms[1].GetTensorDataAsSpan<float>();
            PalmCandidate? rejected = null;
            for (var attempt = 0; attempt < 2; attempt++)
            {
                cancellation.ThrowIfCancellationRequested();
                var palm = FindPalm(boxes, scores, padding, scale, width, height, rejected);
                if (palm is not { } candidate) return null;
                if (ReadLandmarks(rgba, width, height, boxes, candidate, run) is { } hand)
                {
                    cancellation.ThrowIfCancellationRequested();
                    return hand;
                }
                rejected = candidate;
            }
            cancellation.ThrowIfCancellationRequested();
            return null;
        }
        catch (OnnxRuntimeException) when (cancellation.IsCancellationRequested)
        {
            cancellation.ThrowIfCancellationRequested();
            throw;
        }
    }

    private HandLandmarkResult? ReadLandmarks(ReadOnlySpan<byte> rgba, int width, int height, ReadOnlySpan<float> boxes,
        PalmCandidate palm, RunOptions run)
    {
        var coordinates = boxes.Slice(palm.Index * 18 + 4, 14);
        var wrist = new Vector2(coordinates[0], coordinates[1]);
        var middleBase = new Vector2(coordinates[4], coordinates[5]);
        var heading = middleBase - wrist;
        if (!float.IsFinite(heading.LengthSquared()) || heading.LengthSquared() < 1f) return null;
        var down = -Vector2.Normalize(heading);
        var right = new Vector2(down.Y, -down.X);
        var minimum = new Vector2(float.PositiveInfinity);
        var maximum = new Vector2(float.NegativeInfinity);
        for (var index = 0; index < coordinates.Length; index += 2)
        {
            var point = (new Vector2(coordinates[index], coordinates[index + 1]) + palm.Offset) / palm.Scale;
            var aligned = new Vector2(Vector2.Dot(point, right), Vector2.Dot(point, down));
            minimum = Vector2.Min(minimum, aligned);
            maximum = Vector2.Max(maximum, aligned);
        }

        var extent = maximum - minimum;
        var side = Math.Max(extent.X, extent.Y) * 3;
        if (!float.IsFinite(side) || side < 16 || side > 3 * Math.Max(width, height)) return null;
        // In the cuff-up aligned view, extend the crop toward the fingers.
        var alignedCenter = (minimum + maximum) * .5f - new Vector2(0, extent.Y * .4f);
        var center = right * alignedCenter.X + down * alignedCenter.Y;
        var corner = center - (right + down) * (side * .5f);
        var horizontal = right * (side / HandInputSize);
        var vertical = down * (side / HandInputSize);
        PackRgb(rgba, width, height, _hand.Input, HandInputSize, 0, 0, HandInputSize, HandInputSize, corner, horizontal, vertical);

        using var result = _hand.Run(run);
        var points = result[0].GetTensorDataAsSpan<float>();
        var score = result[1].GetTensorDataAsSpan<float>()[0];
        if (!float.IsFinite(score) || score < MinimumHandScore) return null;

        var hand = ImmutableArray.CreateBuilder<HandPoint>(LandmarkCount);
        var frameSize = new Vector2(width, height);
        var visible = 0;
        for (var index = 0; index < LandmarkCount; index++)
        {
            var point = (corner + horizontal * points[index * 3] + vertical * points[index * 3 + 1]) / frameSize;
            if (!float.IsFinite(point.X) || !float.IsFinite(point.Y) || point.X is < -.25f or > 1.25f || point.Y is < -.25f or > 1.25f)
                return null;
            if (point.X is >= 0 and <= 1 && point.Y is >= 0 and <= 1) visible++;
            hand.Add(new HandPoint(point.X, point.Y));
        }
        if (visible < 7) return null;

        var spanX = (hand[9].X - hand[0].X) * width;
        var spanY = (hand[9].Y - hand[0].Y) * height;
        if (spanX * spanX + spanY * spanY < 16) return null;
        return new(hand.MoveToImmutable(), Math.Min(score, palm.Score));
    }

    private static PalmCandidate? FindPalm(ReadOnlySpan<float> boxes, ReadOnlySpan<float> scores, Vector2 padding,
        float scale, int width, int height, PalmCandidate? rejected)
    {
        // The fixed-size SSD anchors have two predictions for each stride-8 cell, six for stride-16.
        // Both levels' decoder coordinates are pixels in the letterboxed 192 x 192 image.
        var bestScore = MathF.Log(MinimumPalmScore / (1 - MinimumPalmScore));
        PalmCandidate? best = null;
        for (var index = 0; index < AnchorCount; index++)
        {
            var score = scores[index];
            if (!float.IsFinite(score) || score <= bestScore) continue;
            var count8 = 24 * 24 * 2;
            var grid = index < count8 ? 24 : 12;
            var cell = index < count8 ? index / 2 : (index - count8) / 6;
            var anchor = new Vector2(cell % grid + .5f, cell / grid + .5f) * (PalmInputSize / grid);
            var offset = anchor - padding;
            var values = boxes.Slice(index * 18, 4);
            var middle = (new Vector2(values[0], values[1]) + offset) / scale;
            var extent = new Vector2(values[2], values[3]) / scale;
            if (!float.IsFinite(middle.X) || !float.IsFinite(middle.Y) || !float.IsFinite(extent.X) || !float.IsFinite(extent.Y) ||
                extent.X < 4 || extent.Y < 4 || middle.X < 0 || middle.X > width || middle.Y < 0 || middle.Y > height)
                continue;

            var box = new PalmBox(middle - extent * .5f, middle + extent * .5f);
            if (rejected is { } previous && box.Overlap(previous.Bounds) > .30f) continue;
            bestScore = score;
            best = new(index, 1 / (1 + MathF.Exp(-score)), offset, scale, box);
        }
        return best;
    }

    private static void PackRgb(ReadOnlySpan<byte> rgba, int width, int height, Span<float> tensor, int stride, int left, int top,
        int columns, int rows, Vector2 corner, Vector2 horizontal, Vector2 vertical)
    {
        var sampleStart = corner + (horizontal + vertical) * .5f - new Vector2(.5f);
        for (var row = 0; row < rows; row++)
        {
            var sample = sampleStart + row * vertical;
            var at = ((row + top) * stride + left) * 3;
            for (var col = 0; col < columns; col++, at += 3, sample += horizontal)
            {
                if (sample.X < -.5f || sample.Y < -.5f || sample.X >= width - .5f || sample.Y >= height - .5f)
                {
                    tensor[at] = tensor[at + 1] = tensor[at + 2] = 0;
                    continue;
                }

                var x = Math.Clamp(sample.X, 0, width - 1);
                var y = Math.Clamp(sample.Y, 0, height - 1);
                var ix = (int)x;
                var iy = (int)y;
                var secondX = Math.Min(ix + 1, width - 1);
                var secondY = Math.Min(iy + 1, height - 1);
                var a = (iy * width + ix) * 4;
                var b = (iy * width + secondX) * 4;
                var c = (secondY * width + ix) * 4;
                var d = (secondY * width + secondX) * 4;
                var xf = x - ix;
                var yf = y - iy;
                for (var channel = 0; channel < 3; channel++)
                {
                    var firstRow = rgba[a + channel] + (rgba[b + channel] - rgba[a + channel]) * xf;
                    var secondRow = rgba[c + channel] + (rgba[d + channel] - rgba[c + channel]) * xf;
                    tensor[at + channel] = (firstRow + (secondRow - firstRow) * yf) * (1f / 255f);
                }
            }
        }
    }

    private readonly record struct PalmCandidate(int Index, float Score, Vector2 Offset, float Scale, PalmBox Bounds);

    private readonly record struct PalmBox(Vector2 Min, Vector2 Max)
    {
        private float Area => (Max.X - Min.X) * (Max.Y - Min.Y);
        public float Overlap(PalmBox other)
        {
            var intersection = Vector2.Max(Vector2.Zero, Vector2.Min(Max, other.Max) - Vector2.Max(Min, other.Min));
            var area = intersection.X * intersection.Y;
            return area / (Area + other.Area - area);
        }
    }

    private sealed class Stage : IDisposable
    {
        private readonly InferenceSession _session;
        private readonly OrtValue[] _inputValues;
        public float[] Input { get; }

        public Stage(byte[] model, int size, SessionOptions options)
        {
            Input = new float[size * size * 3];
            var value = OrtValue.CreateTensorValueFromMemory(Input, [1, size, size, 3]);
            try { _session = new InferenceSession(model, options); }
            catch { value.Dispose(); throw; }
            _inputValues = [value];
        }

        public IDisposableReadOnlyCollection<OrtValue> Run(RunOptions run) => _session.Run(run, Inputs, _inputValues, Outputs);

        public void Dispose()
        {
            _session.Dispose();
            _inputValues[0].Dispose();
            Array.Clear(Input);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _hand.Dispose();
        _palm.Dispose();
    }
}
