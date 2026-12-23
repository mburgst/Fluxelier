using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

internal sealed class ShaderTexturePicker : StackPanel
{
    internal readonly TextBox[] Paths = new TextBox[4];
    internal readonly CheckBox[] Nearest = new CheckBox[4],Repeat = new CheckBox[4],Flip = new CheckBox[4];
    internal readonly TextBox[] Attribution = new TextBox[4];
    public ShaderTexturePicker(Window owner,Action<string> message)
    {
        Spacing = 8;
        var help = Ui.Text("Local PNG/JPEG/BMP/WebP · fit within 512 × 512 · copied into the shader bundle. Match the source shader's sampler settings.",12);
        help.TextWrapping = TextWrapping.Wrap; help.TextTrimming = TextTrimming.None; Children.Add(help);
        for (var channel = 0; channel < 4; channel++)
        {
            var index = channel;
            Paths[channel] = new() { PlaceholderText = $"iChannel{channel} · no image",MinHeight = 36,MaxLength = 4096 };
            Nearest[channel] = new() { Content = "Nearest",FontSize = 12,MinHeight = 36 };
            Repeat[channel] = new() { Content = "Repeat",IsChecked = true,FontSize = 12,MinHeight = 36 };
            Flip[channel] = new() { Content = "Flip Y",IsChecked = true,FontSize = 12,MinHeight = 36 };
            ToolTip.SetTip(Nearest[channel],"On: nearest texel. Off: linear interpolation.");
            ToolTip.SetTip(Repeat[channel],"On: repeat image outside 0–1. Off: clamp to the edge.");
            Attribution[channel] = new() { PlaceholderText = "Image author / license (optional)",MaxLength = 4096,MinHeight = 32 };
            async Task Browse()
            {
                try
                {
                    var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = $"Image for iChannel{index}",
                        FileTypeFilter = [new FilePickerFileType("Texture image") { Patterns = ["*.png","*.jpg","*.jpeg","*.bmp","*.webp"] }] });
                    if (files.FirstOrDefault()?.TryGetLocalPath() is { } path) Paths[index].Text = path;
                }
                catch (Exception error) { message(error.Message); }
            }
            var row = new Grid { ColumnDefinitions = new("Auto,*,Auto,Auto"),ColumnSpacing = 6 };
            Ui.Place(row,Ui.Text($"iChannel{channel}",12,StudioColors.Accent,true),0);
            Ui.Place(row,Paths[channel],1); Ui.Place(row,Ui.Button("Browse…",() => _ = Browse()),2);
            Ui.Place(row,Ui.Button("Clear",() => { Paths[index].Text = ""; Attribution[index].Text = ""; }),3);
            Children.Add(Ui.Card(Ui.Stack(row,Ui.Row(Nearest[channel],Repeat[channel],Flip[channel]),Attribution[channel]),8));
        }
    }
    public ShaderTextureInput[] Inputs => Enumerable.Range(0,4).Where(i => !string.IsNullOrWhiteSpace(Paths[i].Text)).Select(i =>
        new ShaderTextureInput(i,Paths[i].Text!.Trim(),Nearest[i].IsChecked == true,Repeat[i].IsChecked == true,Flip[i].IsChecked == true,Attribution[i].Text ?? "")).ToArray();
}
