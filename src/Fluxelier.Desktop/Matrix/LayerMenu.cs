using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private sealed record LayerDrag(MixerProject Project, Guid LayerId, long EditRevision);
    private static readonly DataFormat<LayerDrag> LayerDragFormat = DataFormat.CreateInProcessFormat<LayerDrag>("fluxelier-layer");

    /// <summary>The commands of one layer. Opened with the right mouse button, Shift+F10 or the menu key on its name.</summary>
    private bool OpenLayerMenu(Control anchor, Guid layerId, bool keyboard = false)
    {
        if (_engine.PerformanceLocked || _directGroupKind is not null || _engine.Find(layerId) is not { } layer) return false;
        if (_selectedLayer != layerId) Select(layerId, layer.ActiveSlot ?? 0, false);
        var row = IsPresentationSet ? "feed" : "layer";
        var index = _engine.Project.Layers.IndexOf(layer);
        var menu = new MenuFlyout();
        MenuItem Add(string label, Action run, bool enabled = true)
        {
            var item = Ui.MenuAction(label, run);
            item.IsEnabled = enabled;
            menu.Items.Add(item);
            return item;
        }

        Add("Rename…", () => _ = RenameSelection(true));
        Add(IsPresentationSet ? "Feed effects" : "Layer effects", () => OpenEffectInspector(EffectScope.Layer));
        if (IsPresentationSet) Add("Playlist, timing & screen…", () => OpenPlaylists());
        else
        {
            Add("Transition & autopilot…", () => ShowInspector(SetTab));
            Add("Layer groups…", OpenLayerGroups);
            foreach (var ancestor in Ancestors(layer))
                Add($"Collapse group · {ancestor.Name}", () => SetGroupFold(ancestor.Id, true));
            menu.Items.Add(new Separator());
            var show = _engine.Project.Show;
            var group = new MenuItem { Header = "A/B group" };
            foreach (var (label, id) in new[] { ("None", (Guid?)null), (show.A.Name, show.A.Id), (show.B.Name, show.B.Id) })
            {
                // A group only has a meaning with the crossfader, so the choice also turns it on.
                var item = Ui.MenuAction(label, () => { if (_engine.SetLayerGroup(layerId, id) && id is not null) _engine.SetCrossfadeEnabled(true); });
                item.ToggleType = MenuItemToggleType.Radio;
                item.IsChecked = layer.GroupId == id;
                group.Items.Add(item);
            }
            menu.Items.Add(group);
            var keep = Add("Protect from column launches", () => _engine.SetIgnoreColumnLaunch(layerId, !layer.IgnoreColumnLaunch));
            keep.ToggleType = MenuItemToggleType.CheckBox;
            keep.IsChecked = layer.IgnoreColumnLaunch;
        }
        menu.Items.Add(new Separator());
        Add("Move up", () => MoveLayer(layerId, index - 1), index > 0);
        Add("Move down", () => MoveLayer(layerId, index + 1), index < _engine.Project.Layers.Count - 1);
        menu.Items.Add(new Separator());
        Add($"Add {row}", () => _engine.AddLayer(), _engine.Project.Layers.Count < _engine.Limits.MaxLayers);
        Add($"Clear {row}", () => { if (_engine.ClearLayer(layerId)) SetStatus($"{_engine.Project.NameOf(layer)} cleared · Undo restores its clips"); }, layer.Clips.Any(clip => clip is not null));
        Add($"Remove {row}", RemoveLayer, layer.Clips.All(clip => clip is null) && _engine.Project.Layers.Count > 1);
        FocusFirstItem(menu, keyboard);
        menu.ShowAt(anchor, showAtPointer: !keyboard);
        return true;
    }

    // The presenter needs one layout pass before an item can take the keyboard focus.
    private static void FocusFirstItem(MenuFlyout menu, bool keyboard)
    {
        if (keyboard) menu.Opened += (_, _) => Dispatcher.UIThread.Post(() => menu.Items.OfType<MenuItem>().First(item => item.IsEnabled).Focus(NavigationMethod.Tab),
            DispatcherPriority.Loaded);
    }

    private void MoveLayer(Guid layerId, int target)
    {
        if (_engine.MoveLayer(layerId, target)) SetStatus($"{_engine.Project.NameOf(_engine.Find(layerId)!)} is now row {target + 1} · Undo available");
    }

    /// <summary>The name of a layer is also the handle that moves it.</summary>
    private void WireLayerDrag(Control handle, Guid layerId)
    {
        PointerPressedEventArgs? press = null;
        var origin = default(Point);
        handle.AddHandler(PointerPressedEvent, (_, args) =>
        {
            press = args.Pointer.Type != PointerType.Touch && args.GetCurrentPoint(handle).Properties.IsLeftButtonPressed ? args : null;
            origin = args.GetPosition(handle);
        }, RoutingStrategies.Tunnel);
        handle.AddHandler(PointerMovedEvent, (_, args) =>
        {
            if (press is not { } start || Math.Abs(args.GetPosition(handle).Y - origin.Y) < 10) return;
            press = null;
            args.Pointer.Capture(null);
            args.Handled = true;
            _ = DragLayer(start, layerId);
        }, RoutingStrategies.Tunnel);
        handle.AddHandler(PointerReleasedEvent, (_, _) => press = null, RoutingStrategies.Tunnel);
    }

    private async Task DragLayer(PointerPressedEventArgs press, Guid layerId)
    {
        if (_dragInProgress || !CanEdit() || _engine.Find(layerId) is not { } layer) return;
        _dragInProgress = true;
        var data = new DataTransfer();
        data.Add(DataTransferItem.Create(LayerDragFormat, new LayerDrag(_engine.Project, layerId, _engine.PerformanceLockRevision)));
        SetStatus($"Moving {_engine.Project.NameOf(layer)} · drop it on another row · Esc cancels");
        try { await DragDrop.DoDragDropAsync(press, data, DragDropEffects.Move); }
        catch (Exception error) { ShowError(error); }
        finally { _dragInProgress = false; ClearDropHighlight(); }
    }

    private bool CanDrop(LayerDrag drag, Guid target) => drag.LayerId != target && ReferenceEquals(drag.Project, _engine.Project) &&
        drag.EditRevision == _engine.PerformanceLockRevision && !_engine.PerformanceLocked;
}
