using Avalonia.Controls;
using Avalonia.Layout;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

/// <summary>One demo surface for the lifetime of an explicit Try first session. Only the picker can commit a choice.</summary>
internal sealed class EffectDemo : Grid, IDisposable
{
    internal const int PaneWidth = 208;
    internal PresetPreview Preview { get; } = new();
    internal Button Compare { get; }
    internal Button Add { get; }

    private readonly TextBlock _caption = Ui.Text("", 12, StudioColors.Accent, true);
    private readonly TextBlock _name = Ui.Text("", 14, bold: true);
    private readonly TextBlock _description = Ui.Help("");
    private readonly TextBlock _controls = Ui.Help("");
    private readonly ScrollViewer _details;
    private EffectDescriptor? _selected;
    private bool _original;

    public EffectDemo(Action<EffectKind> add)
    {
        Width = PaneWidth;
        Height = 396;
        RowDefinitions = new("Auto,117,Auto,*,Auto");
        RowSpacing = 6;
        Compare = Ui.Button("Show original", () => { _original = !_original; RenderSelection(); }, "small");
        Add = Ui.Button("Add effect", () => { if (_selected is { } effect) add(effect.Kind); }, "primary");
        foreach (var button in new[] { Compare, Add })
        {
            button.MinHeight = 36;
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
        }
        _details = Ui.InspectorScroll(Ui.Stack(_name, _description, _controls));
        Ui.Place(this, _caption, 0);
        Ui.Place(this, Preview.After, 0, 1);
        Ui.Place(this, Compare, 0, 2);
        Ui.Place(this, _details, 0, 3);
        Ui.Place(this, Add, 0, 4);
    }

    internal void SelectEffect(EffectDescriptor? effect)
    {
        if (effect is not null && _selected == effect) return;
        _selected = effect;
        _original = false;
        _name.Text = effect?.Name ?? "Select an effect";
        _description.Text = effect?.Description ?? "";
        _controls.Text = effect is null ? "" : EffectPicker.ControlsOf(effect);
        _details.ScrollToHome();
        Add.IsEnabled = effect is not null;
        RenderSelection();
    }

    // Make neutral defaults visible on Prism. Adding a stage still uses the normal rack defaults.
    private static EffectPresetStage? Example(EffectKind? kind) => kind switch
    {
        EffectKind.Brightness or EffectKind.Contrast or EffectKind.HueShift or EffectKind.Zoom or EffectKind.Transform
            => new(kind.Value, .72),
        EffectKind.Rotate => new(EffectKind.Rotate, .58),
        EffectKind.Saturation => new(EffectKind.Saturation, .12),
        EffectKind.Displacement => new(EffectKind.Displacement, .25) { DisplacementMap = new(null, "Rings") },
        EffectKind.HslColorMixer => new(EffectKind.HslColorMixer, 1)
        {
            Parameters = System.Collections.Immutable.ImmutableDictionary<string, double>.Empty
                .Add("greenHue", 1).Add("blueLightness", .78).Add("redHue", .1)
        },
        EffectKind.ColorCurves => new(EffectKind.ColorCurves, 1)
        {
            Parameters = System.Collections.Immutable.ImmutableDictionary<string, double>.Empty
                .Add(ColorCurves.Key("Luma", 1), .08).Add(ColorCurves.Key("Luma", 3), .92)
        },
        _ => null
    };

    private void RenderSelection()
    {
        // Never start device, file, model or flashing strobe work while navigating results.
        string? reason = _selected?.Kind switch
        {
            null => "Prism · original",
            EffectKind.Strobe => "Flashing demo disabled",
            EffectKind.HandCutout => "Camera required",
            EffectKind.CubeLut or EffectKind.ImageMask or EffectKind.IsfFilter => "Local file required",
            { } kind when ModelDepthEffects.Supports(kind) => "Depth model required",
            _ => null
        };
        Compare.IsEnabled = reason is null;
        Compare.Content = _original ? "Show effect" : "Show original";
        var example = Example(_selected?.Kind);
        Add.Content = _selected?.Kind == EffectKind.IsfFilter ? "Choose file…" :
            example is null ? "Add effect" : "Add with defaults";
        _caption.Text = reason ?? (_original ? "Prism · original" :
            example is null ? "Prism · effect demo" : "Prism · example settings");
        Preview.SetPreset(reason is null && !_original && _selected is { } fx
            ? new EffectPreset(fx.Name, [example ?? new(fx.Kind, fx.Default)]) : null);
    }

    public void Dispose()
    {
        Children.Remove(Preview.After);
        Preview.Dispose();
    }
}
