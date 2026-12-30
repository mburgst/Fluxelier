using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

internal sealed record PresetChoice(EffectPreset Preset,bool Append);

internal sealed class PresetLibraryWindow : Window
{
    private readonly PresetLibraryStore _store;
    private readonly Func<EffectPreset?> _capture;
    private readonly string _targetName;
    private readonly CancellationTokenSource _lifetime=new();
    internal readonly PresetPreview Preview=new();
    internal readonly TextBox Search=new() { PlaceholderText="Search name, tag or effect…",MinHeight=40 };
    internal readonly ComboBox Filter=new() { ItemsSource=new[] { "All presets","Included","My presets","Favorites","Archived" },SelectedIndex=0,MinHeight=40,HorizontalAlignment=HorizontalAlignment.Stretch };
    internal readonly ListBox Results=new();
    internal readonly Button ReplaceButton,AppendButton,FavoriteButton,ArchiveButton,SaveCurrentButton;
    private readonly Button _edit,_export,_import,_reload;
    private readonly TextBlock _name=Ui.Text("Choose a preset",22,bold:true),_tags=Ui.Text("",12,StudioColors.Muted);
    private readonly TextBlock _status=Ui.Help("Loading library…"),_target=Ui.Help("");
    private readonly TextBlock _chainState=Ui.Text("",12,StudioColors.Muted);
    private readonly StackPanel _stages=new() { Spacing=6 };
    private readonly ScrollViewer _stageScroll;
    private readonly ComboBox _generator=new() { ItemsSource=GeneratorCatalog.Names,SelectedItem="Prism",MinHeight=40,HorizontalAlignment=HorizontalAlignment.Stretch };
    private bool _busy,_closed,_listing;
    internal PresetLibraryItem? Selected => (Results.SelectedItem as ListBoxItem)?.Tag as PresetLibraryItem;
    internal Task Ready { get; private set; }=Task.CompletedTask;
    internal bool Busy => _busy;
    public PresetLibraryWindow(PresetLibraryStore store,Func<EffectPreset?> capture,string target)
    {
        _store=store; _capture=capture; _targetName=target;
        Title="Effect preset library"; Width=1040; Height=760; MinWidth=860; MinHeight=620;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        _reload=ActionButton("Reload",async () => { await _store.LoadAsync(_lifetime.Token); RefreshList(); _status.Text="Library reloaded."; });
        SaveCurrentButton=ActionButton("Save current…",SaveCurrent);
        _import=ActionButton("Import…",Import);
        FavoriteButton=ActionButton("Favorite",async () => { if(Selected is { } p) { await _store.SetFavoriteAsync(p.Key,!p.Favorite,_lifetime.Token); RefreshList(p.Key); } });
        ArchiveButton=ActionButton("Archive",async () => { if(Selected is { BuiltIn:false } p) { await _store.SetArchivedAsync(p.Key,!p.Archived,_lifetime.Token); RefreshList(); _status.Text=p.Archived ? "Preset restored." : "Preset archived · restore it using the Archived filter."; } });
        _edit=ActionButton("Edit details…",EditDetails);
        _export=ActionButton("Export…",Export);
        ReplaceButton=Ui.Button("Replace",() => Choose(false),"primary");
        AppendButton=Ui.Button("Append",() => Choose(true));
        var close=Ui.Button("Close",() => Close()); close.IsCancel=true;
        foreach(var b in new[] {ReplaceButton,AppendButton,close}) { b.MinHeight=44; b.MinWidth=100; }
        SaveCurrentButton.MinHeight=44;
        Search.TextChanged+=(_,_) => RefreshList(); Filter.SelectionChanged+=(_,_) => RefreshList();
        Results.SelectionChanged+=(_,_) => { if(!_listing) ShowSelection(); };
        _generator.SelectionChanged+=(_,_) => { if(_generator.SelectedItem is string name) Preview.SetGenerator(name); };
        _stageScroll=Ui.InspectorScroll(_stages);
        _stageScroll.Focusable=true;
        _stageScroll.KeyDown+=ScrollEffectOrder;
        AutomationProperties.SetName(_stageScroll,"Preset effect order");
        AutomationProperties.SetName(Search,"Search presets");
        AutomationProperties.SetName(Filter,"Filter presets");
        AutomationProperties.SetName(Results,"Matching presets");
        AutomationProperties.SetName(_generator,"Demo source");
        Results.AutoScrollToSelectedItem=false;
        ScrollViewer.SetAllowAutoHide(Results,false);
        ScrollViewer.SetHorizontalScrollBarVisibility(Results,ScrollBarVisibility.Disabled);
        var left=new Grid { RowDefinitions=new("Auto,Auto,*,Auto"),RowSpacing=8 };
        Ui.Place(left,Search,0); Ui.Place(left,Filter,0,1); Ui.Place(left,Results,0,2);
        Ui.Place(left,Ui.Columns("*,*",_import,_reload),0,3);
        var body=new Grid { ColumnDefinitions=new("260,*"),ColumnSpacing=16 };
        Ui.Place(body,left,0); Ui.Place(body,BuildSelection(),1);

        _target.MaxLines=1;
        _status.MaxLines=2;
        _target.TextTrimming=_status.TextTrimming=TextTrimming.CharacterEllipsis;
        _target.Bind(ToolTip.TipProperty,_target.GetObservable(TextBlock.TextProperty));
        _status.Bind(ToolTip.TipProperty,_status.GetObservable(TextBlock.TextProperty));
        _status.PropertyChanged+=(_,e) => { if(e.Property==TextBlock.TextProperty) _status.IsVisible=!string.IsNullOrEmpty(_status.Text); };
        var feedback=Ui.Stack(_target,_status); feedback.Spacing=3;
        var footer=new Border { BorderThickness=new Thickness(0,1,0,0),BorderBrush=Ui.Brush(StudioColors.Border),
            Padding=new Thickness(0,12,0,0),Child=Ui.Columns("*,Auto",feedback,Ui.Row(close,AppendButton,ReplaceButton)) };
        var root=new Grid { Margin=new Thickness(24),RowDefinitions=new("Auto,*,Auto"),RowSpacing=12 };
        Ui.Place(root,Ui.Columns("*,Auto",Ui.Text("Effect preset library",24,bold:true),SaveCurrentButton),0);
        Ui.Place(root,body,0,1); Ui.Place(root,footer,0,2);
        Content=root;
        Opened+=(_,_) => Ready=Run(async () => { await _store.LoadAsync(_lifetime.Token); RefreshList(); _status.Text=""; });
        Closed+=(_,_) => { _closed=true; _lifetime.Cancel(); Preview.Dispose(); };
        RefreshList();
    }

