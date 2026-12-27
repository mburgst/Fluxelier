using Avalonia;
using Avalonia.Controls;

namespace Fluxelier.Desktop;

/// <summary>Asks before something that cannot be undone. Esc and closing the window mean no.</summary>
internal sealed class QuestionWindow : Window
{
    public QuestionWindow(string question, string consequence, string yes)
    {
        Title = Program.ProductName; Width = 480; SizeToContent = SizeToContent.Height;
        CanResize = false; CanMinimize = false; CanMaximize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var heading = Ui.Help(question);
        (heading.FontSize, heading.FontWeight, heading.Foreground) = (19, Avalonia.Media.FontWeight.SemiBold, Ui.Brush(StudioColors.Text));
        var cancel = Ui.Button("Cancel", () => Close(false));
        cancel.IsCancel = true;
        var root = Ui.Stack(heading, Ui.Help(consequence), Ui.DialogFooter(cancel, Ui.Button(yes, () => Close(true), "primary")));
        (root.Spacing, root.Margin, Content) = (14, new Thickness(24), root);
        Opened += (_, _) => cancel.Focus();
    }
}
