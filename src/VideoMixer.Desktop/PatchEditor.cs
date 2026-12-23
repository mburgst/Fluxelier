using Avalonia.Controls;
using Avalonia.Input;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private bool _patchEditorOpen;
    private readonly HashSet<Key> _heldPatchKeys = [];

    private async Task OpenPatchEditor(Guid layerId, int slot)
    {
        if (_patchEditorOpen || IsPresentationSet || _importing || !CanEdit() || _engine.Find(layerId) is not { } layer) return;
        var project = _engine.Project;
        var lockRevision = _engine.PerformanceLockRevision;
        var original = layer.Clips.ElementAtOrDefault(slot);
        var existing = original?.Patch;
        var target = existing is null && original is not null ? slot + 1 : slot;
        if (target >= _engine.Limits.MaxSlotsPerLayer)
        {
            SetStatus("Choose another slot for the new patch.");
            return;
        }
        bool IsCurrent() => ReferenceEquals(_engine.Project, project) && ReferenceEquals(_engine.Find(layerId), layer) &&
            project.Mode == SetMode.Vj && !_engine.PerformanceLocked && _engine.PerformanceLockRevision == lockRevision;
        var resource = project.Resources.FirstOrDefault(item => item.Id == original?.ResourceId && NodePatch.SupportsResource(item));
        var title = existing is not null ? original!.Name : resource is not null ? resource.Name + " patch" : "Untitled patch";
        var window = new PatchEditorWindow(title[..Math.Min(title.Length, 128)],
            existing is not null ? layer.Name : $"{layer.Name} · slot {target + 1:00}", existing, resource?.Id, project.Resources, project.TempoBpm,
            patch => IsCurrent() ? _engine.InspectPatch(patch, existing is null ? null : original!.Id) : new("This set changed. Reopen the editor."),
            shortcut => _engine.CheckPatchShortcut(shortcut, original?.Id),
            (name, patch) =>
            {
                if (!IsCurrent()) return "This set changed. Reopen the editor.";
                if (existing is not null) return _engine.EditPatch(layerId, original!, existing, name, patch);
                if (!ReferenceEquals(layer.Clips.ElementAtOrDefault(slot), original))
                    return "This slot changed. Reopen the editor.";
                var placed = _engine.InsertPatch(layerId, target, name, patch);
                if (!placed.Success) return placed.Error;
                SelectPlaced(layerId, target, placed.ClipIds);
                return null;
            });
        AttachBlackoutShortcut(window);
        _patchEditorOpen = true;
        try
        {
            if (await window.ShowToolDialog<bool>(this))
                SetStatus(existing is null ? "Node patch added · launch it from the grid" : "Node patch saved · changes apply on the next launch");
            await window.Cleanup;
        }
        finally { _patchEditorOpen = false; }
    }

    private bool OpenPatchTileMenu(Control tile, Guid layerId, int slot, bool keyboard = false)
    {
        if (IsPresentationSet || _engine.PerformanceLocked || _directGroupKind is not null) return false;
        var clip = _engine.Find(layerId)?.Clips.ElementAtOrDefault(slot);
        var label = clip?.Kind == SourceKind.Patch ? "Edit node patch…" : "New node patch…";
        var edit = Ui.MenuAction(label, () => _ = OpenPatchEditor(layerId, slot));
        var menu = new MenuFlyout { Items = { edit } };
        if (clip?.Kind == SourceKind.Patch)
            menu.Items.Add(Ui.MenuAction("Learn launch pad", () => Learn(new(ControlAction.LaunchClip, layerId, slot))));
        if (keyboard) menu.Opened += (_, _) => edit.Focus(NavigationMethod.Tab);
        menu.ShowAt(tile);
        return true;
    }

    private bool TryLaunchPatchShortcut(KeyEventArgs args)
    {
        if (IsPresentationSet || _directGroupKind is not null || args.KeyModifiers != KeyModifiers.Alt ||
            args.Key is < Key.D1 or > Key.D8 || FocusManager?.GetFocusedElement() is TextBox or ComboBox or NumericUpDown)
            return false;
        var shortcut = args.Key - Key.D0;
        foreach (var layer in _engine.Project.Layers)
        {
            var slot = layer.Clips.FindIndex(clip => clip?.Patch?.Shortcut == shortcut);
            if (slot < 0) continue;
            if (_heldPatchKeys.Add(args.Key)) _engine.Execute(new(ControlAction.LaunchClip, layer.Id, slot));
            args.Handled = true;
            return true;
        }
        return false;
    }
}
