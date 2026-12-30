using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Fluxelier.Core;
using Fluxelier.Desktop.Rendering;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

/// <summary>Two private mixers. Only built-in sources are accepted and neither mixer can see the live set.</summary>
internal sealed class GeneratorCompareWindow : Window
{
    private readonly MediaPool _media = new();
    private readonly TextBlock _message = Ui.Help("");
    private readonly Func<string[], string?> _place;
    private bool _invalidated;
    internal Pane LeftPreview { get; }
    internal Pane RightPreview { get; }
    internal Button AddBoth { get; }
    internal Button Restart { get; }
    internal CheckBox Light { get; } = new() { Content = "Light background", MinHeight = 36 };
    internal string? Message => _message.Text;

    internal GeneratorCompareWindow(string first, string? second, string layer, int single, int pair, int capacity,
        bool locked, Func<string[], string?> place)
    {
        Title = $"{Program.ProductName} · Compare generators";
        (Width, Height, MinWidth, MinHeight) = (940, 545, 700, 474);
        Background = Ui.Brush(StudioColors.Background);
        _place = place;
        var clock = Stopwatch.StartNew();
        var canAdd = !locked && single < capacity;
        var canPair = !locked && pair + 1 < capacity;
        LeftPreview = new Pane("Left", first, _media, clock, name => Insert([name]));
        RightPreview = new Pane("Right", second, _media, clock, name => Insert([name]));
        var panes = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 14 };
        Ui.Place(panes, Ui.Card(LeftPreview, 12), 0);
        Ui.Place(panes, Ui.Card(RightPreview, 12), 1);
        Restart = Ui.Button("Restart both", RestartBoth, "small");
        Restart.MinHeight = 36;
        ToolTip.SetTip(Restart, "Reset both preview clocks together");
        ToolTip.SetTip(Light, "Use a pale backing to check the transparent parts of overlays. It stays in the preview.");
        Light.IsCheckedChanged += (_, _) =>
        {
            LeftPreview.SetBackground(Light.IsChecked == true);
            RightPreview.SetBackground(Light.IsChecked == true);
        };
        var top = Ui.Columns("*,Auto,Auto", Ui.Text("Compare generators", 23, bold: true), Light, Restart);
        top.ColumnSpacing = 16;
        var cancel = Ui.Button("Close", Close);
        cancel.IsCancel = true;
        AddBoth = Ui.Button("Add both", () =>
        {
            if (LeftPreview.Choice is { } left && RightPreview.Choice is { } right) Insert([left, right]);
        }, "primary");
        cancel.MinHeight = AddBoth.MinHeight = 40;
        void RefreshActions()
        {
            LeftPreview.Add.IsEnabled = !_invalidated && canAdd && LeftPreview.Choice is not null;
            RightPreview.Add.IsEnabled = !_invalidated && canAdd && RightPreview.Choice is not null;
            AddBoth.IsEnabled = canPair && LeftPreview.Add.IsEnabled && RightPreview.Add.IsEnabled;
        }
        LeftPreview.Choices.SelectionChanged += (_, _) => RefreshActions();
        RightPreview.Choices.SelectionChanged += (_, _) => RefreshActions();
        RefreshActions();
        ToolTip.SetTip(AddBoth, "Place left then right in one edit. Undo removes both.");
        var destination = Ui.Text(layer, 14, bold: true);
        ToolTip.SetTip(destination, layer);
        _message.Text = locked ? "Edits locked · preview only" : !canAdd ? "No free slot from this position." :
            $"Single · slot {single + 1}" + (canPair ? $"     Both · slots {pair + 1}–{pair + 2}" : "     No adjacent pair available");
        var target = Ui.Stack(destination, _message);
        target.Spacing = 3;
        var layout = new Grid { Margin = new Thickness(18), RowDefinitions = new("Auto,Auto,*,Auto"), RowSpacing = 10 };
        Ui.Place(layout, top, 0);
        Ui.Place(layout, Ui.Help("Private preview · Change either visual to compare it. Adding clips leaves playback untouched."), 0, 1);
        Ui.Place(layout, panes, 0, 2);
        Ui.Place(layout, Ui.Columns("*,Auto,Auto", target, cancel, AddBoth), 0, 3);
        Content = layout;
        Opened += (_, _) => RestartBoth();
        Closed += (_, _) =>
        {
            LeftPreview.Stop();
            RightPreview.Stop();
            _media.Dispose();
        };
    }

    private void RestartBoth()
    {
        var now = Stopwatch.GetTimestamp();
        LeftPreview.Restart(now);
        RightPreview.Restart(now);
    }

    private void Insert(string[] names)
    {
        if (_invalidated) return;
        if (_place(names) is not { } error) { Close(); return; }
        _invalidated = true;
        _message.Text = error;
        _message.Foreground = Ui.Brush(StudioColors.Pending);
        AddBoth.IsEnabled = LeftPreview.Add.IsEnabled = RightPreview.Add.IsEnabled = false;
    }

    internal sealed class Pane : Grid
    {
        private readonly MixerEngine _engine = new(new(2, 1));
        private readonly TextBlock _description = Ui.Help("");
        private readonly TextBlock _type = Ui.Text("", 12, StudioColors.Accent, true);
        internal MixerSurface Surface { get; }
        internal ComboBox Choices { get; } = new()
        {
            ItemsSource = GeneratorBrowser.Visuals, HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 38,
            MaxDropDownHeight = 350, PlaceholderText = "Choose a generator…"
        };
        internal Button Add { get; }
        internal Button Next { get; }
        internal string? Choice => Choices.SelectedItem as string;

        internal Pane(string side, string? initial, MediaPool media, Stopwatch clock, Action<string> add)
        {
            RowDefinitions = new("Auto,*,36,Auto");
            RowSpacing = 8;
            Surface = new MixerSurface(_engine, media, clock);
            AutomationProperties.SetName(Choices, side + " generator");
            Next = Ui.Button("Next", () => Choices.SelectedIndex = (Choices.SelectedIndex + 1) % GeneratorBrowser.Visuals.Length, "small");
            Next.MinHeight = 38;
            AutomationProperties.SetName(Next, "Next " + side.ToLowerInvariant() + " generator");
            Add = Ui.Button("Add", () => { if (Choice is { } name) add(name); });
            Add.MinHeight = 36;
            if (initial is null) _description.Text = "Only one match. Choose another visual above to compare.";
            Ui.Place(this, Ui.Columns("*,Auto", Choices, Next), 0);
            Ui.Place(this, Surface, 0, 1);
            Ui.Place(this, _description, 0, 2);
            Ui.Place(this, Ui.Columns("*,Auto", _type, Add), 0, 3);
            SetBackground(false);
            Choices.SelectionChanged += (_, _) =>
            {
                if (Choices.SelectedItem is not string name || !GeneratorBrowser.Visuals.Contains(name)) return;
                _description.Text = GeneratorBrowser.Description(name);
                _type.Text = GeneratorBrowser.IsOverlay(name) ? "Alpha overlay" : "Full frame";
                Add.Content = "Add " + name;
                Set(1, new() { Name = name, Source = name, Kind = SourceKind.Generator });
            };
            Choices.SelectedItem = initial;
        }

        private void Set(int index, ClipDefinition clip)
        {
            var id = _engine.Project.Layers[index].Id;
            _engine.SetClip(id, 0, clip);
            _engine.Execute(new(ControlAction.LaunchClip, id));
            _engine.ClearHistory();
        }

        internal void SetBackground(bool light) => Set(0, new ClipDefinition
        {
            Name = "Preview background", Source = GeneratorCatalog.Color, Kind = SourceKind.Generator,
            Fill = new ColorFill(light ? 0xD6DAE0u : 0u)
        });

        internal void Restart(long start)
        {
            if (Choice is not null) _engine.Project.Layers[1].RestartPlayback(start);
        }
        internal void Stop() => _engine.StopAll();
    }
}

