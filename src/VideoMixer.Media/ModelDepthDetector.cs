using System.Security.Cryptography;
using Microsoft.ML.OnnxRuntime;

namespace VideoMixer.Media;

internal sealed record ModelDepthMap(int Width, int Height, byte[] Nearness);

/// <summary>Relative inverse depth. The input is premultiplied RGBA in OpenGL row order.</summary>
internal sealed class ModelDepthDetector : IDisposable
{
    private const string ModelName = "depth-anything-v2-small-q4.onnx";
    private const string ModelHash = "5D55B02762E1907589158AF3E366BD61DDF648155852A07BBF5E3A074639FCF8";
    private const int ModelBytes = 27_404_416;
    internal const int MaximumSide = 224;
    internal const int PatchSize = 14;
    private readonly InferenceSession _session;
    private readonly float[] _input = new float[3 * MaximumSide * MaximumSide];
    private readonly int[] _histogram = new int[256];

    internal ModelDepthDetector()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "DepthModels", ModelName);
        // Keep the verified file open without write/delete sharing while ONNX Runtime reads it.
        using var model = File.OpenRead(path);
        if (model.Length != ModelBytes || Convert.ToHexString(SHA256.HashData(model)) != ModelHash)
            throw new InvalidDataException("The bundled Depth Anything model did not match its checksum.");
        using var options = BundledInferenceModel.CreateCpuOptions();
        _session = new InferenceSession(path, options);
    }

    internal static (int Width, int Height) InputSize(int width, int height)
    {
        var scale = MaximumSide / (double)Math.Max(width, height);
        return (Scale(width), Scale(height));

        int Scale(int side) => Math.Max(4, (int)Math.Round(side * scale / PatchSize)) * PatchSize;
    }

    internal ModelDepthMap? Estimate(byte[] bottomUp, int width, int height, CancellationToken cancellation)
    {
        var area = width * height;
        PrepareInput(bottomUp, width, height, area);
        using var source = OrtValue.CreateTensorValueFromMemory<float>(OrtMemoryInfo.DefaultInstance, _input.AsMemory(0, area * 3),
            [1, 3, height, width]);
        using var run = new RunOptions();
        using var registration = cancellation.UnsafeRegister(static value => ((RunOptions)value!).Terminate = true, run);
        cancellation.ThrowIfCancellationRequested();
        using var output = _session.Run(run, _session.InputNames, [source], _session.OutputNames);
        var values = output[0].GetTensorDataAsSpan<float>();
        if (values.Length != area) throw new InvalidDataException("Unexpected model depth dimensions.");
        return Normalize(values, width, height);
    }

    private void PrepareInput(byte[] pixels, int width, int height, int area)
    {
        for (var y = 0; y < height; y++)
        {
            var source = (height - 1 - y) * width * 4;
            var destination = y * width;
            for (var x = 0; x < width; x++, source += 4, destination++)
            {
                var alpha = Math.Max(1f, pixels[source + 3]);
                _input[destination] = (Math.Min(1f, pixels[source] / alpha) - .485f) / .229f;
                _input[area + destination] = (Math.Min(1f, pixels[source + 1] / alpha) - .456f) / .224f;
                _input[2 * area + destination] = (Math.Min(1f, pixels[source + 2] / alpha) - .406f) / .225f;
            }
        }
    }

    private ModelDepthMap? Normalize(ReadOnlySpan<float> values, int width, int height)
    {
        var minimum = float.PositiveInfinity;
        var maximum = float.NegativeInfinity;
        foreach (var value in values)
        {
            if (!float.IsFinite(value)) return null;
            minimum = Math.Min(minimum, value);
            maximum = Math.Max(maximum, value);
        }
        if (maximum - minimum < 1e-5f) return null;
        Array.Clear(_histogram);
        var range = 255f / (maximum - minimum);
        foreach (var value in values) _histogram[Bucket(value)]++;
        var low = Percentile(values.Length * 2 / 100);
        var high = Percentile(values.Length * 98 / 100);
        if (high <= low) return null;
        var result = new byte[values.Length];
        var scale = 255f / (high - low);
        for (var i = 0; i < result.Length; i++)
            result[i] = (byte)Math.Clamp((int)(((values[i] - minimum) * range - low) * scale), 0, 255);
        return new(width, height, result);

        int Bucket(float value) => Math.Clamp((int)((value - minimum) * range), 0, 255);
    }

    private int Percentile(int count)
    {
        for (var i = 0; i < _histogram.Length; i++)
            if ((count -= _histogram[i]) < 0) return i;
        return 255;
    }

    public void Dispose() => _session.Dispose();
}
