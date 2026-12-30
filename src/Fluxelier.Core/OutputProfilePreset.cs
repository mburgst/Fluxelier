using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Fluxelier.Core;

/// <summary>One screen's geometry and calibration. The file has no fields for set or device identities.</summary>
public sealed class OutputProfilePreset
{
    public const string Extension = ".output.json";
    public const int MaximumBytes = 512 * 1024;
    private const string SizeError = "Output preset exceeds 512 KiB.";
    private const string Format = "Fluxelier.OutputProfile";
    private const int Version = 1;
    private static readonly JsonSerializerOptions Options = new()
    {
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        MaxDepth = 12,
        Converters = { new JsonStringEnumConverter<OutputFit>(allowIntegerValues: false) }
    };

    private sealed record FileData(string Format, int Version, string Name, int Width, int Height,
        OutputCalibration Calibration, ImmutableArray<SliceData> Slices);

    private sealed record SliceData(string Name, bool Enabled, OutputRect Source, OutputQuad Destination,
        int QuarterTurns, bool FlipX, bool FlipY, OutputFit Fit, OutputPolygonMask? Mask, OutputMesh? Mesh)
    {
        public OutputSlice Place(OutputSlice local) => local with
        {
            Name = Name, Enabled = Enabled, Source = Source, Destination = Destination,
            QuarterTurns = QuarterTurns, FlipX = FlipX, FlipY = FlipY, Fit = Fit, Mask = Mask, Mesh = Mesh
        };
    }

    private readonly FileData _data;
    public string Name => _data.Name;
    public int Width => _data.Width;
    public int Height => _data.Height;
    public int SliceCount => _data.Slices.Length;

    private OutputProfilePreset(FileData data)
    {
        if (data.Format != Format || data.Version != Version)
            throw new InvalidDataException("Unsupported output preset format or version.");
        if (!ShowState.ValidName(data.Name) || data.Name.Any(char.IsControl))
            throw new InvalidDataException("Enter a preset name of up to 64 characters.");
        if (data.Slices.IsDefaultOrEmpty || data.Slices.Length > OutputConfiguration.MaxSlices ||
            data.Slices.Any(slice => slice is null || !ShowState.ValidName(slice.Name) || slice.Name.Any(char.IsControl)))
            throw new InvalidDataException("The preset needs one to eight named slices.");
        _data = data;
        // Validate even when a caller only wants to inspect the file, using the same rules as Apply outputs.
        ApplyTo(new());
    }

    public static OutputProfilePreset Capture(OutputProfile profile, string name)
    {
        if (!OutputConfiguration.IsValid(new() { Profiles = [profile] }))
            throw new InvalidDataException("Correct the output profile before saving a preset.");
        return new(new(Format, Version, name.Trim(), profile.Width, profile.Height, profile.Calibration,
            [.. profile.Slices.Select(s => new SliceData(s.Name, s.Enabled, s.Source, s.Destination,
                s.QuarterTurns, s.FlipX, s.FlipY, s.Fit, s.Mask, s.Mesh))]));
    }

    /// <summary>Keep the destination screen and each existing input in order. New positions inherit the profile route.</summary>
    public OutputProfile ApplyTo(OutputProfile target)
    {
        var result = target with
        {
            Width = Width, Height = Height, Calibration = _data.Calibration,
            Slices = [.. _data.Slices.Select((slice, i) => slice.Place(i < target.Slices.Length ? target.Slices[i] : new()))]
        };
        if (!OutputConfiguration.IsValid(new() { Profiles = [result] }))
            throw new InvalidDataException("Invalid output size, slice geometry, mask, mesh or screen matching.");
        return result;
    }

    // Opening a file on a disconnected share can block even when the subsequent reads and writes are async.
    public Task SaveAsync(string path, CancellationToken cancellation = default) => Task.Run(async () =>
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(_data, Options);
        if (bytes.Length > MaximumBytes) throw new InvalidDataException(SizeError);
        await AtomicFile.ReplaceAsync(Path.GetFullPath(path), bytes, cancellation);
    }, cancellation);

    public static Task<OutputProfilePreset> LoadAsync(string path, CancellationToken cancellation = default) => Task.Run(async () =>
    {
        var bytes = await AtomicFile.ReadBoundedAsync(path, MaximumBytes, SizeError, cancellation);
        cancellation.ThrowIfCancellationRequested();
        try
        {
            var data = JsonSerializer.Deserialize<FileData>(bytes, Options) ?? throw new InvalidDataException("Empty output preset.");
            return new OutputProfilePreset(data);
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("Invalid output preset. Choose a Fluxelier output preset file.", error);
        }
    }, cancellation);
}
