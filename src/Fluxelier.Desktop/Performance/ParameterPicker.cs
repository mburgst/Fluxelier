using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

/// <param name="Label">Where the parameter is, from the outside to the inside.</param>
internal sealed record ParameterChoice(ControlTarget Target, string Label)
{
    public string Short { get; } = Shorten(Label);
    /// <summary>The effect and its parameter, without the way there.</summary>
    internal static string Shorten(string label)
    {
        var parts = label.Split(" / ");
        var name = parts[^1];
        var id = name.IndexOf(" [", StringComparison.Ordinal);
        if (id >= 0 && name.IndexOf(']', id) is var end and > 0) name = name.Remove(id, end - id + 1);
        return name;
    }
    internal string Place => Label.Contains(" / ", StringComparison.Ordinal) ? Label[..Label.LastIndexOf(" / ", StringComparison.Ordinal)] : "";
}

/// <summary>Finds one parameter of the set by words from its layer, clip, effect or name.</summary>
internal sealed class ParameterPicker : Grid
{
    private const int MaximumShown = 200;
    private IReadOnlyList<ParameterChoice> _choices;
    internal TextBox Search { get; } = new() { PlaceholderText = "Layer, clip, effect or parameter…", MinHeight = 40 };
    internal ListBox Results { get; } = new() { Height = 300 };
    internal event Action<ParameterChoice>? Chosen;

    public ParameterPicker(IReadOnlyList<ParameterChoice> choices)
    {
        _choices = choices;
        RowDefinitions = new("Auto,Auto");
        RowSpacing = 8;
        AutomationProperties.SetName(Search, "Find a parameter");
        AutomationProperties.SetName(Results, "Parameters");
        Results.ItemTemplate = new FuncDataTemplate<ParameterChoice>((choice, _) =>
        {
            if (choice is null) return null;
            var row = Ui.Stack(Ui.Text(choice.Short, 13), Ui.Text(choice.Place, 11, StudioColors.Muted));
            row.Spacing = 1;
            ToolTip.SetTip(row, choice.Label);
            return row;
        });
        Ui.Place(this, Search, 0);
        Ui.Place(this, Results, 0, 1);
        Search.TextChanged += (_, _) => Filter();
        Results.Tapped += (_, args) =>
        {
            if (args.Source is Visual visual && visual.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.Content is ParameterChoice choice) Chosen?.Invoke(choice);
        };
        AddHandler(KeyDownEvent, (_, args) =>
        {
            if (args.Key == Key.Enter)
            {
                if (Results.SelectedItem is ParameterChoice choice) Chosen?.Invoke(choice);
            }
            else if (ReferenceEquals(args.Source, Search) && args.Key is Key.Down or Key.Up && Results.ItemCount > 0)
            {
                Results.SelectedIndex = Math.Clamp(Results.SelectedIndex + (args.Key == Key.Down ? 1 : -1), 0, Results.ItemCount - 1);
                Results.ScrollIntoView(Results.SelectedIndex);
            }
            else return;
            args.Handled = true;
        }, RoutingStrategies.Tunnel);
        Filter();
    }

    private void Filter()
    {
        var words = (Search.Text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Results.ItemsSource = _choices.Where(choice => words.All(word => choice.Label.Contains(word, StringComparison.OrdinalIgnoreCase))).Take(MaximumShown).ToArray();
        Results.SelectedIndex = Results.ItemCount > 0 ? 0 : -1;
    }

    internal void Show(IReadOnlyList<ParameterChoice> choices)
    {
        _choices = choices;
        Filter();
    }
}
