using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

internal sealed class TitleGraphicWindow : Window
{
    internal TitleGraphicWindow(ClipDefinition clip, Action blackout)
    {
        var countdown = clip.Source == GeneratorCatalog.Countdown;
        var existing = TitleGraphic.For(clip);
        Title = "Edit " + clip.Source;
        Width = 460; SizeToContent = SizeToContent.Height; CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var text = new TextBox { Text = existing.Text, MaxLength = TitleGraphic.MaximumCharacters, MinHeight = 40 };
        var subtitle = new TextBox { Text = existing.Subtitle, MaxLength = TitleGraphic.MaximumCharacters, MinHeight = 40 };
        var duration = new NumericUpDown
        {
            Minimum = 1, Maximum = TitleGraphic.MaximumSeconds, Value = existing.Seconds, Increment = 1,
            FormatString = "0", MinHeight = 40
        };
        var status = Ui.Help("");
        var color = new TextBox { Text = $"#{existing.Color:X6}", MaxLength = 7, MinHeight = 40 };
        var alignment = new ComboBox { ItemsSource = Enum.GetValues<TitleAlignment>(), SelectedItem = existing.Alignment, MinHeight = 40,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
        var apply = Ui.Button("Apply", () =>
        {
            if (!RgbColor.TryParse(color.Text, out var rgb) || alignment.SelectedItem is not TitleAlignment align)
            {
                status.Text = "Choose an alignment and enter an RGB color such as #FFFFFF.";
                return;
            }
            var value = ((uint)rgb.Red<<16)|((uint)rgb.Green<<8)|rgb.Blue;
            var edit = new TitleGraphic((text.Text ?? "").Trim(), countdown ? "" : (subtitle.Text ?? "").Trim(),
                (int)(duration.Value ?? 0), value, align);
            if (edit.IsValidFor(clip)) Close(edit);
            else status.Text = "Use one line of text and a valid countdown duration.";
        }, "primary");
        apply.IsDefault = true;
        var cancel = Ui.Button("Cancel", Close);
        cancel.IsCancel = true;
        Content = new Border
        {
            Padding = new Thickness(16),
            Child = Ui.Stack(Ui.Field(countdown ? "Label (optional)" : "Text", text),
                countdown ? Ui.Field("Duration in seconds", duration) : Ui.Field("Second line (optional)", subtitle),
                Ui.Columns("*,*", Ui.Field("Text color", color), Ui.Field("Alignment", alignment)),
                status, Ui.DialogFooter(cancel, apply))
        };
        Opened += (_, _) => text.Focus();
        AddHandler(KeyUpEvent, (_, e) =>
        {
            if (e.Key != Key.F12 || e.KeyModifiers != KeyModifiers.None) return;
            blackout();
            e.Handled = true;
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
    }
}

public sealed partial class MainWindow
{
    private bool _editingTitleGraphic;

    private async Task EditTitleGraphic()
    {
        if (_editingTitleGraphic || !CanEdit() || SelectedClip is not { } clip || !TitleGraphic.Supports(clip)) return;
        _editingTitleGraphic = true;
        var project = _engine.Project;
        var layer = _selectedLayer;
        var expected = clip.TitleGraphic;
        var editRevision = _engine.PerformanceLockRevision;
        try
        {
            var window = new TitleGraphicWindow(clip, () => _engine.Execute(new(ControlAction.Blackout)));
            if (await window.ShowToolDialog<TitleGraphic?>(this) is { } graphic && CanEdit(editRevision) && ReferenceEquals(project, _engine.Project))
                SetStatus(_engine.SetTitleGraphic(layer, clip, expected, graphic) ? "Title updated · Undo available" : "The generator changed; open it again.");
        }
        finally { _editingTitleGraphic = false; }
    }
}
