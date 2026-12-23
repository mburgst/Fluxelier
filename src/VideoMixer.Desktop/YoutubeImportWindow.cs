using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

internal sealed record YoutubeImportRequest(string Url,int Height);
internal sealed class YoutubeImportWindow : Window
{
    internal readonly TextBox Link = new() { PlaceholderText = "https://www.youtube.com/watch?v=…", MinHeight = 44 };
    private readonly ComboBox _quality = new() { ItemsSource = new[] { "720p · 30 fps", "1080p · 30 fps" }, SelectedIndex = 0, MinHeight = 44, Width = 190 };

    public YoutubeImportWindow(string destination,string? url)
    {
        Title = $"{Program.ProductName} · YouTube import"; Width = 680; Height = 410; MinWidth = 460; MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Link.Text = url;
        Link.MaxLength = 2048;
        AutomationProperties.SetName(Link,"YouTube video link");
        AutomationProperties.SetName(_quality,"Maximum quality");
        var message = Ui.Help("");
        message.Name = "ImportValidationMessage";
        message.Foreground = Ui.Brush(StudioColors.Danger);
        message.IsVisible = false;
        AutomationProperties.SetLiveSetting(message,AutomationLiveSetting.Polite);
        Link.PropertyChanged += (_,e) => { if (e.Property == TextBox.TextProperty) message.IsVisible = false; };

        void Submit()
        {
            try { var link = YoutubeLink.Parse(Link.Text ?? ""); Close(new YoutubeImportRequest(link.Url,_quality.SelectedIndex == 1 ? 1080 : 720)); }
            catch (FormatException error)
            {
                message.Text = error.Message;
                message.IsVisible = true;
                Link.Focus();
                Link.SelectAll();
            }
        }

        var paste = Ui.Button("Paste link",() => { Link.Focus(); Link.SelectAll(); Link.Paste(); });
        paste.MinHeight = 44;
        var linkField = Ui.Field("Video link",Ui.Columns("*,Auto",Link,paste));
        var qualityField = Ui.Field("Maximum quality",_quality);
        _quality.HorizontalAlignment = HorizontalAlignment.Left;
        var description = Ui.Help($"Import a video up to {YoutubeVideo.MaximumMinutes} minutes long. Fluxelier saves a silent MP4 and reuses it on later imports. Import only videos you may download.");
        var target = Ui.Help(destination);
        target.Foreground = Ui.Brush(StudioColors.Accent);
        var location = Ui.Help($"Media folder · {YoutubeImporter.DefaultDirectory}");
        ToolTip.SetTip(location,YoutubeImporter.DefaultDirectory);

        var import = Ui.Button("Import video",Submit,"primary");
        var cancel = Ui.Button("Cancel",Close);
        cancel.IsCancel = true;
        var root = new Grid { Margin = new Thickness(22), RowDefinitions = new("Auto,*,Auto"), RowSpacing = 12 };
        Ui.Place(root,Ui.Text("YouTube import",23,bold:true),0);
        Ui.Place(root,new ScrollViewer { Content = Ui.Stack(target,linkField,qualityField,description,location),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, AllowAutoHide = false },0,1);
        Ui.Place(root,Ui.Stack(message,Ui.DialogFooter(cancel,import)),0,2);
        Content = root;
        Opened += (_,_) => { Link.Focus(); Link.SelectAll(); };
        Link.KeyDown += (_,e) => { if (e.Key == Key.Enter) { Submit(); e.Handled = true; } };
    }
}
