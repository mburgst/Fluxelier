using System.Collections.Immutable;
using VideoMixer.Core;
using Xunit;

namespace VideoMixer.Tests;

public sealed class RetroPaletteTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"Fluxelier-retro-palette-{Guid.NewGuid():N}");
    private string LibraryFile => Path.Combine(_directory, "library.json");

    [Fact]
    public async Task NamedPalettesReopenAndEditingTheLibraryLeavesAppliedColorsIntact()
    {
        var store = await OpenLibrary();
        await store.SaveAsync(new("  Night print  ", [0x303035, 0xA39CA7, 0xFF3322, 0x303035]));
        var reopened = await OpenLibrary();
        var palette = Assert.Single(reopened.Palettes);
        Assert.Equal("Night print", palette.Name);
        Assert.Equal<uint>([0x303035, 0xA39CA7, 0xFF3322], palette.Colors);
        await Assert.ThrowsAsync<InvalidDataException>(() => reopened.SaveAsync(new("night PRINT", [0xFFFFFF])));

        var engine = new MixerEngine();
        var address = new EffectAddress(EffectScope.Master);
        var effect = engine.AddEffect(address, EffectKind.RetroPalette)!;
        Assert.True(engine.SetEffectRetroPalette(address, effect, null, palette));
        await reopened.SaveAsync(new("Night print v2", [0x727272]), palette);
        var changed = Assert.Single((await OpenLibrary()).Palettes);
        Assert.Equal("Night print v2", changed.Name);
        Assert.Equal(0x727272u, Assert.Single(changed.Colors));
        Assert.Same(palette, effect.CustomPalette);
        await Assert.ThrowsAsync<InvalidOperationException>(() => reopened.SaveAsync(new("Older edit", [0x101010]), palette));
        await Assert.ThrowsAsync<InvalidOperationException>(() => reopened.DeleteAsync(palette));
        await reopened.DeleteAsync(Assert.Single(reopened.Palettes));
        Assert.Empty((await OpenLibrary()).Palettes);
        Assert.Same(palette, effect.CustomPalette);
    }

    [Fact]
    public async Task StaleAndCancelledSavesKeepTheCurrentFile()
    {
        var first = await OpenLibrary();
        var second = await OpenLibrary();
        var palette = new RetroPaletteData("Purple", [0x410073]);
        await first.SaveAsync(palette);
        var original = await File.ReadAllBytesAsync(LibraryFile);
        await Assert.ThrowsAsync<IOException>(() => second.SaveAsync(new("Blue", [0x01337F])));
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.SaveAsync(new("Pink", [0xFE6791]), cancellation: cancel.Token));
        Assert.Equal(original, await File.ReadAllBytesAsync(LibraryFile));
        Assert.Same(palette, Assert.Single(first.Palettes));
        Assert.Empty(second.Palettes);
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));
    }

    [Fact]
    public async Task AnInvalidLibraryCannotBeOverwrittenBySaving()
    {
        Directory.CreateDirectory(_directory);
        const string unsupported = """{"Version":2,"Palettes":[]}""";
        await File.WriteAllTextAsync(LibraryFile, unsupported);
        var store = new RetroPaletteStore(LibraryFile);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.LoadAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync(new("Blank", [0u])));
        Assert.Equal(unsupported, await File.ReadAllTextAsync(LibraryFile));
    }

    [Fact]
    public async Task SessionsAndPresetsKeepTheNamedColorsAndDitheringWithoutTheLibrary()
    {
        var engine = new MixerEngine();
        var address = new EffectAddress(EffectScope.Master);
        var effect = engine.AddEffect(address, EffectKind.RetroPalette)!;
        var colors = Enumerable.Range(0, RetroPaletteData.MaxColors).Select(i => (uint)(i * 0x070503)).ToImmutableArray();
        Assert.True(engine.SetEffectRetroPalette(address, effect, null, new("Highlights", colors), ditherMethod: .8, ditherSize: .45));
        Directory.CreateDirectory(_directory);
        var project = Path.Combine(_directory, "show.vmix");
        var preset = Path.Combine(_directory, "look.vmfx");
        await ProjectStorage.SaveAsync(project, engine.Project);
        await EffectPresetStorage.SaveAsync(preset, EffectPreset.Capture("Look", [effect], enabled: true));

        var restored = Assert.Single((await ProjectStorage.LoadAsync(project, new())).MasterEffects);
        var instantiated = Assert.Single((await EffectPresetStorage.LoadAsync(preset)).Instantiate());
        Assert.Equal(effect.Id, restored.Id);
        Assert.NotEqual(effect.Id, instantiated.Id);
        foreach (var copy in new[] { restored, instantiated })
        {
            var snapshot = Assert.IsType<RetroPaletteData>(copy.CustomPalette);
            Assert.Equal("Highlights", snapshot.Name);
            Assert.Equal<uint>(colors, snapshot.Colors);
            Assert.Equal(.8, copy.Parameter("ditherMethod"));
            Assert.Equal(.45, copy.Parameter("ditherSize"));
        }
        Assert.False(File.Exists(LibraryFile));
    }

    [Fact]
    public void UndoAndRedoChangeOnlyThePaletteOnTheOriginalEffect()
    {
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        engine.SetClip(layer.Id, 0, new() { Name = "Fixture", Kind = SourceKind.Generator, Source = "Plasma" });
        engine.Execute(new(ControlAction.LaunchClip, layer.Id, 0));
        var clip = layer.ActiveClip!;
        var revision = layer.PlaybackRevision;
        var address = new EffectAddress(EffectScope.Clip, layer.Id, clip.Id);
        var effect = engine.AddEffect(address, EffectKind.RetroPalette)!;
        var colors = new RetroPaletteData("Ink", [0xF5F0E7, 0x163148]);
        var undoCount = engine.UndoCount;
        Assert.False(engine.SetEffectRetroPalette(new(EffectScope.Master), effect, null, colors));
        Assert.True(engine.SetEffectRetroPalette(address, effect, null, colors));
        Assert.False(engine.SetEffectRetroPalette(address, effect, null, null));
        Assert.Equal(undoCount + 1, engine.UndoCount);

        engine.Execute(new(ControlAction.EffectParameter, EffectId: effect.Id, ParameterKey: "ditherStrength"), .31);
        Assert.True(engine.Undo());
        Assert.Null(effect.CustomPalette);
        Assert.True(engine.Redo());
        Assert.Same(colors, effect.CustomPalette);
        Assert.Equal(.31, effect.Parameter("ditherStrength"));
        Assert.Same(clip, layer.ActiveClip);
        Assert.Equal(revision, layer.PlaybackRevision);
        Assert.True(engine.SetEffectRetroPalette(address, effect, colors, null));
        Assert.Null(effect.CustomPalette);
    }

    [Fact]
    public void GeneratedPaletteAndDitheringShareOneUndoAndRestoreTheStrengthDriver()
    {
        var engine = new MixerEngine();
        var address = new EffectAddress(EffectScope.Master);
        var effect = engine.AddEffect(address, EffectKind.RetroPalette)!;
        var strength = new ControlTarget(ControlAction.EffectParameter, EffectId: effect.Id, ParameterKey: "ditherStrength");
        engine.EditEffect(strength, .82);
        Assert.True(engine.AssignDriver(strength, lfo: new(strength, From: .58, To: .58)));
        engine.ClearHistory();
        var palette = new RetroPaletteData("Preview inks", [0x303030, 0xB0B0B0]);
        Assert.True(engine.SetEffectRetroPalette(address, effect, null, palette, ditherMethod: .8, ditherStrength: .65));
        Assert.Equal(1, engine.UndoCount);
        Assert.Same(palette, effect.CustomPalette);
        Assert.Equal(.8, effect.Parameter("ditherMethod"));
        Assert.Equal(.65, engine.SamplePerformance().Resolve(effect).Parameter("ditherStrength"));
        Assert.True(engine.IsManual(strength));

        engine.Execute(strength with { ParameterKey = "ditherSize" }, .72);
        Assert.True(engine.Undo());
        Assert.Null(effect.CustomPalette);
        Assert.DoesNotContain("ditherMethod", effect.Parameters.Keys);
        Assert.Equal(.82, effect.Parameter("ditherStrength"));
        Assert.False(engine.IsManual(strength));
        Assert.Equal(.58, engine.SamplePerformance().Resolve(effect).Parameter("ditherStrength"));
        Assert.Equal(.72, effect.Parameter("ditherSize"));

        Assert.True(engine.Redo());
        Assert.Same(palette, effect.CustomPalette);
        Assert.Equal(.8, effect.Parameter("ditherMethod"));
        Assert.Equal(.65, effect.Parameter("ditherStrength"));
        Assert.True(engine.IsManual(strength));
        Assert.Equal(.72, effect.Parameter("ditherSize"));
    }

    [Fact]
    public void InvalidDitheringCannotPartiallyApplyAGeneratedPalette()
    {
        var engine = new MixerEngine();
        var address = new EffectAddress(EffectScope.Master);
        var effect = engine.AddEffect(address, EffectKind.RetroPalette)!;
        var palette = new RetroPaletteData("Ink", [0x152B33]);
        var history = engine.UndoCount;
        Assert.False(engine.SetEffectRetroPalette(address, effect, null, palette, ditherMethod: .3));
        Assert.False(engine.SetEffectRetroPalette(address, effect, null, palette, ditherMethod: .4, ditherStrength: double.NaN));
        Assert.False(engine.SetEffectRetroPalette(address, effect, null, palette, ditherMethod: .4, ditherStrength: -.1));
        Assert.False(engine.SetEffectRetroPalette(address, effect, null, palette, ditherStrength: .5, ditherSize: 1.01));
        Assert.False(engine.SetEffectRetroPalette(address, effect, null, palette, ditherSize: double.NaN));
        Assert.Null(effect.CustomPalette);
        Assert.Empty(effect.Parameters);
        Assert.Equal(history, engine.UndoCount);
    }

    [Fact]
    public void ApplyingOnlyDitherSizeKeepsOtherDitheringValuesAndRestoresTheCellSizeDriver()
    {
        var engine = new MixerEngine();
        var address = new EffectAddress(EffectScope.Master);
        var effect = engine.AddEffect(address, EffectKind.RetroPalette)!;
        var size = new ControlTarget(ControlAction.EffectParameter, EffectId: effect.Id, ParameterKey: "ditherSize");
        engine.EditEffect(size, .27);
        engine.Execute(size with { ParameterKey = "ditherMethod" }, .4);
        engine.Execute(size with { ParameterKey = "ditherStrength" }, .43);
        Assert.True(engine.AssignDriver(size, lfo: new(size, From: .51, To: .51)));
        engine.ClearHistory();

        var palette = new RetroPaletteData("Preview inks", [0x303030, 0xB0B0B0]);
        Assert.True(engine.SetEffectRetroPalette(address, effect, null, palette, ditherSize: .72));
        Assert.Equal(1, engine.UndoCount);
        Assert.Same(palette, effect.CustomPalette);
        Assert.Equal(.72, engine.SamplePerformance().Resolve(effect).Parameter("ditherSize"));
        Assert.True(engine.IsManual(size));
        Assert.Equal(.4, effect.Parameter("ditherMethod"));
        Assert.Equal(.43, effect.Parameter("ditherStrength"));

        engine.Execute(size with { ParameterKey = "ditherStrength" }, .38);
        Assert.True(engine.Undo());
        Assert.Null(effect.CustomPalette);
        Assert.Equal(.27, effect.Parameter("ditherSize"));
        Assert.Equal(.51, engine.SamplePerformance().Resolve(effect).Parameter("ditherSize"));
        Assert.False(engine.IsManual(size));
        Assert.Equal(.38, effect.Parameter("ditherStrength"));
        Assert.True(engine.Redo());
        Assert.Same(palette, effect.CustomPalette);
        Assert.Equal(.72, effect.Parameter("ditherSize"));
        Assert.Equal(.38, effect.Parameter("ditherStrength"));
    }

    [Fact]
    public void PaletteValuesAreBoundedAndOnlyAcceptedByRetroPalette()
    {
        Assert.Throws<InvalidDataException>(() => new RetroPaletteData("", [0u]));
        Assert.Throws<InvalidDataException>(() => new RetroPaletteData("Two\nlines", [0u]));
        Assert.Throws<InvalidDataException>(() => new RetroPaletteData("Empty", []));
        Assert.Throws<InvalidDataException>(() => new RetroPaletteData("RGBA", [0x01000000u]));
        Assert.Throws<InvalidDataException>(() => new RetroPaletteData("Oversized",
            Enumerable.Repeat(0xFFFFFFu, RetroPaletteData.MaxColors + 1).ToImmutableArray()));
        var effect = EffectCatalog.Create(EffectKind.Invert);
        effect.CustomPalette = new("Valid", [0u]);
        Assert.Throws<InvalidDataException>(() => EffectPresetStorage.ValidateEffects([effect]));
    }

    [Fact]
    public async Task SinglePaletteTransfersItsNameAndOrderedColorsToAnotherLibrary()
    {
        var source = await OpenLibrary();
        var palette = new RetroPaletteData("Silver print", [0xF5EDEA, 0x577179, 0x233145]);
        await source.SaveAsync(palette);
        await source.SaveAsync(new("Local only", [0xF7CE60]));
        var transfer = Path.Combine(_directory, "Silver print" + RetroPaletteStore.FileExtension);
        await source.ExportAsync(transfer, palette);

        var receiver = await OpenLibrary("receiver.json");
        var imported = Assert.Single(await receiver.ImportAsync(transfer));
        var reopened = Assert.Single((await OpenLibrary("receiver.json")).Palettes);
        Assert.Equal(palette.Name, reopened.Name);
        Assert.Equal<uint>(palette.Colors, reopened.Colors);
        Assert.NotSame(palette, imported);
        Assert.Equal(2, (await OpenLibrary()).Palettes.Length);
    }

    [Fact]
    public async Task PackageKeepsTheSelectionAndReservesIncomingNamesWhenRenamingCollisions()
    {
        var source = await OpenLibrary();
        var night = new RetroPaletteData("Night", [0x174330]);
        var nightSecond = new RetroPaletteData("Night (2)", [0x74E1BB]);
        await source.SaveAsync(night);
        await source.SaveAsync(nightSecond);
        await source.SaveAsync(new("Local only", [0u]));
        var transfer = Path.Combine(_directory, "Night studies" + RetroPaletteStore.PackageExtension);
        await source.ExportPackageAsync(transfer, [night, nightSecond]);

        var receiver = await OpenLibrary("receiver.json");
        var existing = new RetroPaletteData("NIGHT", [0x462B99]);
        await receiver.SaveAsync(existing);
        var imported = await receiver.ImportAsync(transfer);
        Assert.Equal(new[] { "Night (3)", "Night (2)" }, imported.Select(palette => palette.Name));
        Assert.Equal<uint>(night.Colors, imported[0].Colors);
        Assert.Equal<uint>(nightSecond.Colors, imported[1].Colors);
        Assert.Same(existing, receiver.Palettes[0]);
        Assert.Equal(new[] { "NIGHT", "Night (3)", "Night (2)" },
            (await OpenLibrary("receiver.json")).Palettes.Select(palette => palette.Name));
    }

    [Theory]
    [InlineData("""{"Format":"Fluxelier.RetroPalette","Version":2,"Palettes":[{"Name":"New","Colors":[123]}]}""")]
    [InlineData("""{"Version":1,"Palettes":[{"Name":"New","Colors":[123]}]}""")]
    [InlineData("""{"Format":"Fluxelier.RetroPalette","Version":1,"Palettes":[{"Name":"One","Colors":[123]},{"Name":"Two","Colors":[456]}]}""")]
    [InlineData("""{"Format":"Fluxelier.RetroPalettePackage","Version":1,"Palettes":[{"Name":"New","Colors":[123]},{"Name":"NEW","Colors":[456]}]}""")]
    [InlineData("""{"Format":"Fluxelier.RetroPalettePackage","Version":1,"Palettes":[{"Name":"Good","Colors":[123]},{"Name":"Bad","Colors":[16777216]}]}""")]
    public async Task InvalidTransferLeavesTheLibraryUntouched(string contents)
    {
        var store = await OpenLibrary();
        var local = new RetroPaletteData("Local", [0x010509]);
        await store.SaveAsync(local);
        var before = await File.ReadAllBytesAsync(LibraryFile);
        var transfer = Path.Combine(_directory, "invalid" + RetroPaletteStore.PackageExtension);
        await File.WriteAllTextAsync(transfer, contents);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.ImportAsync(transfer));
        Assert.Equal(before, await File.ReadAllBytesAsync(LibraryFile));
        Assert.Same(local, Assert.Single(store.Palettes));
    }

    [Fact]
    public async Task APackageThatExceedsFreeLibraryCapacityImportsNothing()
    {
        Directory.CreateDirectory(_directory);
        var store = await OpenLibrary();
        var transfer = Path.Combine(_directory, "fill" + RetroPaletteStore.PackageExtension);
        var palettes = Enumerable.Range(1, RetroPaletteStore.MaxPalettes - 1).Select(i =>
            new RetroPaletteData($"Palette {i}", [(uint)i])).ToArray();
        await store.ExportPackageAsync(transfer, palettes);
        await store.ImportAsync(transfer);
        var before = await File.ReadAllBytesAsync(LibraryFile);

        await store.ExportPackageAsync(transfer, [new("Ink", [0x675232]), new("Paper", [0xB59377])]);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.ImportAsync(transfer));
        Assert.Equal(RetroPaletteStore.MaxPalettes - 1, store.Palettes.Length);
        Assert.Equal(before, await File.ReadAllBytesAsync(LibraryFile));
    }

    [Fact]
    public async Task ImportAndDeleteDetectStaleLibrariesAndRespectCancellation()
    {
        var store = await OpenLibrary();
        await store.SaveAsync(new("Older colors", [0x002134]));
        var stale = await OpenLibrary();
        var staleSelection = Assert.Single(stale.Palettes);
        await store.SaveAsync(new("Brighter colors", [0xCE6937]), Assert.Single(store.Palettes));
        var before = await File.ReadAllBytesAsync(LibraryFile);
        var transfer = Path.Combine(_directory, "Portable" + RetroPaletteStore.FileExtension);
        await store.ExportAsync(transfer, staleSelection);

        await Assert.ThrowsAsync<IOException>(() => stale.ImportAsync(transfer));
        await Assert.ThrowsAsync<IOException>(() => stale.DeleteAsync(staleSelection));
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.ImportAsync(transfer, stop.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.DeleteAsync(Assert.Single(store.Palettes), stop.Token));
        Assert.Equal(before, await File.ReadAllBytesAsync(LibraryFile));
        Assert.Equal("Brighter colors", Assert.Single(store.Palettes).Name);
        Assert.Same(staleSelection, Assert.Single(stale.Palettes));
    }

    [Fact]
    public async Task ExportProtectsLibraryFilesAndCancelledExportKeepsItsDestination()
    {
        var store = await OpenLibrary();
        var palette = new RetroPaletteData("Ink", [0x152B33]);
        await store.SaveAsync(palette);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.ExportAsync(LibraryFile, palette));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.ExportPackageAsync(LibraryFile + ".lock", [palette]));
        var transfer = Path.Combine(_directory, "Portable" + RetroPaletteStore.FileExtension);
        await store.ExportAsync(transfer, palette);
        var before = await File.ReadAllBytesAsync(transfer);
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.ExportAsync(transfer, new("Blue", [0x1552BE]), stop.Token));
        Assert.Equal(before, await File.ReadAllBytesAsync(transfer));
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));
    }

    private async Task<RetroPaletteStore> OpenLibrary(string name = "library.json")
    {
        var store = new RetroPaletteStore(Path.Combine(_directory, name));
        await store.LoadAsync();
        return store;
    }

    public void Dispose()
    {
        if (!Directory.Exists(_directory)) return;
        foreach (var file in Directory.GetFiles(_directory)) File.Delete(file);
        Directory.Delete(_directory);
    }
}
