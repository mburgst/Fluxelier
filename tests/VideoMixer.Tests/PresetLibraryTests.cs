using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using VideoMixer.Core;
using Xunit;

namespace VideoMixer.Tests;

public sealed class PresetLibraryTests : IDisposable
{
    private readonly string _directory=Path.Combine(Path.GetTempPath(),"Fluxelier-preset-test-"+Guid.NewGuid().ToString("N"));
    private string PathName => Path.Combine(_directory,"library.json");
    private static EffectPreset Glow => EffectPresetCatalog.All.Single(p => p.Name=="Soft glow");
    private static readonly JsonSerializerOptions Json=new() { Converters={new JsonStringEnumConverter()} };
    private async Task<PresetLibraryStore> Open()
    { var store=new PresetLibraryStore(PathName); await store.LoadAsync(); return store; }
    private async Task Write(PresetLibraryData data)
    { Directory.CreateDirectory(_directory); await File.WriteAllTextAsync(PathName,JsonSerializer.Serialize(data,Json)); }
    public void Dispose() { if(Directory.Exists(_directory)) Directory.Delete(_directory,true); }

    [Fact]
    public async Task MissingLibraryDoesNotCreateFilesAndSearchCombinesNameTagsAndEffects()
    {
        var store=await Open(); Assert.False(Directory.Exists(_directory));
        Assert.Equal(EffectPresetCatalog.All.Count,store.Query().Count); Assert.Empty(store.Query(filter:PresetLibraryFilter.Personal));
        Assert.Equal("Soft glow",Assert.Single(store.Query("soft bloom")).Preset.Name);
        Assert.Empty(store.Query("soft dots")); Assert.Equal(2,store.Query("GLOW").Count);
    }
    [Fact]
    public async Task SnapshotsAreIndependentAndAllLibraryMetadataSurvivesReload()
    {
        var store=await Open(); var stages=Glow.Effects.ToList();
        var key=await store.SaveCopyAsync(new("My glow",stages,false),"night, neon, NIGHT"); stages.Clear();
        var builtin=store.Query("Mono ink").Single().Key;
        await store.SetFavoriteAsync(key,true); await store.SetFavoriteAsync(builtin,true);
        await store.EditDetailsAsync(key,"Evening","warm, soft");
        await store.SetArchivedAsync(key,true); store=await Open();
        Assert.Single(store.Query(filter:PresetLibraryFilter.Favorites));
        var item=Assert.Single(store.Query(filter:PresetLibraryFilter.Archived));
        Assert.Equal(key,item.Key); Assert.True(item.Favorite); Assert.Equal("Evening",item.Preset.Name);
        Assert.Equal(new[] {"warm","soft"},item.Tags); Assert.False(item.Preset.ChainEnabled);
        Assert.Equal(.65,Assert.Single(item.Preset.Effects).Parameters["radius"]);
        await store.SetArchivedAsync(key,false); store=await Open();
        Assert.Equal(2,store.Query(filter:PresetLibraryFilter.Favorites).Count);
        var a=item.Preset.Instantiate(); var b=item.Preset.Instantiate();
        Assert.NotEqual(a[0].Id,b[0].Id); a[0].Amount=.1; Assert.Equal(.55,b[0].Amount);
    }
    [Fact]
    public async Task StaleWriterCannotOverwriteAnotherInstanceAndReloadAllowsMerge()
    {
        var a=await Open(); var b=await Open(); var key=await a.SaveCopyAsync(Glow,"a");
        var bytes=await File.ReadAllBytesAsync(PathName);
        await Assert.ThrowsAsync<IOException>(() => b.SaveCopyAsync(Glow,"b"));
        Assert.Equal(bytes,await File.ReadAllBytesAsync(PathName)); Assert.Empty(b.Query(filter:PresetLibraryFilter.Personal));
        await b.LoadAsync(); await b.SetFavoriteAsync(key,true);
        await Assert.ThrowsAsync<IOException>(() => a.SetArchivedAsync(key,true));
        await a.LoadAsync(); Assert.True(Assert.Single(a.Query(filter:PresetLibraryFilter.Personal)).Favorite);
        Assert.Empty(Directory.GetFiles(_directory,"*.tmp"));
    }
    [Fact]
    public async Task WriterLeasePreventsOverlappingCommitWithoutChangingMemory()
    {
        var store=await Open(); Directory.CreateDirectory(_directory);
        using var lease=new FileStream(PathName+".lock",FileMode.Create,FileAccess.ReadWrite,FileShare.None);
        await Assert.ThrowsAsync<IOException>(() => store.SaveCopyAsync(Glow,""));
        Assert.False(File.Exists(PathName)); Assert.Empty(store.Query(filter:PresetLibraryFilter.Personal));
    }
    [Fact]
    public async Task CancellationLeavesDiskAndMemoryUnchangedIncludingExport()
    {
        var store=await Open(); var key=await store.SaveCopyAsync(Glow,""); var bytes=await File.ReadAllBytesAsync(PathName);
        using var cancel=new CancellationTokenSource(); cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.SetArchivedAsync(key,true,cancel.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.LoadAsync(cancel.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => EffectPresetStorage.SaveAsync(PathName,Glow,cancel.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => EffectPresetStorage.LoadAsync(PathName,cancel.Token));
        Assert.Equal(bytes,await File.ReadAllBytesAsync(PathName)); Assert.True(store.Loaded);
        Assert.Single(store.Query(filter:PresetLibraryFilter.Personal)); Assert.Empty(Directory.GetFiles(_directory,"*.tmp"));
    }
    [Fact]
    public async Task CorruptLibraryBlocksWritesUntilSuccessfulReloadWithoutDestroyingData()
    {
        var store=await Open(); await store.SaveCopyAsync(Glow,"");
        await File.WriteAllTextAsync(PathName,"{ broken");
        await Assert.ThrowsAsync<JsonException>(() => store.LoadAsync()); Assert.False(store.Loaded);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveCopyAsync(Glow,""));
        Assert.Equal("{ broken",await File.ReadAllTextAsync(PathName));
        Assert.Equal(EffectPresetCatalog.All.Count,store.Query(filter:PresetLibraryFilter.BuiltIn).Count);
        await Write(new(1,[],ImmutableHashSet<string>.Empty)); await store.LoadAsync(); Assert.True(store.Loaded);
    }
    [Fact]
    public async Task BoundsAndMalformedEntriesAreRejectedBeforeReplacingValidState()
    {
        var valid=new SavedPreset(Guid.NewGuid(),Glow,["glow"]);
        var empty=ImmutableHashSet<string>.Empty;
        PresetLibraryData[] invalid=[new(2,[],empty),new(1,default,empty),new(1,[],null!),
            new(1,[valid,valid],empty),new(1,[valid with { Id=Guid.Empty }],empty),
            new(1,[valid with { Preset=null! }],empty),new(1,[valid with { Tags=["a","A"] }],empty),
            new(1,[valid with { Tags=["a,b"] }],empty),new(1,[],empty.Add("user:missing")),
            new(1,[valid with { Preset=new("invalid",[new(EffectKind.Bloom,.5) { Parameters=ImmutableDictionary<string,double>.Empty.Add("secret",.5) }]) }],empty)];
        foreach(var bad in invalid)
        {
            // A default immutable array cannot be serialized; exercise that case with a missing JSON property.
            if(bad.Presets.IsDefault) { Directory.CreateDirectory(_directory); await File.WriteAllTextAsync(PathName,"{\"Version\":1,\"Favorites\":[]}"); }
            else await Write(bad);
            var bytes=await File.ReadAllBytesAsync(PathName); var store=new PresetLibraryStore(PathName);
            await Assert.ThrowsAsync<InvalidDataException>(() => store.LoadAsync()); Assert.False(store.Loaded);
            Assert.Equal(bytes,await File.ReadAllBytesAsync(PathName));
        }
        await File.WriteAllBytesAsync(PathName,new byte[PresetLibraryStore.MaxBytes+1]);
        await Assert.ThrowsAsync<InvalidDataException>(() => new PresetLibraryStore(PathName).LoadAsync());
    }
    [Fact]
    public async Task CapacityAndInvalidMetadataFailAtomicallyAndBuiltInsCannotBeArchived()
    {
        await Write(new(1,Enumerable.Range(0,PresetLibraryStore.MaxEntries).Select(i => new SavedPreset(Guid.NewGuid(),Glow with { Name="Glow "+i },[],true)).ToImmutableArray(),ImmutableHashSet<string>.Empty));
        var store=await Open(); var before=await File.ReadAllBytesAsync(PathName);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.SaveCopyAsync(Glow,""));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.SetArchivedAsync(store.Query()[0].Key,true));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.EditDetailsAsync(store.Query(filter:PresetLibraryFilter.Archived)[0].Key,"","a"));
        Assert.Throws<InvalidDataException>(() => PresetLibraryStore.Tags(string.Join(',',Enumerable.Range(1,9))));
        Assert.Throws<InvalidDataException>(() => PresetLibraryStore.Tags(new string('a',33)));
        Assert.Throws<InvalidDataException>(() => PresetLibraryStore.Tags("a\nb"));
        Assert.Equal(before,await File.ReadAllBytesAsync(PathName)); Assert.Empty(Directory.GetFiles(_directory,"*.tmp"));
    }
    [Fact]
    public async Task ExportImportKeepsNamedParametersBypassAndIndependentIdentity()
    {
        var store=await Open(); var key=await store.SaveCopyAsync(Glow with { ChainEnabled=false },"local tag");
        var path=Path.Combine(_directory,"export.vfx.json"); var preset=Assert.Single(store.Query(filter:PresetLibraryFilter.Personal)).Preset;
        await EffectPresetStorage.SaveAsync(path,preset); var imported=await EffectPresetStorage.LoadAsync(path);
        var copy=await store.SaveCopyAsync(imported,""); Assert.NotEqual(key,copy);
        Assert.False(imported.ChainEnabled); Assert.Equal(.65,imported.Effects[0].Parameters["radius"]);
        Assert.DoesNotContain("local tag",await File.ReadAllTextAsync(path));
        await File.WriteAllTextAsync(path,"{\"Version\":1,\"Name\":\"Legacy\",\"Effects\":[{\"Kind\":\"Invert\",\"Amount\":1}]}");
        await store.SaveCopyAsync(await EffectPresetStorage.LoadAsync(path),"legacy");
        Assert.Equal("Legacy",Assert.Single(store.Query("legacy")).Preset.Name);
    }
}
