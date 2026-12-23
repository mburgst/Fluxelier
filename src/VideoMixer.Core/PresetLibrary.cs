using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VideoMixer.Core;

public enum PresetLibraryFilter { All, BuiltIn, Personal, Favorites, Archived }
public sealed record SavedPreset(Guid Id,EffectPreset Preset,ImmutableArray<string> Tags,bool Archived=false);
public sealed record PresetLibraryData(int Version,ImmutableArray<SavedPreset> Presets,ImmutableHashSet<string> Favorites);
public sealed record PresetLibraryItem(string Key,EffectPreset Preset,ImmutableArray<string> Tags,bool BuiltIn,bool Favorite,bool Archived);

/// <summary>Personal presets are separate from a session. Writes are atomic and reject concurrent stale writers.</summary>
public sealed class PresetLibraryStore(string path)
{
    public const int MaxEntries=128, MaxBytes=4*1024*1024;
    private static readonly JsonSerializerOptions Options=new() { WriteIndented=true,MaxDepth=32,
        Converters={new JsonStringEnumConverter(allowIntegerValues:false)} };
    private static readonly PresetLibraryData Empty=new(1,[],ImmutableHashSet<string>.Empty);
    private readonly SemaphoreSlim _gate=new(1,1);
    private readonly BoundedLibraryFile _file=new(path,MaxBytes,"Preset library","4 MiB");
    private PresetLibraryData _data=Empty;
    private string? _fingerprint;
    public bool Loaded { get; private set; }
    public string FilePath => _file.FilePath;
    public static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VideoMixer","effect-presets","library.json");
    public static string Key(Guid id) => "user:"+id.ToString("N");
    public static EffectPreset Snapshot(EffectPreset preset)
    {
        EffectPresetStorage.Validate(preset);
        return preset with { Effects=preset.Effects.Select(stage => stage with { }).ToImmutableArray() };
    }
    public static ImmutableArray<string> Tags(string? text)
    {
        var tags=(text ?? "").Split(',').Select(s => s.Trim()).Where(s => s.Length>0).Distinct(StringComparer.OrdinalIgnoreCase).ToImmutableArray();
        if(tags.Length>8 || tags.Any(s => s.Length>32 || s.Any(char.IsControl))) throw new InvalidDataException("Use up to 8 comma-separated tags, each at most 32 characters.");
        return tags;
    }
    private static IEnumerable<PresetLibraryItem> BuiltIns()
    {
        foreach(var preset in EffectPresetCatalog.All)
        {
            string[] tags=preset.Name switch {
                "Neon split" => ["color","neon"], "Print dots" => ["print","dots"],
                "CRT lines" => ["retro","lines"], "Mono ink" => ["mono","contrast"],
                "Liquid glass" => ["motion","distortion"], "Warm film" => ["color","warm"],
                "Soft glow" => ["glow","soft"], "Neon halo" => ["glow","neon"],
                "Studio CRT" => ["retro","tube"], "Worn tape" => ["retro","tape"],
                "Tracking failure" => ["retro","tape","glitch"],
                "VHS Tracking Intro" => ["retro","tape","glitch"],
                "Tube Monitor" => ["retro","tube","scanlines"],
                "RGB Fringes" => ["glitch","color","fringe"],
                "Pixel Tear" => ["glitch","pixel","streaks"],
                "Beat Skip" => ["glitch","beat","motion"],
                "Two-tone print" => ["retro","print","dither"],
                "Pixelize" => ["retro","pixel","pixelate"],
                "Cool slide" or "Faded negative" => ["retro","film","color"], "Silver print" => ["retro","film","mono"],
                "Golden Hour" => ["photo","warm","color"], "Matte Editorial" => ["photo","matte","color"],
                "Bleach Bypass" => ["photo","film","contrast"],
                "Vintage Glass" => ["lens","vignette","retro"], "Anamorphic Streaks" => ["lens","flare","streaks"],
                "Light trails" => ["motion","trails"], "Step echo" => ["motion","echo"],
                "Spiral feedback" => ["motion","feedback"],
                "Copper dusk" => ["color","gradient","palette","warm"],
                "Glacier ink" => ["color","gradient","palette","cool"],
                "Motion cutout" => ["motion","matte","key"],
                "Motion cutout + hands" => ["motion","hand","camera","matte","key","foreground"],
                "Hand cutout" => ["hand","camera","matte","key"],
                "Beat breathe" or "Beat gate" => ["beat","pulse"], "Beat zoom" or "Beat sway" => ["beat","motion"], _ => [] };
            yield return new("builtin:"+preset.Name.ToLowerInvariant().Replace(' ','-'),Snapshot(preset),tags.ToImmutableArray(),true,false,false);
        }
    }
    public IReadOnlyList<PresetLibraryItem> Query(string? query=null,PresetLibraryFilter filter=PresetLibraryFilter.All)
    {
        var data=_data;
        var terms=(query ?? "").Split(' ',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
        return BuiltIns().Concat(data.Presets.Select(p => new PresetLibraryItem(Key(p.Id),p.Preset,p.Tags,false,false,p.Archived)))
            .Select(p => p with { Favorite=data.Favorites.Contains(p.Key) })
            .Where(p => filter==PresetLibraryFilter.Archived ? p.Archived : !p.Archived && (filter switch {
                PresetLibraryFilter.BuiltIn => p.BuiltIn,PresetLibraryFilter.Personal => !p.BuiltIn,PresetLibraryFilter.Favorites => p.Favorite,_ => true }))
            .Where(p => terms.All(term => (p.Preset.Name+" "+string.Join(' ',p.Tags)+" "+string.Join(' ',p.Preset.Effects.Select(e => EffectCatalog.Get(e.Kind).Name)))
                .Contains(term,StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(p => p.Favorite).ThenBy(p => p.Preset.Name,StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Key).ToArray();
    }
    public async Task LoadAsync(CancellationToken cancellation=default)
    {
        await _gate.WaitAsync(cancellation);
        try
        {
            Loaded=false; var bytes=await _file.ReadAsync(cancellation);
            var data=bytes is null ? Empty : JsonSerializer.Deserialize<PresetLibraryData>(bytes,Options) ?? throw new InvalidDataException("Empty preset library.");
            Validate(data); cancellation.ThrowIfCancellationRequested();
            _data=Freeze(data); _fingerprint=BoundedLibraryFile.Fingerprint(bytes); Loaded=true;
        }
        finally { _gate.Release(); }
    }
    public async Task<string> SaveCopyAsync(EffectPreset preset,string? tags,CancellationToken cancellation=default)
    {
        var copy=Snapshot(preset); var labels=Tags(tags); var id=Guid.NewGuid();
        await Change(data => data with { Presets=data.Presets.Add(new(id,copy,labels)) },cancellation);
        return Key(id);
    }
    public Task SetFavoriteAsync(string key,bool favorite,CancellationToken cancellation=default) => Change(data => {
        RequireKey(data,key); return data with { Favorites=favorite ? data.Favorites.Add(key) : data.Favorites.Remove(key) };
    },cancellation);
    public Task SetArchivedAsync(string key,bool archived,CancellationToken cancellation=default) => Change(data => {
        var index=FindSaved(data,key); return data with { Presets=data.Presets.SetItem(index,data.Presets[index] with { Archived=archived }) };
    },cancellation);
    public Task EditDetailsAsync(string key,string name,string? tags,CancellationToken cancellation=default)
    {
        var labels=Tags(tags);
        return Change(data => {
            var index=FindSaved(data,key); var saved=data.Presets[index];
            return data with { Presets=data.Presets.SetItem(index,saved with { Preset=Snapshot(saved.Preset with { Name=name.Trim() }),Tags=labels }) };
        },cancellation);
    }
    private static int FindSaved(PresetLibraryData data,string key)
    {
        for(var i=0;i<data.Presets.Length;i++) if(Key(data.Presets[i].Id)==key) return i;
        throw new InvalidDataException("This personal preset no longer exists. Reload the library.");
    }
    private static void RequireKey(PresetLibraryData data,string key)
    {
        if(!BuiltIns().Any(p => p.Key==key) && !data.Presets.Any(p => Key(p.Id)==key)) throw new InvalidDataException("Unknown preset.");
    }
    private async Task Change(Func<PresetLibraryData,PresetLibraryData> edit,CancellationToken cancellation)
    {
        await _gate.WaitAsync(cancellation);
        try
        {
            if(!Loaded) throw new InvalidOperationException("Reload the library before saving.");
            var next=Freeze(edit(_data)); Validate(next);
            var bytes=JsonSerializer.SerializeToUtf8Bytes(next,Options);
            await _file.WriteAsync(bytes,_fingerprint,cancellation);
            _data=next; _fingerprint=BoundedLibraryFile.Fingerprint(bytes);
        }
        finally { _gate.Release(); }
    }
    private static PresetLibraryData Freeze(PresetLibraryData data) => data with {
        Presets=data.Presets.Select(p => p with { Preset=Snapshot(p.Preset) }).ToImmutableArray() };
    private static void Validate(PresetLibraryData data)
    {
        if(data.Version!=1 || data.Presets.IsDefault || data.Presets.Length>MaxEntries || data.Favorites is null || data.Favorites.Count>MaxEntries+EffectPresetCatalog.All.Count)
            throw new InvalidDataException("Unsupported or oversized preset library.");
        var ids=new HashSet<Guid>();
        foreach(var item in data.Presets)
        {
            if(item is null || item.Id==Guid.Empty || !ids.Add(item.Id) || item.Tags.IsDefault || item.Tags.Length>8 ||
                item.Tags.Any(t => string.IsNullOrWhiteSpace(t) || t.Length>32 || t.Any(char.IsControl) || t.Contains(',')) ||
                item.Tags.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=item.Tags.Length)
                throw new InvalidDataException("Invalid preset library entry.");
            EffectPresetStorage.Validate(item.Preset);
        }
        foreach(var key in data.Favorites) RequireKey(data,key);
    }
}
