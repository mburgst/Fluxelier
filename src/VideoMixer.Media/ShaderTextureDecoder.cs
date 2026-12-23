using System.Diagnostics;
using VideoMixer.Core;

namespace VideoMixer.Media;

public static class ShaderTextureDecoder
{
    public static async Task<ShaderTexture> ReadAsync(ShaderTextureInput input,CancellationToken cancellation)
    {
        if (input.Channel is < 0 or > 3 || input.Attribution is null || input.Attribution.Length > 4096) throw new InvalidDataException("Invalid texture channel or attribution.");
        var clip = MediaImport.FromFile(input.Path);
        if (clip.Kind != SourceKind.Image) throw new NotSupportedException("Texture channels currently accept PNG, JPEG, BMP and WebP images only.");
        var ffmpeg = FfmpegLocator.Find() ?? throw new FileNotFoundException("Install the local FFmpeg tools before importing texture images.");
        var info = await MediaProbe.ReadAsync(SourceKind.Image,clip.Source,FfmpegLocator.FindProbe(),cancellation);
        var ratio = Math.Min(1.0,ShaderAsset.MaximumDimension/(double)Math.Max(info.Width!.Value,info.Height!.Value));
        var width = Math.Max(1,(int)(info.Width.Value*ratio)); var height = Math.Max(1,(int)(info.Height.Value*ratio));
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation); deadline.CancelAfter(TimeSpan.FromSeconds(8));
        var start = new ProcessStartInfo(ffmpeg) { UseShellExecute = false,CreateNoWindow = true,RedirectStandardOutput = true,RedirectStandardError = true };
        foreach (var arg in new[] { "-hide_banner","-loglevel","error","-nostdin","-threads","1","-protocol_whitelist","file,pipe","-i",clip.Source,
            "-map","0:v:0","-an","-sn","-dn","-filter_threads","1","-vf",$"scale={width}:{height},format=rgba","-frames:v","1","-f","rawvideo","-pix_fmt","rgba","-threads","1","pipe:1" })
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new IOException("Texture decoder did not start.");
        var errors = ReadErrors(process.StandardError);
        try
        {
            var pixels = new byte[width*height*4]; await process.StandardOutput.BaseStream.ReadExactlyAsync(pixels,deadline.Token);
            await process.WaitForExitAsync(deadline.Token);
            if (process.ExitCode != 0) throw new IOException("Texture decode failed: "+await errors);
            return new(input.Channel,width,height,pixels,input.Nearest,input.Repeat,input.FlipY,Path.GetFileName(clip.Source),input.Attribution);
        }
        catch (EndOfStreamException) { throw new IOException("Texture decoder returned no complete image."); }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { throw new TimeoutException("Texture decoding exceeded 8 seconds."); }
        finally
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree:true); } catch (InvalidOperationException) { }
            await process.WaitForExitAsync(); await errors;
        }
    }
    private static async Task<string> ReadErrors(StreamReader reader)
    {
        var tail = ""; var buffer = new char[1024]; int count;
        while ((count = await reader.ReadAsync(buffer)) > 0) { tail += new string(buffer,0,count); if (tail.Length > 2048) tail = tail[^2048..]; }
        return tail.Trim();
    }
}
