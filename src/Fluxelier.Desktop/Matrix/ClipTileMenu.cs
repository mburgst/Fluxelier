using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    /// <summary>The actions of one matrix slot. Opened with the right mouse button, Shift+F10 or the menu key.</summary>
    private bool OpenTileMenu(Control tile, Guid layerId, int slot, bool keyboard = false)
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
            if (IsPresentationSet) Add("Slide settings…", () => OpenPlaylists(clip.Id), enabled: PlaylistSettings.Supports(clip.Kind));
            Add("Learn launch pad", () => Learn(new(ControlAction.LaunchClip, layerId, slot)));
            if (!patch && !IsPresentationSet) Add("New node patch…", () => _ = OpenPatchEditor(layerId, slot));
            menu.Items.Add(new Separator());
            Add("Rename…", () => _ = RenameSelection(false), Key.F2);
            Add("Copy", CopySelection, Key.C, KeyModifiers.Control);
            Add("Cut", CutSelection, Key.X, KeyModifiers.Control);
        }
        else
        {
            Add("Import media…", () => _ = ImportMedia());
            Add("Media library", OpenLibrary);
            if (!IsPresentationSet) Add("New node patch…", () => _ = OpenPatchEditor(layerId, slot));
            menu.Items.Add(new Separator());
        }
        Add(_cutClips is null ? "Paste" : "Move here", PasteSelection, Key.V, KeyModifiers.Control, _cutClips is not null || _copiedClips is not null);
        if (clip is not null) Add("Delete", DeleteSelection, Key.Delete);

        // The presenter needs one layout pass before an item can take the keyboard focus.
        if (keyboard) menu.Opened += (_, _) => Dispatcher.UIThread.Post(() => menu.Items.OfType<MenuItem>().First().Focus(NavigationMethod.Tab),
            DispatcherPriority.Loaded);
        menu.ShowAt(tile, showAtPointer: !keyboard);
        return true;
    }
}
