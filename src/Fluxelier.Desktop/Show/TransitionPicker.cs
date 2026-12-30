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
using Fluxelier.Core;

namespace Fluxelier.Desktop;

/// <summary>Browsing never edits the live mix. Only an explicit tap or Enter chooses a style.</summary>
internal sealed class TransitionPicker : Button
{
    protected override Type StyleKeyOverride => typeof(Button);

    private sealed record Choice(TransitionStyle? Style, string Name, string Family, string Hint)
    {
        public override string ToString() => Name;
    }

    private readonly TextBlock _label = Ui.Text("");
    private readonly Flyout _menu = new();
    private readonly TextBlock _summary = Ui.Text("", 12, StudioColors.Muted);
    private readonly Choice[] _styles;
    private object? _target;
    private TransitionStyle? _feed;
    internal TextBox Query { get; } = new() { PlaceholderText = "Find a transition…", MinHeight = 38 };
    internal ComboBox Family { get; } = new() { MinHeight = 38, HorizontalAlignment = HorizontalAlignment.Stretch };
    internal ListBox Results { get; } = new() { Height = 290, Background = Ui.Brush(StudioColors.Recessed) };
    internal TransitionStyle? Selected { get; private set; }
    internal event Action? Chosen;

    internal TransitionPicker(bool crossfader = false)
    {
        _styles = (crossfader ? CrossfadeSettings.Styles : TransitionCatalog.All)
            .Select(entry => new Choice(entry.Style, entry.Name, entry.Family, entry.Hint)).ToArray();
        HorizontalAlignment = HorizontalAlignment.Stretch;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        Padding = new Thickness(10, 4);
        MinHeight = 40;
        Content = Ui.Columns("Auto,*,Auto", new Icon(IconKind.Search, 14), _label, new Icon(IconKind.Chevron, 10));
        AutomationProperties.SetName(Query, "Search transitions by name or description");
        AutomationProperties.SetName(Family, "Transition family");
        AutomationProperties.SetName(Results, "Transitions");
        Family.ItemsSource = _styles.Select(entry => entry.Family).Distinct().Order().Prepend("All styles").ToArray();
        ScrollViewer.SetHorizontalScrollBarVisibility(Results, ScrollBarVisibility.Disabled);
        Results.ItemTemplate = new FuncDataTemplate<Choice>((choice, _) =>
        {
            if (choice is null) return null;
            var tag = choice.Style == Selected ? "Current · " + choice.Family : choice.Family;
            var row = Ui.Stack(Ui.Columns("*,Auto", Ui.Text(choice.Name, 14, bold: true), Ui.Text(tag, 12, StudioColors.Accent)),
                Ui.Help(choice.Hint));
            row.Spacing = 2;
            return row;
        });
        var panel = Ui.Stack(Ui.Columns("*,138", Query, Family), Results,
            Ui.Columns("*,Auto", _summary, Ui.Text("↑ ↓  Browse    Enter  Choose    Esc  Close", 12, StudioColors.Muted)));
        panel.Width = 430;
        _menu.Content = panel;
        Flyout = _menu;
        _menu.Opened += (_, _) =>
        {
            Query.Text = "";
            Family.SelectedIndex = 0;
            Filter();
            Dispatcher.UIThread.Post(() => { if (_menu.IsOpen) Query.Focus(); }, DispatcherPriority.Input);
        };
        Query.PropertyChanged += (_, change) => { if (change.Property == TextBox.TextProperty) Filter(); };
        Family.SelectionChanged += (_, _) => Filter();
        Results.Tapped += (_, args) =>
        {
            if (args.Source is Visual visual && (visual as ListBoxItem ?? visual.FindAncestorOfType<ListBoxItem>())?.Content is Choice item)
                Choose(item);
        };
        panel.AddHandler(KeyDownEvent, OnPickerKey, RoutingStrategies.Tunnel);
    }

    /// <summary>A null selection inherits the feed style. Changing the edited object closes any pending search.</summary>
    internal void Display(object? target, TransitionStyle? style, TransitionStyle? feed = null)
    {
        if (ReferenceEquals(target, _target) && style == Selected && feed == _feed) return;
        if (_menu.IsOpen) _menu.Hide();
        (_target, Selected, _feed) = (target, style, feed);
        var entry = TransitionCatalog.Get(style ?? feed ?? TransitionStyle.Cut);
        _label.Text = style is null ? "Feed · " + entry.Name : entry.Name;
        ToolTip.SetTip(this, $"{_label.Text} · {entry.Hint}\nSearch by style, family or description");
        AutomationProperties.SetHelpText(this, $"{_label.Text}. {entry.Hint}");
    }

    private void Filter()
    {
        var query = Query.Text?.Trim() ?? "";
        IEnumerable<Choice> choices = _styles;
        if (_feed is { } feed)
            choices = choices.Prepend(new(null, "Use feed · " + TransitionCatalog.Get(feed).Name, "Basics", "Follow the feed when its transition changes"));
        var found = choices.Where(item => Family.SelectedIndex <= 0 || item.Family == Family.SelectedItem as string)
            .Select(item => (Item: item, Rank: CommandMatch.Rank(query, item.Name, item.Family + " " + item.Hint)))
            .Where(item => item.Rank is not null).OrderBy(item => item.Rank).Select(item => item.Item).ToArray();
        Results.ItemsSource = found;
        _summary.Text = found.Length switch { 0 => "No matches", 1 => "1 match", _ => $"{found.Length} matches" };
        if (found.Length == 0) return;
        Results.SelectedIndex = query.Length == 0 ? Math.Max(0, Array.FindIndex(found, item => item.Style == Selected)) : 0;
        Results.ScrollIntoView(Results.SelectedIndex);
    }

    private void OnPickerKey(object? sender, KeyEventArgs args)
    {
        if (Family.IsKeyboardFocusWithin || Family.IsDropDownOpen) return;
        switch (args.Key)
        {
            case Key.Escape: _menu.Hide(); break;
            case Key.Enter:
                if (Results.SelectedItem is Choice choice) Choose(choice);
                break;
            case Key.Up or Key.Down when Results.ItemCount > 0:
                Results.SelectedIndex = Math.Clamp(Results.SelectedIndex + (args.Key == Key.Up ? -1 : 1), 0, Results.ItemCount - 1);
                Results.ScrollIntoView(Results.SelectedIndex);
                break;
            default: return;
        }
        args.Handled = true;
    }

    private void Choose(Choice choice)
    {
        if (!_menu.IsOpen || !IsEffectivelyEnabled || !Results.Items.Contains(choice)) return;
        _menu.Hide();
        if (choice.Style == Selected) return;
        Display(_target, choice.Style, _feed);
        Chosen?.Invoke();
    }
}