    private Control BuildSelection()
    {
        Control PreviewPane(string caption, Control surface, string color)
        {
            surface.Height=144;
            var frame=new Border { Background=Ui.Brush(StudioColors.Recessed),CornerRadius=new CornerRadius(5),
                ClipToBounds=true,Child=surface };
            var panel=Ui.Stack(Ui.Text(caption,11,color),frame);
            panel.Spacing=4;
            return panel;
        }

        var heading=Ui.Stack(_name,_tags); heading.Spacing=2;
        var detail=new Grid { RowDefinitions=new("Auto,Auto,Auto,Auto,Auto,*"),RowSpacing=8 };
        Ui.Place(detail,heading,0);
        Ui.Place(detail,Ui.Columns("Auto,*",Ui.Text("Demo source",12,StudioColors.Muted),_generator),0,1);
        Ui.Place(detail,Ui.Columns("*,*",PreviewPane("Original",Preview.Before,StudioColors.Muted),
            PreviewPane("With preset",Preview.After,StudioColors.Accent)),0,2);
        Ui.Place(detail,Ui.Columns("*,*,*,*",FavoriteButton,_edit,_export,ArchiveButton),0,3);
        Ui.Place(detail,Ui.Columns("*,Auto",Ui.Text("Effect order",13,bold:true),_chainState),0,4);
        Ui.Place(detail,_stageScroll,0,5);
        return detail;
    }

