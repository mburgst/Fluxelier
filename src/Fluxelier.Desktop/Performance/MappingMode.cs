using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Fluxelier.Core;
using Fluxelier.Midi;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private readonly Panel _mappingLayer = new() { IsVisible = false };
    private readonly ToggleButton _mapButton = new() { Content = "Map controls", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _mappingHint = Ui.Text("", 13, StudioColors.Text, true);
    private MappingOverlay? _mapping;
    private MidiControlKey? _lastMapped;
    private bool _watchingMidiPorts;
    private const string MappingStart = "Click a control, then move a knob, press a pad or a key.";

    /// <summary>While this is on, each control shows what moves it, and a click makes it wait for a new knob, pad or key.</summary>
    internal bool IsMapping => _mapping is not null;

    private Panel BuildMappingLayer()
    {
        Ui.BarToggle(_mapButton, IconKind.Keys);
        _mapButton.IsCheckedChanged += (_, _) => SetMapping(_mapButton.IsChecked == true);
        ToolTip.SetTip(_mapButton, "Shows on every control which knob, pad or key moves it, and lets you change it · Ctrl+M");
        return _mappingLayer;
    }

    private void SetMapping(bool on)
    {
        if (on && !CanEdit()) on = false;
        if (on != IsMapping)
        {
            CancelMidiLearn();
            _lastMapped = null;
            _mappingLayer.Children.Clear();
            _mapping = null;
            if (on)
            {
                _mapping = new MappingOverlay(_engine, this);
                _mapping.Picked += PickMapping;
                _mapping.Cleared += ClearMapping;
                var done = Ui.Button("Done", () => SetMapping(false), "primary");
                done.MinHeight = 36;
                var banner = new Border
                {
                    Background = Ui.Brush(StudioColors.Raised), BorderBrush = Ui.Brush(StudioColors.Accent), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(14, 6, 6, 6), Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
                    Child = Ui.Columns("Auto,Auto,Auto", _mappingHint, Ui.Text("Right-click removes · Esc ends", 12, StudioColors.Muted), done)
                };
                ((Grid)banner.Child).ColumnSpacing = 14;
                _mappingLayer.Children.AddRange([_mapping, banner]);
                ShowMappingHint(MappingStart);
            }
            else (_mappingHint.Parent as Panel)?.Children.Remove(_mappingHint);
            _mappingLayer.IsVisible = on;
        }
        _mapButton.IsChecked = on;
    }

    private void ShowMappingHint(string text)
    {
        _mappingHint.Text = text;
        AutomationProperties.SetHelpText(_mappingLayer, text);
    }

    private void PickMapping(ControlTarget target)
    {
        if (_mapping is null) return;
        _mapping.Chosen = target;
        Learn(target);
        ShowMappingHint($"{_engine.DescribeMidiTarget(target)} · " + (MixerEngine.IsContinuousMidiAction(target.Action) ? "move a knob or fader" : "press a pad, button or key"));
    }

    private void ClearMapping(ControlTarget target)
    {
        if (_mapping is null) return;
        _learnTarget = null;
        _mapping.Chosen = target;
        var removed = _engine.RemoveMidiBindings(target);
        _mapping.Refresh();
        ShowMappingHint(removed == 0 ? $"{_engine.DescribeMidiTarget(target)} has no mapping" : $"{_engine.DescribeMidiTarget(target)} · mapping removed · Undo brings it back");
    }

    /// <summary>Between two assignments a moved knob shows what it does, instead of doing it.</summary>
    private void ShowMappedControl(MidiMessage message)
    {
        if (_mapping is null) return;
        var key = MidiControlKey.From(message);
        var target = _engine.Project.MidiBindings.FirstOrDefault(binding => MidiControlKey.From(binding) == key)?.Target ?? ControllerProfile.ResolveAny(message, _engine.Project);
        _mapping.Chosen = target is null ? null : _mapping.Targets.FirstOrDefault(entry => _engine.ResolveMidiTarget(entry) == _engine.ResolveMidiTarget(target)) ?? target;
        ShowMappingHint(MidiMappingsWindow.InputLabel(key) + " · " + (target is null ? "not mapped yet. Click a control first." : _engine.DescribeMidiTarget(target)));
    }

    private bool HandleMappingKey(KeyEventArgs args)
    {
        if (_mapping is null) return false;
        if (args.Key == Key.Escape) SetMapping(false);
        else if (args.Key == Key.Delete && _mapping.Chosen is { } target) ClearMapping(target);
        else return false;
        return args.Handled = true;
    }

    /// <summary>A controller that was plugged in or pulled out during a show comes back without any click.</summary>
    private async Task WatchMidiPorts()
    {
        if (_watchingMidiPorts || !_midi.IsConnected || _closing) return;
        _watchingMidiPorts = true;
        try
        {
            var ports = await Task.Run(MidiService.FindPorts);
            if (_closing || _midi.Knows(ports)) return;
            RefreshMidi();
            SetStatus(_midi.Devices.Count == 0 ? "MIDI devices disconnected" : "MIDI · " + _midi.Status);
        }
        catch (Exception error) { AppLog.Write("MIDI ports: " + error.Message); }
        finally { _watchingMidiPorts = false; }
    }

    private async Task ExportMidiMappings()
    {
        if (_fileDialogOpen) return;
        _fileDialogOpen = true;
        try
        {
            var file = await StorageProvider.SaveFilePickerAsync(new()
            {
                Title = "Save MIDI and key mappings", SuggestedFileName = "My controller" + MidiMappingFile.Extension, DefaultExtension = "midimap.json",
                FileTypeChoices = [new("Mappings") { Patterns = ["*" + MidiMappingFile.Extension] }]
            });
            if (file?.TryGetLocalPath() is not { } path) return;
            var mappings = MidiMappingFile.From(_engine.Project);
            await mappings.SaveAsync(path);
            SetStatus($"{mappings.Bindings.Count} mappings saved in {Path.GetFileName(path)}");
        }
        catch (Exception error) { ShowError(error); }
        finally { _fileDialogOpen = false; }
    }

    private async Task ImportMidiMappings()
    {
        if (_fileDialogOpen || !CanEdit()) return;
        _fileDialogOpen = true;
        var revision = _engine.PerformanceLockRevision;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new() { Title = "Load MIDI and key mappings", FileTypeFilter = [new("Mappings") { Patterns = ["*" + MidiMappingFile.Extension] }] });
            if (files.FirstOrDefault()?.TryGetLocalPath() is { } path) await LoadMidiMappings(path, revision);
        }
        catch (Exception error) { ShowError(error); }
        finally { _fileDialogOpen = false; }
    }

    private async Task LoadMidiMappings(string path, long revision)
    {
        var file = await MidiMappingFile.LoadAsync(path);
        if (!CanEdit(revision) || _engine.ImportMidiMappings(file) is not { } result) return;
        SetStatus($"{result.Added} mappings loaded" + (result.Missing > 0 ? $" · {result.Missing} have no matching layer, clip or effect in this set" : "") + " · Undo available");
    }
}