public sealed partial class MainWindow
{
    private GeneratorCompareWindow? _generatorCompare;

    private void OpenGeneratorCompare()
    {
        if (_generatorCompare is { } existing) { existing.Activate(); return; }
        var project = _engine.Project;
        if (project.Mode != SetMode.Vj || _engine.Find(_selectedLayer) is not { } layer) return;
        var selection = _inspector.SelectedIndex == MediaTab ? _browser.ComparisonSources() : [];
        var left = selection.FirstOrDefault() ?? GeneratorCatalog.Ridgeline;
        var right = selection.Length == 0 ? GeneratorCatalog.InkFlow : selection.ElementAtOrDefault(1);
        var revision = _engine.PerformanceLockRevision;
        var locked = _engine.PerformanceLocked;
        var original = layer.Clips.ToArray();
        var single = FreeSlot();
        var pair = FreeSlot(2);
        string? Insert(string[] names)
        {
            if (locked || !CanEdit(revision) || !ReferenceEquals(_engine.Project, project) ||
                project.Mode != SetMode.Vj || !ReferenceEquals(layer, _engine.Find(layer.Id)) ||
                !layer.Clips.SequenceEqual(original, ReferenceEqualityComparer.Instance))
                return "The destination or edit lock changed. Reopen Compare.";
            var slot = names.Length == 1 ? single : pair;
            if (slot + names.Length > _engine.Limits.MaxSlotsPerLayer) return "No room for this selection.";
            var result = _engine.InsertClips(layer.Id, slot, [.. names.Select(GeneratorClip)]);
            if (!result.Success) return result.Error ?? "Could not add these generators.";
            SelectPlaced(layer.Id, slot, result.ClipIds);
            SetStatus($"Added {string.Join(" and ", names)} to {layer.Name} · Undo available");
            return null;
        }
        var window = _generatorCompare = new GeneratorCompareWindow(left, right, layer.Name, single, pair,
            _engine.Limits.MaxSlotsPerLayer, locked, Insert);
        window.Closed += (_, _) => _generatorCompare = null;
        _ = window.ShowToolDialog(this);
    }
}
