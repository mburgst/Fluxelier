using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

internal sealed class RetroPalettePackageWindow : Window
{
    private readonly (RetroPaletteData Palette, CheckBox Include)[] _rows;
    private readonly TextBlock _count = Ui.Help("");
    internal IReadOnlyList<CheckBox> Choices { get; }
    internal Button SelectAllButton { get; }
    internal Button ExportButton { get; }

    public RetroPalettePackageWindow(IEnumerable<RetroPaletteData> palettes, RetroPaletteData? selected)
    {
        Title = "Fluxelier · Export retro palette package";
        Width = 500;
        Height = 465;
        MinWidth = 390;
        MinHeight = 340;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        SelectAllButton = Ui.Button("Select all", ToggleSelection);
        SelectAllButton.MinHeight = 40;
        ExportButton = Ui.Button("Export package", Export, "primary");
        var cancel = Ui.Button("Cancel", Close);
        cancel.IsCancel = true;

        _rows = palettes.OrderBy(palette => palette.Name, StringComparer.CurrentCultureIgnoreCase).Select(palette =>
        {
            var include = new CheckBox
            {
                Content = RetroPaletteWindow.PaletteSummary(palette), MinHeight = 46,
                IsChecked = selected is null || ReferenceEquals(palette, selected)
            };
            AutomationProperties.SetName(include, palette.Name);
            return (palette, include);
        }).ToArray();
        Choices = _rows.Select(row => row.Include).ToArray();
        foreach (var choice in Choices) choice.IsCheckedChanged += (_, _) => RefreshSelection();

        var root = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 14, Margin = new Thickness(20) };
        Ui.Place(root, Ui.Columns("*,Auto", Ui.Text("Palettes to export", 20, bold: true), SelectAllButton), 0);
        Ui.Place(root, Ui.InspectorScroll(Ui.Stack(Choices.ToArray())), 0, 1);
        Ui.Place(root, Ui.Stack(_count, Ui.DialogFooter(cancel, ExportButton)), 0, 2);
        Content = root;
        RefreshSelection();
    }

    private void ToggleSelection()
    {
        var check = Choices.Any(choice => choice.IsChecked != true);
        foreach (var choice in Choices) choice.IsChecked = check;
    }

    private void RefreshSelection()
    {
        var selected = Choices.Count(choice => choice.IsChecked == true);
        _count.Text = $"{selected} of {Choices.Count} palettes selected";
        SelectAllButton.Content = selected == Choices.Count ? "Clear selection" : "Select all";
        ExportButton.IsEnabled = selected > 0;
    }

    private void Export()
    {
        if (ExportButton.IsEnabled)
            Close(_rows.Where(row => row.Include.IsChecked == true).Select(row => row.Palette).ToArray());
    }
}

internal sealed class RetroPaletteDeleteWindow : Window
{
    internal Button ConfirmButton { get; }

    public RetroPaletteDeleteWindow(string paletteName)
    {
        Title = "Fluxelier · Delete retro palette";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var cancel = Ui.Button("Cancel", () => Close(false));
        cancel.IsCancel = true;
        ConfirmButton = Ui.Button("Delete palette", () => Close(true), "primary");
        var body = Ui.Stack(Ui.Text("Delete saved palette?", 21, bold: true),
            Ui.Help(paletteName), Ui.Help("Sets and effect presets keep their saved colors."),
            Ui.DialogFooter(cancel, ConfirmButton));
        body.Margin = new Thickness(20);
        Content = body;
        Opened += (_, _) => cancel.Focus();
    }
}
