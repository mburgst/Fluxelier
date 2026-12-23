using System.Security.Cryptography;
using Microsoft.ML.OnnxRuntime;

namespace VideoMixer.Media;

internal static class BundledInferenceModel
{
    public static SessionOptions CreateCpuOptions()
    {
        OrtEnv.Instance().DisableTelemetryEvents();
        return new SessionOptions
        {
            InterOpNumThreads = 1,
            IntraOpNumThreads = 2,
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR
        };
    }

    public static byte[] Read(string directory, string name, int length, string hash)
    {
        using var source = File.OpenRead(Path.Combine(directory, name));
        if (source.Length != length) throw new InvalidDataException($"Unexpected size for bundled model {name}.");
        var bytes = new byte[length];
        source.ReadExactly(bytes);
        if (Convert.ToHexString(SHA256.HashData(bytes)) != hash)
            throw new InvalidDataException($"Unexpected checksum for bundled model {name}.");
        return bytes;
    }
}
