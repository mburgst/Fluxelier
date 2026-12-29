using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private readonly ToggleButton _performanceLock = new() { Content = "Lock edits" };
    private readonly List<Control> _editOnlyControls = [];
    private bool _editingMediaJob;

    private T EditOnly<T>(T control) where T : Control
    {
        _editOnlyControls.Add(control);
        return control;
    }

    private bool CanEdit(long? revision = null)
    {
        if (_engine.PerformanceLocked)
        {
            SetStatus(MixerEngine.PerformanceLockMessage);
            return false;
        }
        if (revision is long original && original != _engine.PerformanceLockRevision)
        {
            SetStatus("Performance lock changed during the edit. Start the edit again.");
            return false;
        }
        return true;
    }

    private void RefreshPerformanceLock()
    {
        var locked = _engine.PerformanceLocked;
        _performanceLock.IsChecked = locked;
        _performanceLock.Content = locked ? "Edits locked" : "Lock edits";
        foreach (var control in _editOnlyControls) control.IsEnabled = !locked;
        if (_outputEditor?.Content is Control outputEditor) outputEditor.IsEnabled = !locked;
        if (locked)
        {
            CancelMatrixGrouping();
            SetMapping(false);
            if (_learnTarget is not null) _learnStatus.Text = "MIDI Learn cancelled · performance lock is active.";
            _learnTarget = null;
            _cutClips = null;
            _selectionMode = false;
            _dropLayer = null;
            _dropSlot = -1;
            if (_editingMediaJob) _importCancellation?.Cancel();
        }
        _browser.RefreshSet();
        RefreshHistory();
        Refresh();
        RefreshLiveCues();
        SetStatus(locked ? "Edits locked · launch, Stop, cues, faders, MIDI beat presets and F12 available." : "Edits unlocked.");
    }

    /// <summary>
    /// Keys that work in every window of the program, not only in this one: F12 for the blackout, and Undo and Redo where changes count at
    /// once. Dialogs with a draft of their own only get the blackout.
    /// </summary>
    internal void ShareKeys(Window window, bool undo = false)
    {
        window.AddHandler(KeyUpEvent, (_, e) =>
        {
            if (e.Key != Key.F12 || e.KeyModifiers != KeyModifiers.None) return;
            _engine.Execute(new(ControlAction.Blackout));
            e.Handled = true;
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        if (undo) window.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (!e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.Key is not (Key.Z or Key.Y) || window.FocusManager?.GetFocusedElement() is TextBox) return;
            RestoreEdit(e.Key == Key.Y || e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            e.Handled = true;
        });
    }
}
