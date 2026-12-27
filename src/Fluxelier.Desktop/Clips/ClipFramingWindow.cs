using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

internal sealed class ClipFramingWindow : Window
{
    internal sealed record Edit(ClipFraming? Framing);

    public ClipFramingWindow(ClipDefinition clip, (int Width, int Height) canvas)
    {
        Title = "Size & position · " + clip.Name;
        Width = 480; Height = 410; MinWidth = 350; MinHeight = 340;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var saved = clip.Framing ?? new ClipFraming();
        var native = new CheckBox { Content = "Use original pixel size", IsChecked = clip.Framing is not null, MinHeight = 40 };
        var scale = Number(1, 6400, saved.Scale * 100);
        var x = Number(-ClipFraming.MaximumOffset, ClipFraming.MaximumOffset, saved.X);
        var y = Number(-ClipFraming.MaximumOffset, ClipFraming.MaximumOffset, saved.Y);
        var fields = Ui.Stack(Ui.Field("Scale · %", scale), Ui.Columns("*,*", Ui.Field("X offset · px", x), Ui.Field("Y offset · px", y)),
            Ui.Help($"100% places each source pixel on one pixel of the {canvas.Width} × {canvas.Height} canvas. Zero offsets center the image. Positive values move it right and down."));
        fields.IsEnabled = native.IsChecked == true && saved.Travel is null;
        native.IsCheckedChanged += (_, _) => fields.IsEnabled = native.IsChecked == true && saved.Travel is null;
        var apply = Ui.Button("Apply", () =>
        {
            if (native.IsChecked != true) Close(new Edit(null));
            else if (scale.Value is { } zoom && x.Value is { } left && y.Value is { } top)
                Close(new Edit(saved with { Scale = (double)zoom / 100, X = (double)left, Y = (double)top }));
        }, "primary");
        var cancel = Ui.Button("Cancel", Close);
        cancel.IsCancel = true;
        var root = new Grid { Margin = new Thickness(14), RowDefinitions = new("*,Auto"), RowSpacing = 10 };
        var body = Ui.Stack(native, fields);
        if (saved.Travel is not null) body.Children.Insert(1, Ui.Help("Camera move controls this crop. Edit or remove the move in Camera move… Turning off original size also removes the move."));
        Ui.Place(root, Ui.InspectorScroll(body), 0);
        Ui.Place(root, Ui.DialogFooter(cancel, apply), 0, 1);
        Content = root;
        Opened += (_, _) => native.Focus();
    }

    private static NumericUpDown Number(decimal minimum, decimal maximum, double value) => new()
    {
        Minimum = minimum, Maximum = maximum, Value = (decimal)value, Increment = 1, FormatString = "0.##",
        MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch
    };
}

public sealed partial class MainWindow
{
    private async Task EditClipFraming()
    {
        if (!CanEdit() || SelectedClip is not { } clip || !ClipFraming.Supports(clip.Kind)) return;
        var layer = _selectedLayer;
        var project = _engine.Project;
        var previous = clip.Framing;
        var source = clip.Source;
        var revision = _engine.PerformanceLockRevision;
        if (_engine.Find(layer) is not { } owner) return;
        var canvas = project.FramingCanvas(owner);
        var dialog = new ClipFramingWindow(clip, canvas);
        AttachBlackoutShortcut(dialog);
        if (await dialog.ShowToolDialog<ClipFramingWindow.Edit?>(this) is not { } edit) return;
        var current = ReferenceEquals(project, _engine.Project) && CanEdit(revision) && clip.Source == source &&
            clip.Framing == previous && project.FramingCanvas(owner) == canvas;
        SetStatus(current && _engine.SetClipFraming(layer, clip, edit.Framing)
            ? "Clip size and position applied" : "Clip, canvas or framing changed. Reopen Size & position.");
    }
}
