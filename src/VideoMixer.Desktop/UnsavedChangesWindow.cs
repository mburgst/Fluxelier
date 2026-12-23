using Avalonia;
using Avalonia.Controls;

namespace VideoMixer.Desktop;

internal sealed class UnsavedChangesWindow : Window
{
    public UnsavedChangesWindow(string sessionName, string? path)
    {
        Title = "Unsaved changes"; Width = 520; SizeToContent = SizeToContent.Height;
        CanResize = false; CanMinimize = false; CanMaximize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var heading = Ui.Help("Save your changes?"); heading.FontSize = 22; heading.FontWeight = Avalonia.Media.FontWeight.SemiBold;
        heading.Foreground = Ui.Brush(StudioColors.Text);
        var name = Ui.Text(sessionName,15,bold:true); ToolTip.SetTip(name,sessionName);
        var location = Ui.Text(path is null ? "This set has not been saved yet." : System.IO.Path.GetFileName(path),12,StudioColors.Muted);
        ToolTip.SetTip(location,path);
        var cancel = Ui.Button("Cancel",() => Close("cancel")); cancel.IsCancel = true;
        var discard = Ui.Button("Discard",() => Close("discard")); ToolTip.SetTip(discard,"Continue without saving these changes");
        var save = Ui.Button("Save",() => Close("save"),"primary"); save.IsDefault = true;
        var body = Ui.Stack(heading, Ui.Card(Ui.Stack(name,location),12),
            Ui.Help("Your clip settings and other edits will be lost if you discard them.")); body.Spacing = 12;
        var root = Ui.Stack(body,Ui.DialogFooter(cancel,discard,save));
        root.Spacing = 16; root.Margin = new Thickness(24); Content = root;
        // Closing the dialog or pressing Escape keeps the current session open.
        Opened += (_,_) => save.Focus();
    }
}
