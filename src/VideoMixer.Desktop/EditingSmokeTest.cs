using Avalonia;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyEditing(Dictionary<string,object> checks, string directory)
    {
        void Check(bool ok, string name) { if (!ok) throw new IOException("Editing test failed: "+name); checks[name] = true; }
        var fixture = new MixerEngine(); fixture.SeedDemo(); _engine.Load(fixture.Project);
        var layer = _engine.Project.Layers[0]; var original = layer.ActiveClip!;
        _engine.Execute(new(ControlAction.PauseLayer,layer.Id));
        _engine.ClearHistory();
        var clean = await _preview.ProbeAsync(); var revision = layer.PlaybackRevision;
        _engine.MoveClips(layer.Id,[original.Id],layer.Id,9);
        RestoreEdit(false);
        Check(ReferenceEquals(layer.ActiveClip, original) && layer.PlaybackRevision == revision && layer.Paused &&
            (await _preview.ProbeAsync()).Fingerprint == clean.Fingerprint,"Undo arrangement preserves paused GPU output and clock");
        RestoreEdit(true);
        Check(layer.ActiveSlot == 9 && (await _preview.ProbeAsync()).Fingerprint == clean.Fingerprint,"Redo arrangement preserves GPU output");
        RestoreEdit(false);

        var master = new EffectAddress(EffectScope.Master);
        foreach (var preset in EffectPresetCatalog.All)
        {
            Check(_engine.ApplyEffectPreset(master,preset),"Apply preset: "+preset.Name);
            var rendered = await _preview.ProbeAsync();
            var output = await _outputSurface!.ProbeAsync();
            var inputDependent = preset.Effects.Any(e => BeatModulation.Supports(e.Kind) || TemporalEffects.Supports(e.Kind)
                || e.Kind is EffectKind.AnamorphicStreaks or EffectKind.VhsGlitch);
            var cameraOnly = preset.Effects.All(e => e.Kind == EffectKind.HandCutout);
            // Dedicated fixtures cover phase and content, including the VHS preset's intentional blackout and clean intervals.
            Check(_preview.RenderError is null && _outputSurface.RenderError is null &&
                (cameraOnly ? rendered.Fingerprint == clean.Fingerprint && _preview.LastEffectPasses == 0 && _outputSurface.LastEffectPasses == 0 :
                 inputDependent ? _preview.LastEffectPasses>0 && _outputSurface.LastEffectPasses>0 :
                    rendered.Fingerprint != clean.Fingerprint && output.Brightness > .1),"Preset renders on preview and output: "+preset.Name);
            RestoreEdit(false);
            Check((await _preview.ProbeAsync()).Fingerprint == clean.Fingerprint,"Preset undo restores pixels: "+preset.Name);
        }

        Select(layer.Id,0,false); CopySelection();
        var destination = _engine.Project.Layers[3]; Select(destination.Id,2,false); PasteSelection();
        var copy = destination.Clips[2];
        Check(copy is not null && copy.Id != original.Id && copy.Source == original.Source && destination.ActiveClip is null,"UI clipboard pastes an independent inactive clip");
        DeleteSelection(); Check(destination.Clips[2] is null,"UI group delete removes selected clip");
        RestoreEdit(false); Check(ReferenceEquals(copy,destination.Clips[2]) && destination.ActiveClip is null,"UI undo restores deletion without launching");
        RestoreEdit(false); Check(destination.Clips[2] is null,"UI undo removes pasted copy");
        RestoreEdit(true); Check(ReferenceEquals(copy,destination.Clips[2]),"UI redo keeps copy identity");

        Learn(new(ControlAction.MasterOpacity));
        var beforeLock = _revision;
        var playbackBeforeLock = layer.PlaybackRevision;
        var historyBeforeLock = _engine.UndoLabel;
        var editCommitted = false;
        var activeEdit = PrepareMediaJob("Lock regression fixture", async token =>
        {
            await Task.Delay(5000,token);
            return true;
        }, _ => editCommitted = true);
        _performanceLock.IsChecked = true;
        Check(!await activeEdit && !editCommitted && _learnTarget is null && !_undoButton.IsEnabled && !_deleteButton.IsEnabled &&
            _revision == beforeLock && layer.PlaybackRevision == playbackBeforeLock && _engine.UndoLabel == historyBeforeLock,
            "Performance lock cancels pending media edit and learning without altering live state or history");
        DeleteSelection(); RestoreEdit(false);
        Check(ReferenceEquals(destination.Clips[2],copy) && _engine.UndoLabel == historyBeforeLock && _revision == beforeLock,
            "Performance lock rejects matrix delete and undo handlers");
        _master.Value = .7;
        Check(Math.Abs(_engine.Project.MasterOpacity - .7) < .001 && layer.PlaybackRevision == playbackBeforeLock,
            "Performance lock leaves live faders and paused playback available");
        var blackout = _engine.Project.Blackout;
        _outputWindow!.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyUpEvent, Key = Key.F12 });
        Check(_engine.Project.Blackout != blackout,"Performance lock leaves F12 available in the output window");
        _outputWindow.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyUpEvent, Key = Key.F12 });
        _master.Value = 1;
        _performanceLock.IsChecked = false;
        Check(_undoButton.IsEnabled && _engine.UndoLabel == historyBeforeLock,"Unlock restores authored editing controls and history");

        Select(layer.Id,0,false); _engine.ApplyEffectPreset(master,EffectPresetCatalog.All[0]);
        _inspector.SelectedIndex = 1; _effectRack.SelectScope(EffectScope.Master);
        await Task.Delay(200);
        using var screenshot = new RenderTargetBitmap(new PixelSize((int)Bounds.Width,(int)Bounds.Height),new Vector(96,96));
        screenshot.Render(this); screenshot.Save(Path.Combine(directory,"effects-presets.png"),PngBitmapEncoderOptions.Default);
        checks["Preset editor screenshot"] = "effects-presets.png";
    }
}
