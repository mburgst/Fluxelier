using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace VideoMixer.Desktop;

internal static class StudioColors
{
    public const string Background = "#181715";
    public const string Surface = "#201F1C";
    public const string Raised = "#2A2824";
    public const string Recessed = "#141311";
    public const string Border = "#3D3933";
    public const string ControlBorder = "#655D51";
    public const string Text = "#E8DFD3";
    public const string Muted = "#B9AEA0";
    public const string Accent = "#D7AD73";
    public const string Live = "#ABC39E";
    public const string Pending = "#E3C28F";
    public const string Danger = "#F2A292";
    public const string Selection = "#B5C7D9";
    public const string Focus = "#F4DBAF";

    private static readonly IReadOnlyDictionary<string, IBrush> Brushes = new[]
    {
        Background, Surface, Raised, Recessed, Border, ControlBorder, Text, Muted,
        Accent, Live, Pending, Danger, Selection, Focus
    }.ToDictionary(value => value, value => (IBrush)new ImmutableSolidColorBrush(Color.Parse(value)));

    public static IBrush Brush(string color) => Brushes.TryGetValue(color, out var brush)
        ? brush
        : new ImmutableSolidColorBrush(Color.Parse(color));
}
