using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private bool _presetLibraryOpen;
    private async Task BrowseEffectPresets(EffectAddress address,PresetLibraryStore? store=null)
    {
        if(_presetLibraryOpen || _fileDialogOpen) return;
        var project=_engine.Project; var chain=_engine.EffectsAt(address); var editRevision = _engine.PerformanceLockRevision;
        bool Valid() => ReferenceEquals(project,_engine.Project) && chain is not null && ReferenceEquals(chain,_engine.EffectsAt(address));
        EffectPreset? Capture() => Valid() ? EffectPreset.Capture("My "+address.Scope.ToString().ToLowerInvariant()+" effects",chain!,_engine.ChainEnabled(address)) : null;
        _presetLibraryOpen=true;
        var layer=address.LayerId is { } id ? _engine.Find(id) : null;
        var target=address.Scope switch { EffectScope.Master => "master",EffectScope.Layer => layer?.Name ?? "layer",
            EffectScope.Group when project.LayerGroupFor(address.GroupId) is { } group => $"Layer group · {group.Name}",
            EffectScope.Group => address.GroupId == project.Show.A.Id ? $"Group A · {project.Show.A.Name}" : $"Group B · {project.Show.B.Name}",
            _ => layer?.Clips.FirstOrDefault(c => c?.Id==address.ClipId)?.Name ?? "clip" };
        var window=new PresetLibraryWindow(store ?? new(PresetLibraryStore.DefaultPath),Capture,target);
        void Changed(ChangeKind _) => window.RefreshTarget();
        _engine.Changed+=Changed;
        try
        {
            var choice=await window.ShowToolDialog<PresetChoice?>(this);
            if(choice is null || !CanEdit(editRevision)) return;
            if(!Valid()) { SetStatus("Original effect target changed; preset was not applied."); return; }
            SetStatus(_engine.ApplyEffectPreset(address,choice.Preset,choice.Append)
                ? (choice.Append ? "Appended " : "Applied ")+choice.Preset.Name+" · Undo available"
                : $"Preset did not fit: maximum {EffectCatalog.MaxPerChain} stages. Nothing changed.");
        }
        catch(Exception e) { ShowError(e); }
        finally { _engine.Changed-=Changed; _presetLibraryOpen=false; }
    }
}
