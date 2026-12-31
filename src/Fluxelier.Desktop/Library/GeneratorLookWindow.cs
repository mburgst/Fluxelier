using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Fluxelier.Core;
using Fluxelier.Desktop.Rendering;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

/// <summary>Inspect the portable settings before deciding whether to render or place a new clip.</summary>
internal sealed class GeneratorLookWindow : Window
{
    private readonly MixerEngine _engine = new(new(2, 1));
    private readonly MediaPool _media = new();
    private readonly GeneratorLook _look;
    private readonly StackPanel _idle;
    private readonly TextBlock _message = Ui.Help("");
    internal Grid Stage { get; } = new();
    internal MixerSurface Surface { get; }
    internal Button Preview { get; }
    internal Button Add { get; }
    internal CheckBox Light { get; } = new() { Content = "Light background", MinHeight = 36 };
    internal CheckBox Bypass { get; } = new() { Content = "Bypass FX", MinHeight = 36 };
    internal ClipDefinition? Playing => _engine.Project.Layers[1].ActiveClip;
    internal string? Message => _message.Text;

    internal GeneratorLookWindow(GeneratorLook look, string destination, int slot, int capacity, bool locked, Func<string?> insert)
    {
        _look = look;
        var clip = look.CreateClip();
        Title = $"{Program.ProductName} · Generator look";
        (Width, Height, MinWidth, MinHeight) = (800, 490, 690, 415);
        Background = Ui.Brush(StudioColors.Background);
        var title = Ui.Text(look.Name, 23, bold: true);
        ToolTip.SetTip(title, look.Name);
        var kind = Ui.Text("GENERATOR LOOK", 11, StudioColors.Accent, true);
        var layout = new Grid { Margin = new Thickness(18), RowDefinitions = new("Auto,*,Auto,Auto"), RowSpacing = 12 };
        Ui.Place(layout, Ui.Columns("*,Auto", title, kind), 0);

        Surface = new MixerSurface(_engine, _media, Stopwatch.StartNew()) { IsVisible = false };
        _idle = Ui.Stack(Ui.Text(look.Source, 19, bold: true), Ui.Help("Start a private preview below."));
        _idle.HorizontalAlignment = HorizontalAlignment.Center;
        _idle.VerticalAlignment = VerticalAlignment.Center;
        Stage.Background = Ui.Brush(StudioColors.Recessed);
        Stage.Children.Add(Surface);
        Stage.Children.Add(_idle);
        Preview = Ui.Button("Preview", Toggle);
        Preview.MinHeight = 38;
        Light.IsCheckedChanged += (_, _) => { if (Playing is not null) Backing(); };
        Bypass.IsEnabled = clip.EffectsEnabled && clip.Effects.Any(e => e.Enabled && e.Kind != EffectKind.Strobe);
        Bypass.IsCheckedChanged += (_, _) => { if (Playing is not null) Play(); };
        ToolTip.SetTip(Bypass, "Compare the original with its effects. This choice affects only the preview.");
        var previewTools = Ui.Columns("Auto,*,Auto,Auto", Preview, new Border(), Bypass, Light);
        previewTools.ColumnSpacing = 10;
        var preview = new Grid { RowDefinitions = new("*,Auto"), RowSpacing = 8 };
        Ui.Place(preview, Stage, 0);
        Ui.Place(preview, previewTools, 0, 1);

        var source = Ui.Text(look.Source, 16, bold: true);
        var blend = Ui.Help($"Blend · {clip.Blend}");
        var effects = Ui.Stack();
        effects.Spacing = 8;
        var hasStrobe = false;
        foreach (var effect in clip.Effects)
        {
            var strobe = effect.Kind == EffectKind.Strobe;
            hasStrobe |= strobe;
            var active = clip.EffectsEnabled && effect.Enabled;
            var label = EffectCatalog.Get(effect.Kind).Name;
            var state = active ? $"{effect.Mix:P0}" : "Off";
            var row = Ui.Columns("*,Auto", Ui.Text(label, 13, active ? StudioColors.Text : StudioColors.Muted),
                Ui.Text(state, 12, strobe ? StudioColors.Pending : StudioColors.Muted));
            ToolTip.SetTip(row, $"{label} · {state} · {effect.MixBlend}");
            effects.Children.Add(row);
        }
        if (look.EffectCount == 0) effects.Children.Add(Ui.Help("This clip has no effects."));
        var info = Ui.Stack(source, blend, new Border { Height = 4 },
            Ui.Text($"CLIP EFFECTS · {look.EffectCount}", 11, StudioColors.Accent, true), effects);
        var split = new Grid { ColumnDefinitions = new("*,220"), ColumnSpacing = 14 };
        Ui.Place(split, preview, 0);
        Ui.Place(split, Ui.Card(new ScrollViewer { Content = info }, 14), 1);
        Ui.Place(layout, split, 0, 1);
        var help = Ui.Help(hasStrobe
            ? "Flashing effect · Strobe is skipped here. Adding the clip keeps its saved Strobe settings."
            : "Preview controls stay here. Adding the clip keeps its saved effects and leaves playback untouched.");
        if (hasStrobe) help.Foreground = Ui.Brush(StudioColors.Pending);
        Ui.Place(layout, help, 0, 2);

        var target = Ui.Text(destination, 14, bold: true);
        ToolTip.SetTip(target, destination);
        _message.Text = locked ? "Edits locked · preview only" : slot >= capacity ? "No free slot from this position." : $"Slot {slot + 1} · Undo available";
        var close = Ui.Button("Close", Close);
        close.IsCancel = true;
        Add = Ui.Button("Add to matrix", () =>
        {
            if (insert() is not { } error) { Close(); return; }
            _message.Text = error;
            _message.Foreground = Ui.Brush(StudioColors.Pending);
            Add!.IsEnabled = false;
        }, "primary");
        close.MinHeight = Add.MinHeight = 40;
        Add.IsEnabled = !locked && slot < capacity;
        var footer = Ui.Columns("*,Auto,Auto", Ui.Stack(target, _message), close, Add);
        footer.ColumnSpacing = 8;
        Ui.Place(layout, footer, 0, 3);
        Content = layout;
        Closed += (_, _) => { _engine.StopAll(); _media.Dispose(); };
    }

    private void Toggle()
    {
        if (Playing is null)
        {
            Backing();
            Play();
        }
        else _engine.StopAll();
        _idle.IsVisible = Playing is null;
        Surface.IsVisible = Playing is not null;
        Preview.Content = Playing is null ? "Preview" : "Stop";
    }

    private void Backing() => Set(0, new ClipDefinition
    {
        Name = "Preview background", Source = GeneratorCatalog.Color, Kind = SourceKind.Generator,
        Fill = new ColorFill(Light.IsChecked == true ? 0xD6DAE0u : 0u)
    });

    private void Play()
    {
        var clip = _look.CreateClip();
        if (Bypass.IsChecked == true) clip.EffectsEnabled = false;
        foreach (var effect in clip.Effects.Where(e => e.Kind == EffectKind.Strobe)) effect.Enabled = false;
        Set(1, clip);
    }

    private void Set(int index, ClipDefinition clip)
    {
        var id = _engine.Project.Layers[index].Id;
        _engine.SetClip(id, 0, clip);
        _engine.Execute(new(ControlAction.LaunchClip, id));
        _engine.ClearHistory();
    }
}
