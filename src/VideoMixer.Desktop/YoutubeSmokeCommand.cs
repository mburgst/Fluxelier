using System.Text.Json;
using VideoMixer.Core;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

/// <summary>Explicit network test only; never called by startup or the regular verification suite.</summary>
internal static class YoutubeSmokeCommand
{
    internal static async Task<int> RunAsync(string url,string reportPath)
    {
        reportPath = Path.GetFullPath(reportPath); var directory = Path.GetDirectoryName(reportPath)!; Directory.CreateDirectory(directory);
        try
        {
            var tools = YoutubeTools.Find();
            var importer = new YoutubeImporter(new YtdlpSource(tools),tools.Ffmpeg,tools.Ffprobe,Path.Combine(directory,"youtube-online-cache"));
            var progress = new InlineProgress(p => File.WriteAllText(reportPath+".progress",p.Stage+" "+p.Fraction?.ToString("P0")+" "+p.Detail));
            var result = await importer.ImportAsync(url,720,progress:progress);
            var metadata = await MediaProbe.ReadAsync(SourceKind.Video,result.Clip.Source,tools.Ffprobe);
            var repeated = await importer.ImportAsync(url,720);
            if (!repeated.Reused || repeated.Clip.Source != result.Clip.Source) throw new IOException("Cache reuse failed.");
            await File.WriteAllTextAsync(reportPath,JsonSerializer.Serialize(new { passed = true, result.Clip, Metadata = metadata, CacheReused = repeated.Reused },new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        catch (Exception error)
        {
            await File.WriteAllTextAsync(reportPath,JsonSerializer.Serialize(new { passed = false, error = error.ToString() },new JsonSerializerOptions { WriteIndented = true })); return 1;
        }
    }
    private sealed class InlineProgress(Action<YoutubeProgress> report) : IProgress<YoutubeProgress> { public void Report(YoutubeProgress value) => report(value); }
}
