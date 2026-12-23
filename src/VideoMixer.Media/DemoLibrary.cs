using System.Text.Json;
using VideoMixer.Core;

namespace VideoMixer.Media;

public static class DemoLibrary
{
    public sealed record DemoEntry(string File, string Name);
    public static string? FindDirectory()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
            for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
            {
                var path = Path.Combine(directory.FullName, "samples", "demos");
                if (File.Exists(Path.Combine(path, "manifest.json"))) return path;
            }
        return null;
    }
    public static IReadOnlyList<ClipDefinition> Load(string directory)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory))+Path.DirectorySeparatorChar;
        var items = JsonSerializer.Deserialize<DemoEntry[]>(File.ReadAllText(Path.Combine(directory,"manifest.json")))
            ?? throw new InvalidDataException("Demo manifest is empty.");
        if (items.Length > 64) throw new InvalidDataException("Too many demo files.");
        var paths = new HashSet<string>(); var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return items.Select(item => {
            if (item is null || string.IsNullOrWhiteSpace(item.File) || string.IsNullOrWhiteSpace(item.Name) || !names.Add(item.Name))
                throw new InvalidDataException("Demo entries need unique names and valid filenames.");
            var path = Path.GetFullPath(Path.Combine(root,item.File));
            if (!path.StartsWith(root,StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Demo path leaves its directory.");
            var clip = MediaImport.FromFile(path) with { Name = item.Name, Attribution = "Original VideoMixer demo · MIT · see samples/demos/LICENSE.txt" };
            if (!paths.Add(ResourceCatalog.Key(clip.Kind,clip.Source))) throw new InvalidDataException("Demo manifest contains duplicate source files.");
            return clip;
        }).ToArray();
    }
    /// <summary>A new, explicit demo layout. Never run against a user's existing session or as an overflow policy.</summary>
    public static MixerProject CreateStarterProject(string directory)
    {
        var clips = Load(directory); // Validate the entire pack before constructing the layout.
        var engine = new MixerEngine(); engine.SeedDemo(); engine.Project.Name = "Original demo set";
        engine.Project.Layers[0].Name = "Generators";
        var groups = new[] {
            (Name:"Motion",Clips:clips.Where(c => c.Kind is SourceKind.Video or SourceKind.Gif).ToArray()),
            (Name:"Stills",Clips:clips.Where(c => c.Kind == SourceKind.Image).ToArray()),
            (Name:"Shaders",Clips:clips.Where(c => c.Kind == SourceKind.Shader).ToArray())
        };
        for (var i = 0; i < groups.Length; i++)
        {
            var layer = engine.Project.Layers[i+1]; layer.Name = groups[i].Name;
            if (groups[i].Clips.Length == 0) continue;
            var result = engine.InsertMissingSources(layer.Id,0,groups[i].Clips);
            if (!result.Success) throw new InvalidDataException(result.Error);
        }
        ProjectStorage.Validate(engine.Project,engine.Limits);
        return engine.Project;
    }
}