    private void ScrollEffectOrder(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None) return;
        switch (e.Key)
        {
            case Key.Up: _stageScroll.LineUp(); break;
            case Key.Down: _stageScroll.LineDown(); break;
            case Key.PageUp: _stageScroll.PageUp(); break;
            case Key.PageDown: _stageScroll.PageDown(); break;
            case Key.Home: _stageScroll.ScrollToHome(); break;
            case Key.End: _stageScroll.ScrollToEnd(); break;
            default: return;
        }
        e.Handled = true;
    }

    private Button ActionButton(string label,Func<Task> action)
    {
        var button=Ui.Button(label,() => _=Run(action)); button.MinHeight=40;
        button.HorizontalAlignment=HorizontalAlignment.Stretch; return button;
    }
    private async Task Run(Func<Task> action)
    {
        if(_busy || _closed) return;
        _busy=true; RefreshTarget();
        try { await action(); }
        catch(OperationCanceledException) when(_closed) { }
        catch(Exception e) { if(!_closed) _status.Text=e.Message; }
        finally { _busy=false; if(!_closed) RefreshTarget(); }
    }
    internal void RefreshList(string? key=null)
    {
        if(_closed) return;
        key ??=Selected?.Key;
        _listing=true;
        var rows=_store.Query(Search.Text,(PresetLibraryFilter)Math.Max(0,Filter.SelectedIndex)).Select(p =>
        {
            var caption=Ui.Stack(Ui.Text((p.Favorite ? "★ " : "")+p.Preset.Name,14,bold:true),
                Ui.Text((p.BuiltIn ? "Included" : "Personal")+" · "+(p.Preset.Effects.Count == 1 ? "1 stage" : p.Preset.Effects.Count+" stages"),11,StudioColors.Muted));
            caption.Spacing=3;
            var row=new ListBoxItem { Tag=p,MinHeight=54,Padding=new Thickness(10,6),Content=caption,
                HorizontalContentAlignment=HorizontalAlignment.Stretch };
            ToolTip.SetTip(row,p.Preset.Name);
            return row;
        }).ToArray();
        Results.ItemsSource=rows; Results.SelectedItem=rows.FirstOrDefault(r => ((PresetLibraryItem)r.Tag!).Key==key) ?? rows.FirstOrDefault();
        _listing=false; ShowSelection();
    }
    private void ShowSelection()
    {
        var p=Selected;
        if (Results.SelectedItem is ListBoxItem selectedRow)
            Dispatcher.UIThread.Post(() =>
            {
                if (!_closed && ReferenceEquals(Results.SelectedItem, selectedRow))
                    Results.ScrollIntoView(Results.SelectedIndex);
            }, DispatcherPriority.Loaded);
        _name.Text=p?.Preset.Name ?? "No matching presets";
        _tags.Text=p is null ? "Try another search or filter." : string.Join(" · ",p.Tags);
        _tags.IsVisible=!string.IsNullOrEmpty(_tags.Text);
        ToolTip.SetTip(_name,_name.Text); ToolTip.SetTip(_tags,_tags.Text);
        _chainState.Text=p?.Preset.ChainEnabled switch { true => "Chain enabled",false => "Chain bypassed",null => "" };
        _stages.Children.Clear();
        _stageScroll.Offset=default;
        if(p is not null)
        {
            foreach(var (stage,index) in p.Preset.Effects.Select((s,i) => (s,i)))
            {
                var info=$"{(stage.Enabled ? "On" : "Bypassed")} · amount {stage.Amount:P0} · wet {stage.Mix:P0}";
                if (stage.MixBlend != BlendMode.Normal) info += " · " + BlendCatalog.Get(stage.MixBlend).Name;
                var name=$"{index+1:00}  {EffectCatalog.Get(stage.Kind).Name}";
                var row=Ui.Card(Ui.Columns("*,Auto",Ui.Text(name,13,bold:true),Ui.Text(info,12,StudioColors.Muted)),8);
                row.MinHeight=44;
                ToolTip.SetTip(row,$"{name} · {info}");
                _stages.Children.Add(row);
            }
            if(p.Preset.Effects.Count==0) _stages.Children.Add(Ui.Help("Empty chain · Replace clears the target effects."));
        }
        Preview.SetPreset(p?.Preset);
        RefreshTarget();
    }
    internal void RefreshTarget()
    {
        if(_closed) return;
        var p=Selected; var current=_capture(); var write=!_busy && _store.Loaded;
        ReplaceButton.IsEnabled=!_busy && current is not null && p is {Archived:false};
        AppendButton.IsEnabled=ReplaceButton.IsEnabled && current!.Effects.Count+p!.Preset.Effects.Count<=EffectCatalog.MaxPerChain;
        ToolTip.SetTip(AppendButton,$"Add after existing effects · maximum {EffectCatalog.MaxPerChain} stages · keeps target chain bypass");
        SaveCurrentButton.IsEnabled=write && current is not null;
        FavoriteButton.IsEnabled=write && p is not null; FavoriteButton.Content=p?.Favorite==true ? "★ Favorited" : "☆ Favorite";
        _edit.IsEnabled=ArchiveButton.IsEnabled=write && p is {BuiltIn:false}; ArchiveButton.Content=p?.Archived==true ? "Restore" : "Archive";
        _export.IsEnabled=!_busy && p is not null; _import.IsEnabled=write; _reload.IsEnabled=!_busy;
        _target.Text=current is null ? "Original target changed. Close and reopen the library to apply a preset."
            : $"Apply to {_targetName} · {current.Effects.Count}/{EffectCatalog.MaxPerChain} stages · Undo available";
    }
    private void Choose(bool append)
    {
        var p=Selected; var current=_capture();
        if(_busy || current is null || p is null || p.Archived || append && current.Effects.Count+p.Preset.Effects.Count>EffectCatalog.MaxPerChain) return;
        Close(new PresetChoice(PresetLibraryStore.Snapshot(p.Preset),append));
    }
    internal async Task SaveCurrent()
    {
        // Snapshot at the user's click, before the details dialog yields to MIDI/remote changes.
        if(_capture() is not { } current) return;
        var result=await new PresetDetailsWindow(PresetLibraryStore.Snapshot(current),"").ShowToolDialog<(EffectPreset Preset,string Tags)?>(this);
        if(result is not { } choice || _closed) return;
        var key=await _store.SaveCopyAsync(choice.Preset,choice.Tags,_lifetime.Token);
        Search.Text=""; Filter.SelectedIndex=(int)PresetLibraryFilter.Personal; RefreshList(key); _status.Text="Saved a personal preset. Session effects are unchanged.";
    }
    private async Task EditDetails()
    {
        if(Selected is not {BuiltIn:false} p) return;
        var result=await new PresetDetailsWindow(p.Preset,string.Join(", ",p.Tags)).ShowToolDialog<(EffectPreset Preset,string Tags)?>(this);
        if(result is not { } choice || _closed) return;
        await _store.EditDetailsAsync(p.Key,choice.Preset.Name,choice.Tags,_lifetime.Token); RefreshList(p.Key); _status.Text="Preset details updated.";
    }
    private static FilePickerFileType PresetType => new("Fluxelier effects") { Patterns=["*.vfx.json"] };
    private async Task Import()
    {
        var files=await StorageProvider.OpenFilePickerAsync(new() { Title="Import effect preset",FileTypeFilter=[PresetType] });
        if(files.FirstOrDefault()?.TryGetLocalPath() is not { } path || _closed) return;
        var preset=await EffectPresetStorage.LoadAsync(path,_lifetime.Token);
        var key=await _store.SaveCopyAsync(preset,"",_lifetime.Token);
        Search.Text=""; Filter.SelectedIndex=(int)PresetLibraryFilter.Personal; RefreshList(key); _status.Text="Imported an independent copy. The source file is unchanged.";
    }
    private async Task Export()
    {
        if(Selected is not { } p) return;
        var file=await StorageProvider.SaveFilePickerAsync(new() { Title="Export effect preset",SuggestedFileName="Preset.vfx.json",DefaultExtension="vfx.json",FileTypeChoices=[PresetType] });
        if(file?.TryGetLocalPath() is not { } path || _closed) return;
        await EffectPresetStorage.SaveAsync(path,p.Preset,_lifetime.Token); _status.Text="Exported .vfx.json · effect settings included; library tags stay local.";
    }
}
