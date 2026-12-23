using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

internal sealed class PresetDetailsWindow : Window
{
    internal readonly TextBox NameInput = new() { MaxLength=128,MinHeight=40 };
    internal readonly TextBox TagsInput = new() { MinHeight=40,PlaceholderText="e.g. neon, opening, warm" };
    internal readonly Button SaveButton;
    public PresetDetailsWindow(EffectPreset preset,string tags)
    {
        Title="Preset details"; Width=520; MinWidth=440; SizeToContent=SizeToContent.Height;
        CanResize=false; WindowStartupLocation=WindowStartupLocation.CenterOwner;
        NameInput.Text=preset.Name; TagsInput.Text=tags;
        var error=Ui.Help(""); error.Foreground=Ui.Brush(StudioColors.Danger); error.IsVisible=false;
        var cancel=Ui.Button("Cancel",() => Close()); cancel.IsCancel=true;
        SaveButton=Ui.Button("Save",() => {
            try
            {
                var snapshot=PresetLibraryStore.Snapshot(preset with { Name=(NameInput.Text ?? "").Trim() });
                var labels=PresetLibraryStore.Tags(TagsInput.Text);
                Close((snapshot,string.Join(", ",labels)));
            }
            catch(Exception e) { error.Text=e.Message; error.IsVisible=true; }
        },"primary");
        SaveButton.IsDefault=true;
        foreach(var button in new[] {cancel,SaveButton}) { button.MinHeight=40; button.HorizontalAlignment=HorizontalAlignment.Stretch; }
        Content=new Border { Padding=new Thickness(24),Child=Ui.Stack(Ui.Text("Name your preset",22,bold:true),
            Ui.Field("NAME",NameInput),Ui.Field("TAGS · up to 8, separated by commas",TagsInput),error,
            Ui.Columns("*,*",cancel,SaveButton)) };
        Opened+=(_,_) => { NameInput.Focus(); NameInput.SelectAll(); };
    }
}
