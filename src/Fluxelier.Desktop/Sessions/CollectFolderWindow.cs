using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

internal sealed class CollectFolderWindow : Window
{
    private readonly SessionPackage.FolderPlan _plan;
    private readonly TextBlock _count = Metric(), _size = Metric(), _space = Metric(), _detail = Ui.Help("");
    private readonly TextBlock _message = Ui.Help("");
    private readonly ListBox _files = new();
    internal SegmentBar Scope { get; } = new("Whole library", "Used in set");
    internal Button Collect { get; }
    internal Button Cancel { get; }
    internal SessionPackage.FolderContents Selection => Scope.SelectedIndex == 1 ? _plan.Used : _plan.Library;

    internal CollectFolderWindow(SessionPackage.FolderPlan plan)
    {
        _plan = plan;
        Title = $"{Program.ProductName} · Collect set folder";
        (Width, Height, MinWidth, MinHeight) = (740, 558, 592, 482);
        Background = Ui.Brush(StudioColors.Background);
        var layout = new Grid { Margin = new Thickness(18), RowDefinitions = new("Auto,Auto,Auto,Auto,*,Auto,Auto"), RowSpacing = 11 };
        Ui.Place(layout, Ui.Columns("*,Auto", Ui.Text("Collect set folder", 22, bold: true), Scope), 0);
        var folder = Ui.Text(Path.GetFileName(plan.Destination), 14, StudioColors.Accent, true);
        var parent = Ui.Text(Path.GetDirectoryName(plan.Destination)!, 12, StudioColors.Muted);
        var target = Ui.Stack(folder, parent);
        target.Spacing = 3;
        ToolTip.SetTip(target, plan.Destination);
        Ui.Place(layout, Ui.Columns("Auto,*", Ui.Text("NEW FOLDER", 11, StudioColors.Muted, true), target), 0, 1);
        Ui.Place(layout, Ui.Columns("*,*,*", Card("Original files", _count), Card("Data to write", _size),
            Card("Free at destination", _space)), 0, 2);
        Ui.Place(layout, _detail, 0, 3);

        AutomationProperties.SetName(_files, "Originals to collect, unavailable files first");
        _files.ItemTemplate = new FuncDataTemplate<SessionPackage.FolderFile>((file, _) =>
        {
            // Avalonia can clear a recycled row when the selection changes.
            if (file is null) return null;
            var name = Ui.Text(Path.GetFileName(file.Source), 13);
            var use = Ui.Text(file.Used ? "In use" : "Unplaced", 12, file.Used ? StudioColors.Text : StudioColors.Muted);
            var bytes = Ui.Text(file.Issue ?? Size(file.Bytes), 13, file.Issue is null ? StudioColors.Text : StudioColors.Danger);
            bytes.HorizontalAlignment = HorizontalAlignment.Right;
            var line = Ui.Columns("*,85,100", name, use, bytes);
            ToolTip.SetTip(line, file.Source);
            return line;
        });
        Ui.Place(layout, _files, 0, 4);
        Ui.Place(layout, _message, 0, 5);
        Collect = Ui.Button("Collect folder", () => Close(Selection), "primary");
        Cancel = Ui.Button("Cancel", Close);
        Cancel.IsCancel = true;
        Cancel.MinHeight = Collect.MinHeight = 40;
        Ui.Place(layout, Ui.Columns("*,Auto,Auto", Ui.Help("Opens stopped · session.mix.json"), Cancel, Collect), 0, 6);
        Content = layout;
        Scope.Chosen += _ => UpdateSummary();
        UpdateSummary();
    }

    private static TextBlock Metric() => Ui.Text("", 20, bold: true);
    private static Border Card(string label, TextBlock value)
    {
        var content = Ui.Stack(Ui.Text(label, 12, StudioColors.Muted), value);
        content.Spacing = 3;
        return Ui.Card(content, 11);
    }

    private static string Size(long bytes) => bytes switch
    {
        >= 1073741824 => $"{bytes / 1073741824d:N2} GiB",
        >= 1048576 => $"{bytes / 1048576d:N1} MiB",
        >= 1024 => $"{bytes / 1024d:N1} KiB",
        _ => $"{bytes:N0} B"
    };

    private void UpdateSummary()
    {
        var choice = Selection;
        var omitted = _plan.Library.Resources - choice.Resources;
        _count.Text = choice.Originals.Length.ToString("N0");
        _size.Text = choice.Problems == 0 ? Size(choice.RequiredBytes) : "Incomplete";
        _space.Text = _plan.Free is { } available ? Size(available) : "Unknown";
        _files.ItemsSource = choice.Originals;
        var extra = _plan.Library.Resources - _plan.Used.Resources;
        var order = choice.Problems > 0 ? "Missing or empty files first" : "Largest originals first";
        _detail.Text = omitted > 0
            ? $"Unplaced sources left out · {omitted}     Patch inputs included"
            : $"Unplaced sources included · {extra}";
        if (choice.Devices > 0) _detail.Text += $"     Device bindings · {choice.Devices}";
        if (choice.Originals.Length > 1) _detail.Text += $"     {order}";
        Collect.IsEnabled = choice.Fits(_plan.Free);
        _message.Foreground = Ui.Brush(!Collect.IsEnabled ? StudioColors.Danger : _plan.Free is null ? StudioColors.Pending : StudioColors.Muted);
        _message.Text = choice.Problems > 0
            ? $"Missing or empty · {choice.Problems}     " + (Scope.SelectedIndex == 0 && _plan.Used.Problems == 0
                ? "Choose Used in set to skip unplaced files, or relink the originals." : "Relink the originals before collecting.")
            : !Collect.IsEnabled ? "Not enough space. Choose a smaller selection or another destination."
            : _plan.Free is null ? "Free space is unknown. Check the destination before copying."
            : choice.Originals.Length == 0 ? "No external files in this selection. The new folder will contain the set file."
            : "Originals will be copied and verified. Playback copies stay here. The current set will keep its paths.";
    }
}

public sealed partial class MainWindow
{
    private CollectFolderWindow? _collectReview;

    private async Task CollectSetFolder(string? parent = null)
    {
        if (_fileDialogOpen || _importing || _confirmingClose || _closing) return;
        _fileDialogOpen = true;
        try
        {
            if (parent is null)
            {
                var folders = await StorageProvider.OpenFolderPickerAsync(new()
                {
                    Title = "Choose where to create a new set folder", AllowMultiple = false
                });
                if (folders.FirstOrDefault()?.TryGetLocalPath() is not { } target) return;
                parent = target;
            }
            var project = _engine.Project;
            SessionPackage.FolderPlan? plan = null;
            if (!await PrepareMediaJob("Inspecting originals",
                token => SessionPackage.ReviewFolderAsync(parent, project, _engine.Limits, token),
                result => plan = result, editsSet: false) || plan is null) return;

            var window = _collectReview = new CollectFolderWindow(plan);
            var selection = await window.ShowToolDialog<SessionPackage.FolderContents?>(this);
            _collectReview = null;
            if (_closing || !ReferenceEquals(project, _engine.Project)) return;
            if (selection is null) { SetStatus("Folder collection cancelled · set unchanged"); return; }
            string? published = null;
            await PrepareMediaJob("Collecting set", async token => published = await selection.PublishAsync(
                plan.Destination, token, PackageProgress("Copying and verifying")), _ => { }, editsSet: false);
            if (!_closing && published is not null) SetStatus($"Collected {selection.Originals.Length} files · {published}");
        }
        catch (Exception error) { ShowError(error); }
        finally { _collectReview = null; _fileDialogOpen = false; }
    }
}
