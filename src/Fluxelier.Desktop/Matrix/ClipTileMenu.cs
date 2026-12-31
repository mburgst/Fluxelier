using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    /// <summary>The actions of one matrix slot. Opened with the right mouse button, Shift+F10 or the menu key.</summary>
    /// <param name="add">Opened by the plus of an empty slot, right below it.</param>
    private bool OpenTileMenu(Control tile, Guid layerId, int slot, bool keyboard = false, bool add = false)
    {
        if (_engine.PerformanceLocked || _directGroupKind is not null || _engine.Find(layerId) is not { } layer) return false;
        var clip = layer.Clips.ElementAtOrDefault(slot);
        var menu = new MenuFlyout();
        void Add(string label, Action action, Key key = Key.None, KeyModifiers modifiers = KeyModifiers.None, bool enabled = true)
        {
            var item = Ui.MenuAction(label, action);
            if (key != Key.None) item.InputGesture = new KeyGesture(key, modifiers);
            item.IsEnabled = enabled;
            menu.Items.Add(item);
        }

        if (clip is not null)
        {
            var patch = clip.Kind == SourceKind.Patch;
            Add(ReferenceEquals(layer.ActiveClip, clip) ? "Retrigger" : "Launch", () => _engine.Execute(new(ControlAction.LaunchClip, layerId, slot)));
            if (patch) Add("Edit node patch…", () => _ = OpenPatchEditor(layerId, slot));
            else if (clip.Kind != SourceKind.Spout) Add("Preview…", () => _ = PreviewSelectedClip());
            menu.Items.Add(new Separator());
            if (ClipPlayback.Supports(clip.Kind)) Add("Trim & playback…", () => _ = EditClipPlayback());
            if (ClipFraming.Supports(clip.Kind)) Add("Size & position…", () => _ = EditClipFraming());
            Add("Clip effects", () => OpenEffectInspector(EffectScope.Clip));
            if (!IsPresentationSet && GeneratorLook.CanCapture(clip))
                Add("Save generator look…", () => _ = SaveVisualLook(clip));
            if (IsPresentationSet) Add("Slide settings…", () => OpenPlaylists(clip.Id), enabled: PlaylistSettings.Supports(clip.Kind));
            Add("Learn launch pad or key", () => Learn(new(ControlAction.LaunchClip, layerId, slot)));
            if (!IsPresentationSet) AddStartOptions(menu, layer, clip);
            if (!patch && !IsPresentationSet) Add("New node patch…", () => _ = OpenPatchEditor(layerId, slot));
            menu.Items.Add(new Separator());
            Add("Rename…", () => _ = RenameSelection(false), Key.F2);
            Add("Copy", CopySelection, Key.C, KeyModifiers.Control);
            Add("Cut", CutSelection, Key.X, KeyModifiers.Control);
        }
        else
        {
            AddSources(menu.Items);
            menu.Items.Add(new Separator());
        }
        Add(_cutClips is null ? "Paste" : "Move here", PasteSelection, Key.V, KeyModifiers.Control, _cutClips is not null || _copiedClips is not null);
        if (clip is not null) Add("Delete", DeleteSelection, Key.Delete);

        FocusFirstItem(menu, keyboard);
        if (add) menu.Placement = PlacementMode.Bottom;
        menu.ShowAt(tile, showAtPointer: !keyboard && !add);
        return true;
    }

    private Guid[] StartOptionTargets(LayerState layer, ClipDefinition clip) =>
        _selection.LayerId == layer.Id && _selection.Ids.Contains(clip.Id) ? [.. _selection.Ids] : [clip.Id];

    private void ToggleClipColumnProtection()
    {
        if (SelectedClip is not { } clip || _engine.Find(_selectedLayer) is not { } layer) return;
        var targets = StartOptionTargets(layer, clip);
        SetClipColumnProtection(layer, targets, CountProtectedClips(layer, targets) != targets.Length);
    }

    private static int CountProtectedClips(LayerState layer, Guid[] targets) =>
        layer.Clips.Count(clip => clip is { IgnoreColumnLaunch: true } && targets.Contains(clip.Id));

    private void SetClipColumnProtection(LayerState layer, Guid[] targets, bool protect)
    {
        if (!ReferenceEquals(layer, _engine.Find(layer.Id)) || !_engine.SetClipColumnProtection(layer.Id, targets, protect)) return;
        var subject = targets.Length == 1 ? "Clip" : $"{targets.Length} clips";
        SetStatus(subject + (protect ? " excluded from column launches" :
            layer.IgnoreColumnLaunch ? " included again · layer protection still applies" : " included in column launches") + " · Undo available");
    }

    /// <summary>These settings apply to all selected clips if the menu was opened on one of them.</summary>
    private void AddStartOptions(MenuFlyout menu, LayerState layer, ClipDefinition clip)
    {
        var targets = StartOptionTargets(layer, clip);
        var start = new MenuItem { Header = "Start" };
        foreach (var (label, trigger) in new[] { ("Plays when launched", ClipTrigger.Normal), ("Runs while held", ClipTrigger.Hold), ("Press on, press off", ClipTrigger.Toggle) })
        {
            var item = Ui.MenuAction(label, () => _engine.SetClipTrigger(layer.Id, targets, trigger));
            item.ToggleType = MenuItemToggleType.Radio;
            item.IsChecked = clip.Trigger == trigger;
            start.Items.Add(item);
        }
        menu.Items.Add(start);
        var count = CountProtectedClips(layer, targets);
        var title = targets.Length == 1 ? "Skip this clip in columns" : $"Skip selected clips in columns · {count}/{targets.Length}";
        var protection = Ui.MenuAction(title, () => SetClipColumnProtection(layer, targets, count != targets.Length));
        protection.ToggleType = MenuItemToggleType.CheckBox;
        protection.IsChecked = count == targets.Length;
        ToolTip.SetTip(protection, ClipColumnHelp);
        menu.Items.Add(protection);
        if (clip.Kind.IsLiveInput()) return;
        var autopilot = Ui.MenuAction("Autopilot may start this clip", () => _engine.SetClipAutopilot(layer.Id, targets, clip.SkipAutopilot));
        autopilot.ToggleType = MenuItemToggleType.CheckBox;
        autopilot.IsChecked = !clip.SkipAutopilot;
        menu.Items.Add(autopilot);
    }

    private static ClipDefinition GeneratorClip(string name) =>
        new() { Name = name == GeneratorCatalog.LayersBelow ? "Adjustment" : name, Source = name, Kind = SourceKind.Generator, PadColor = 49 };

    private void AddGenerator(string name)
    {
        if (!AddClip(GeneratorClip(name)) || !GeneratorCatalog.HasSettings(name)) return;
        ShowInspector(ClipTab);
        if (GeneratorCatalog.IsTitle(name)) Dispatcher.UIThread.Post(_textClip.StartTyping, DispatcherPriority.Input);
    }

    private void AddAdjustmentClip()
    {
        if (!AddClip(GeneratorClip(GeneratorCatalog.LayersBelow))) return;
        OpenEffectInspector(EffectScope.Clip);
        SetStatus("Adjustment clip added · its effects change all layers below while it plays");
    }
}
