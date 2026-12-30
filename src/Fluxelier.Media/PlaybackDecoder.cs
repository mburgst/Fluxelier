using System.Diagnostics;

namespace Fluxelier.Media;

/// <summary>A decision for one file decoder. An actual D3D11 frame is required before reporting hardware use.</summary>
internal sealed record PlaybackDecoder(string Name, string? Note = null, string? TransferFormat = null)
{
    internal static readonly PlaybackDecoder Cpu = new("CPU");
    internal static readonly PlaybackDecoder Checking = new("Checking", "Checking video format for D3D11.");
    internal static readonly PlaybackDecoder Hap = new("Hap textures");

    internal static PlaybackDecoder Choose(MediaMetadata info, bool windows)
    {
        if (!windows) return new("CPU", "D3D11 needs Windows.");
        var label = info.Codec switch
        {
            "h264" => "H.264",
            "hevc" => "HEVC",
            "av1" => "AV1",
            _ => null
        };
        if (label is null) return new("CPU", "D3D11 is reserved for H.264, HEVC and AV1.");
        // Preserve alpha, chroma and range on other formats. A driver can still reject the file's profile.
        var transfer = info.PixelFormat switch
        {
            "yuv420p" => "nv12",
            "yuv420p10le" => "p010le",
            _ => null
        };
        return transfer is null
            ? new("CPU", $"{label} · D3D11 needs 8 or 10 bit 4:2:0.")
            : new("Opening", $"{label} · waiting for a D3D11 frame.", transfer);
    }

    internal PlaybackDecoder Confirmed() => new("D3D11", TransferFormat == "p010le" ? "10 bit · P010" : "8 bit · NV12", TransferFormat);

    internal static PlaybackDecoder Fallback(bool timedOut) => new("CPU fallback", timedOut
        ? "D3D11 took too long to deliver a frame. Using software for this clip."
        : "D3D11 could not deliver a frame. Using software for this clip.");

    internal void ConfigureInput(ProcessStartInfo start)
    {
        if (TransferFormat is null) return;
        // A hardware-only decoder can otherwise keep failing on every packet in an infinite loop.
        foreach (var arg in new[] { "-xerror", "-hwaccel", "d3d11va", "-hwaccel_output_format", "d3d11" })
            start.ArgumentList.Add(arg);
    }

    // Require a hardware surface. A silent software fallback inside FFmpeg would make the status misleading.
    internal string TransferFilter => TransferFormat is null ? "" : $"hwdownload,format={TransferFormat},";
}
