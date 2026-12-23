using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace VideoMixer.Desktop;

internal sealed partial class PatchEditorWindow
{
    private sealed record Choice(string Name, object? Value, string Detail = "")
    {
        public override string ToString() => Name;
    }

    private static Button Picker(string title, string prompt, IReadOnlyList<Choice> choices,
        Action<Choice> accept, object? current = null)
    {
        return new Button { Content = title, MinHeight = 36, Flyout = ChoiceFlyout(prompt, choices, accept, current) };
    }

    private static Flyout ChoiceFlyout(string prompt, IReadOnlyList<Choice> choices, Action<Choice> accept, object? current = null,
        string resultsName = "Matching nodes", string? heading = null)
    {
        var query = new TextBox { PlaceholderText = prompt };
        AutomationProperties.SetName(query, prompt);
        var results = new ListBox
        {
            Height = 248,
            ItemTemplate = new FuncDataTemplate<Choice>((choice, _) =>
            {
                if (choice is null) return null;
                var name = Ui.Text(choice.Name, 13, bold: true);
                if (choice.Detail.Length == 0)
                {
                    ToolTip.SetTip(name, choice.Name);
                    return name;
                }
                var detail = Ui.Text(choice.Detail, 11, StudioColors.Muted);
                var row = Ui.Stack(name, detail);
                row.Spacing = 2;
                ToolTip.SetTip(row, $"{choice.Name}\n{choice.Detail}");
                return row;
            })
        };
        AutomationProperties.SetName(results, resultsName);
        var empty = Ui.Help("No matches. Try a different search.");
        var list = new Grid { Height = 250 };
        empty.Margin = new(12);
        empty.VerticalAlignment = VerticalAlignment.Top;
        Ui.Place(list, results, 0);
        Ui.Place(list, empty, 0);
        var form = Ui.Stack(query, list);
        if (heading is not null)
        {
            var target = Ui.Text(heading, 13, bold: true);
            ToolTip.SetTip(target, heading);
            AutomationProperties.SetHelpText(query, heading);
            form.Children.Insert(0, target);
        }
        form.Width = 320;
        var flyout = new Flyout { Content = form, Placement = PlacementMode.BottomEdgeAlignedLeft };
        string? filteredText = null;

        void Filter()
        {
            filteredText = query.Text;
            var search = filteredText?.Trim() ?? "";
            var words = search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var matches = choices.Where(choice => words.All(word =>
                choice.Name.Contains(word, StringComparison.OrdinalIgnoreCase) ||
                choice.Detail.Contains(word, StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(choice => choice.Name.Equals(search, StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(choice => words.All(word => choice.Name.Contains(word, StringComparison.OrdinalIgnoreCase)))
                .ToArray();
            results.ItemsSource = matches;
            results.SelectedItem = (words.Length == 0 ? matches.FirstOrDefault(choice => Equals(choice.Value, current)) : null)
                ?? matches.FirstOrDefault();
            empty.IsVisible = matches.Length == 0;
            if (results.SelectedIndex >= 0) results.ScrollIntoView(results.SelectedIndex);
        }

        void Choose(Choice choice)
        {
            if (!flyout.IsOpen) return;
            flyout.Hide();
            accept(choice);
        }
        results.Tapped += (_, args) =>
        {
            if (args.Source is Visual visual && (visual as ListBoxItem ?? visual.FindAncestorOfType<ListBoxItem>())?.Content is Choice choice)
                Choose(choice);
        };
        form.AddHandler(KeyDownEvent, (_, args) =>
        {
            if (args.Key == Key.Escape) flyout.Hide();
            else if (args.Key == Key.Enter)
            {
                if (filteredText != query.Text) Filter();
                if (results.SelectedItem is Choice choice) Choose(choice);
            }
            else if (ReferenceEquals(args.Source, query) && args.Key is Key.Down or Key.Up && results.ItemCount > 0)
            {
                results.SelectedIndex = Math.Clamp(results.SelectedIndex + (args.Key == Key.Down ? 1 : -1), 0, results.ItemCount - 1);
                results.ScrollIntoView(results.SelectedIndex);
            }
            else return;
            args.Handled = true;
        }, RoutingStrategies.Tunnel);
        query.TextChanged += (_, _) => Filter();
        flyout.Opened += (_, _) =>
        {
            query.Text = "";
            Filter();
            Dispatcher.UIThread.Post(() => { if (flyout.IsOpen) query.Focus(); }, DispatcherPriority.Input);
        };
        return flyout;
    }
}
