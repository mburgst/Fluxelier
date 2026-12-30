using Fluxelier.Core;
using Xunit;

namespace Fluxelier.Tests;

public sealed class RecoveryTests : IDisposable
{
    private readonly string _root=Path.Combine(Path.GetTempPath(),"Fluxelier-recovery-tests-"+Guid.NewGuid().ToString("N"));
    public void Dispose() { if(Directory.Exists(_root))Directory.Delete(_root,true); }
    [Fact] public async Task ActiveWritersAreExcludedAndRecoveryIsFrozenStoppedAndIndependent()
    {
        var e=new MixerEngine(); e.SeedDemo(); e.Project.Name="Original"; var original=ProjectStorage.Serialize(e.Project);
        using var reader=new RecoveryStorage(_root);
        DateTimeOffset savedAt;
        using(var writer=new RecoveryStorage(_root)) {
            var write=writer.WriteAsync(e.Project); e.Project.Name="Later"; savedAt=await write;
            Assert.Empty(reader.List());
        }
        var entry=Assert.Single(reader.List()); Assert.Equal("Original",entry.Name); Assert.Equal(savedAt,entry.SavedAt);
        using var claim=reader.Claim(entry); var loaded=claim.Read(e.Limits); Assert.All(loaded.Layers,l=>Assert.Null(l.ActiveSlot));
        Assert.NotNull(e.Project.Layers[0].ActiveClip); Assert.Equal("Later",e.Project.Name);
        using var second=new RecoveryStorage(_root); Assert.Empty(second.List());
        claim.Delete(); Assert.Empty(reader.List()); Assert.NotEmpty(original);
    }
    [Fact] public async Task CancellationRetainsPreviousSnapshotAndClearAffectsOnlyOwner()
    {
        var e=new MixerEngine(); e.SeedDemo(); e.Project.Name="First";
        using var a=new RecoveryStorage(_root); await a.WriteAsync(e.Project);
        var file=Assert.Single(Directory.GetFiles(_root,"*.recovery.json")); var bytes=File.ReadAllBytes(file);
        using var stop=new CancellationTokenSource(); stop.Cancel(); e.Project.Name="Cancelled";
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>a.WriteAsync(e.Project,stop.Token)); Assert.Equal(bytes,File.ReadAllBytes(file));
        using(var b=new RecoveryStorage(_root)) { await b.WriteAsync(e.Project); await b.ClearAsync(); }
        Assert.Equal(file,Assert.Single(Directory.GetFiles(_root,"*.recovery.json"))); Assert.Empty(Directory.GetFiles(_root,"*.tmp"));
        await a.ClearAsync(); Assert.Empty(Directory.GetFiles(_root,"*.recovery.json"));
    }
    [Fact] public async Task DamagedSnapshotsAreRetainedAndStaleClaimsFail()
    {
        using var store=new RecoveryStorage(_root); var file=Path.Combine(_root,Guid.NewGuid().ToString("N")+".recovery.json");
        await File.WriteAllTextAsync(file,"broken"); var entry=Assert.Single(store.List()); Assert.NotNull(entry.Error);
        using(var claim=store.Claim(entry)) Assert.ThrowsAny<Exception>(()=>claim.Read(new MixerEngine().Limits));
        Assert.Equal("broken",File.ReadAllText(file)); await File.WriteAllTextAsync(file,"different"); Assert.Throws<IOException>(()=>store.Claim(entry));
        var fresh=Assert.Single(store.List()); using(var claim=store.Claim(fresh))claim.Delete(); Assert.False(File.Exists(file));
    }
    [Fact] public async Task CapacityNeverEvictsOtherUnsavedSnapshots()
    {
        using var store=new RecoveryStorage(_root); var e=new MixerEngine();
        for(var i=0;i<RecoveryStorage.MaximumEntries;i++) await File.WriteAllTextAsync(Path.Combine(_root,Guid.NewGuid().ToString("N")+".recovery.json"),"broken");
        await Assert.ThrowsAsync<IOException>(()=>store.WriteAsync(e.Project)); Assert.Equal(RecoveryStorage.MaximumEntries,store.List().Count);
        Assert.All(Directory.GetFiles(_root,"*.recovery.json"),f=>Assert.Equal("broken",File.ReadAllText(f))); Assert.Empty(Directory.GetFiles(_root,"*.tmp"));
    }
    [Fact] public async Task ClaimedSnapshotCannotDeleteAnExternalReplacement()
    {
        using var store=new RecoveryStorage(_root); var file=Path.Combine(_root,Guid.NewGuid().ToString("N")+".recovery.json");
        await File.WriteAllTextAsync(file,"first"); using var claim=store.Claim(Assert.Single(store.List()));
        await File.WriteAllTextAsync(file,"replacement"); Assert.Throws<IOException>(()=>claim.Delete()); Assert.Equal("replacement",File.ReadAllText(file));
    }
    [Fact] public async Task FullStorageCanRestoreByAdoptingTheHeldLeaseWithoutDeletingData()
    {
        var e=new MixerEngine(); e.SeedDemo();
        using(var crashed=new RecoveryStorage(_root)) await crashed.WriteAsync(e.Project);
        var original=Assert.Single(Directory.GetFiles(_root,"*.recovery.json")); var bytes=File.ReadAllBytes(original);
        for(var i=1;i<RecoveryStorage.MaximumEntries;i++) await File.WriteAllTextAsync(Path.Combine(_root,Guid.NewGuid().ToString("N")+".recovery.json"),"broken");
        using var store=new RecoveryStorage(_root); using var claim=store.Claim(store.List().Single(e=>e.Error is null));
        Assert.All(claim.Read(e.Limits).Layers,l=>Assert.Null(l.ActiveClip)); await store.AdoptAsync(claim); claim.Dispose();
        Assert.Equal(bytes,File.ReadAllBytes(original)); using var observer=new RecoveryStorage(_root); Assert.Equal(15,observer.List().Count);
        e.Project.Name="Restored edit"; await store.WriteAsync(e.Project); Assert.Equal(16,Directory.GetFiles(_root,"*.recovery.json").Length);
        await store.ClearAsync(); Assert.False(File.Exists(original)); Assert.Equal(15,Directory.GetFiles(_root,"*.recovery.json").Length);
    }

    [Fact]
    public async Task ClearCannotOvertakeAScheduledWrite()
    {
        using var store = new RecoveryStorage(_root);
        var engine = new MixerEngine();
        engine.SeedDemo();
        var pending = store.WriteAsync(engine.Project);
        var clear = store.ClearAsync();
        await Task.WhenAll(pending, clear);
        Assert.Empty(Directory.GetFiles(_root, "*.recovery.json"));
        Assert.Empty(Directory.GetFiles(_root, "*.tmp"));
    }

    [Theory]
    [InlineData(4, 20)]
    [InlineData(5, 5)]
    [InlineData(137, 137)]
    [InlineData(300, 300)]
    [InlineData(301, 20)]
    public async Task IntervalLivesOnThisComputerAndRejectsOutOfRangeValues(int seconds, int expected)
    {
        var path = Path.Combine(_root, "settings.json");
        var settings = UserSettings.Load(path);
        Assert.Equal(20, settings.RecoveryIntervalSeconds);
        settings.RecoveryIntervalSeconds = seconds;
        Assert.True(await settings.SaveAsync());
        Assert.Equal(expected, UserSettings.Load(path).RecoveryIntervalSeconds);
    }

    [Fact]
    public async Task ADeferredPreferenceCannotOverwriteANewerSave()
    {
        var path = Path.Combine(_root, "settings.json");
        var settings = UserSettings.Load(path);
        settings.RecoveryIntervalSeconds = 35;
        var pending = settings.SaveAsync();
        settings.RecoveryIntervalSeconds = 36;
        settings.RecordingFramesPerSecond = 60;
        Assert.True(settings.Save());
        Assert.True(await pending);
        var restored = UserSettings.Load(path);
        Assert.Equal(36, restored.RecoveryIntervalSeconds);
        Assert.Equal(60, restored.RecordingFramesPerSecond);
        Assert.Empty(Directory.GetFiles(_root, "*.tmp"));
    }

    [Fact]
    public async Task AFailedPreferenceWriteStaysLocal()
    {
        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, "settings.json");
        Directory.CreateDirectory(path); // A folder cannot be replaced by a file.
        var settings = UserSettings.Load(path);
        settings.RecoveryIntervalSeconds = 80;
        Assert.False(await settings.SaveAsync());
        Assert.Equal(80, settings.RecoveryIntervalSeconds);
        Assert.Empty(Directory.GetFiles(_root, "*.tmp"));
    }
}
