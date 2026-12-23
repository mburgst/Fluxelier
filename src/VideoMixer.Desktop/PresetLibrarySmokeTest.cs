using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyPresetLibrary(Dictionary<string,object> checks,string directory)
    {
        void Check(bool ok,string name,string? detail=null) { if(!ok) throw new IOException($"Preset library test: {name}. {detail}"); checks[name]=true; }
        async Task Wait(Func<bool> ready)
        { for(var i=0;i<250&&!ready();i++) await Task.Delay(20); if(!ready()) throw new IOException("Preset library timed out."); }
        void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Button FindButton(Window window,string text) => window.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string==text);
        ScrollViewer StageScroll(PresetLibraryWindow window) => window.GetVisualDescendants().OfType<ScrollViewer>()
            .Single(scroll => AutomationProperties.GetName(scroll)=="Preset effect order");
        ComboBox DemoSource(PresetLibraryWindow window) => window.GetVisualDescendants().OfType<ComboBox>()
            .Single(combo => AutomationProperties.GetName(combo)=="Demo source");
        Control[] PinnedActions(PresetLibraryWindow window) => [ window.SaveCurrentButton,window.FavoriteButton,window.ArchiveButton,
            FindButton(window,"Edit details…"),FindButton(window,"Export…"),FindButton(window,"Import…"),FindButton(window,"Reload"),
            FindButton(window,"Close"),window.AppendButton,window.ReplaceButton,DemoSource(window) ];
        async Task Capture(Window window,string file)
        {
            await Task.Delay(80);
            using var image=new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width,(int)window.Bounds.Height),new Vector(96,96));
            image.Render(window); image.Save(Path.Combine(directory,file),PngBitmapEncoderOptions.Default);
        }
        var path=Path.Combine(directory,"preset-library-"+Guid.NewGuid().ToString("N"),"library.json");
        var store=new PresetLibraryStore(path); await store.LoadAsync();
        var fixture=new MixerEngine(); var layer=fixture.Project.Layers[0];
        fixture.SetClip(layer.Id,0,new() { Kind=SourceKind.Video,Name="Library · paused live fixture",Source=Path.Combine(directory,"clip-ranges.mkv"),Playback=new(1,2) });
        _engine.Load(fixture.Project); layer=_engine.Project.Layers[0]; Select(layer.Id,0,true);
        await Wait(() => (_media.FrameFor(layer.Id)?.Version ?? 0)>0); _engine.Execute(new(ControlAction.PauseLayer,layer.Id)); await Task.Delay(80);
        var frame=_media.FrameFor(layer.Id)!; var version=frame.Version; var revision=layer.PlaybackRevision; var clip=layer.ActiveClip!;
        var address=new EffectAddress(EffectScope.Clip,layer.Id,clip.Id);
        var original=_engine.AddEffect(address,EffectKind.Invert)!; _engine.SetChainEnabled(address,false);
        _engine.ClearHistory(); _dirty=false;
        var live=await _preview.ProbeAsync(); var output=await _outputSurface!.ProbeAsync();
        var edit=BrowseEffectPresets(address,store); var dialog=OwnedWindows.OfType<PresetLibraryWindow>().Single(); await dialog.Ready;
        await BrowseEffectPresets(address,store); Check(OwnedWindows.OfType<PresetLibraryWindow>().Count()==1,"Preset browser has one owner at a time");
        Check(!File.Exists(path) && dialog.Results.ItemCount==EffectPresetCatalog.All.Count,"Opening browser does not write the library");
        dialog.Search.Text="no such preset"; await Wait(() => dialog.Results.ItemCount==0); Check(!dialog.ReplaceButton.IsEnabled,"Empty preset search disables apply");
        dialog.Search.Text="soft bloom"; await Wait(() => dialog.Selected?.Preset.Name=="Soft glow"); Check(dialog.Results.ItemCount==1,"Browser searches combined tags and effect names");
        await dialog.Preview.After.ProbeAsync();
        Check(dialog.Preview.After.LastEffectPasses==4 && dialog.Preview.Before.LastEffectPasses==0 && dialog.Preview.After.ReducedEffectBufferSize.Width>0,
            "Isolated preset preview executes the real multipass Bloom renderer");
        dialog.Search.Text="mono ink"; await Wait(() => dialog.Selected?.Preset.Name=="Mono ink"); await dialog.Preview.After.ProbeAsync();
        Check(dialog.Preview.After.LastEffectPasses==3 && dialog.Preview.After.ReducedEffectBufferSize.Width==0,"Changing demo preset releases inactive Bloom targets");
        var before=await dialog.Preview.Before.ProbeAsync(); var after=await dialog.Preview.After.ProbeAsync();
        Check(Math.Abs(after.Red-after.Green)<.05 && Math.Abs(after.Green-after.Blue)<.05 && Math.Abs(before.Red-before.Blue)>.1,
            "Before and after previews produce original color and monochrome pixels");
        Check(dialog.Preview.Before.RenderError is null && dialog.Preview.After.RenderError is null,"Both isolated preview contexts render without error");
        dialog.Search.Text="photo"; await Wait(() => dialog.Results.ItemCount==3);
        Check(dialog.Results.Items.Cast<ListBoxItem>().Select(row => ((PresetLibraryItem)row.Tag!).Preset.Name)
            .SequenceEqual(new[] { "Bleach Bypass", "Golden Hour", "Matte Editorial" }),"The photo tag finds all three photo presets");
        dialog.Search.Text="lens"; await Wait(() => dialog.Results.ItemCount==2);
        Check(dialog.Results.Items.Cast<ListBoxItem>().Select(row => ((PresetLibraryItem)row.Tag!).Preset.Name)
            .SequenceEqual(new[] { "Anamorphic Streaks", "Vintage Glass" }),"The lens tag finds both lens looks");
        dialog.Search.Text="mono ink"; await Wait(() => dialog.Selected?.Preset.Name=="Mono ink");
        Click(dialog.FavoriteButton); await Wait(() => !dialog.Busy);
        dialog.Filter.SelectedIndex=(int)PresetLibraryFilter.Favorites; Check(dialog.Results.ItemCount==1 && dialog.Selected!.Favorite,"Favorite button persists and filters included presets");
        dialog.Search.Text=""; dialog.Filter.SelectedIndex=0; await Capture(dialog,"preset-library.png");
        dialog.Width=1100; dialog.Height=720;
        var stageScroll=StageScroll(dialog); var stageViewport=InspectorViewport(stageScroll); var rows=(StackPanel)stageScroll.Content!;
        var pinned=PinnedActions(dialog);
        await Capture(dialog,"preset-library-1100.png");
        Check(dialog.Bounds is { Width:1100,Height:720 } && dialog.Results.ItemCount==EffectPresetCatalog.All.Count &&
            rows.Children.Count==3 && rows.Children.All(row => FitsIn(row,stageViewport)) &&
            pinned.All(control => control.Bounds.Height>=40 && FitsIn(control,dialog)) && dialog.ReplaceButton.Bounds.Height>=44 &&
            FitsIn(dialog.Preview.Before,dialog) && FitsIn(dialog.Preview.After,dialog),
            "At 1100 by 720 a full preset list, both previews, three effect rows and the library actions share the window");
        dialog.Width=860; dialog.Height=620; await Capture(dialog,"preset-library-compact.png");
        var footer=dialog.ReplaceButton.TranslatePoint(new Point(0,dialog.ReplaceButton.Bounds.Height),dialog)!.Value;
        Check(footer.Y<=dialog.Bounds.Height-20 && dialog.ReplaceButton.Bounds.Height>=40,"Compact preset browser keeps touch-sized footer visible");
        Check(Math.Abs(dialog.AppendButton.TranslatePoint(default,dialog)!.Value.Y-dialog.ReplaceButton.TranslatePoint(default,dialog)!.Value.Y)<1,
            "Preset apply buttons align on the same baseline");
        Check(!stageScroll.AllowAutoHide && pinned.All(control => FitsIn(control,dialog)) && FitsIn(rows.Children[0],stageViewport),
            "At 860 by 620 the stage list reserves scrollbar space and leaves all library actions visible");
        Check(!_dirty && _engine.UndoCount==0 && (await _preview.ProbeAsync()).Fingerprint==live.Fingerprint && (await _outputSurface.ProbeAsync()).Fingerprint==output.Fingerprint,
            "Browsing and favorites leave the live output and session untouched");
        Check(layer.Paused && layer.PlaybackRevision==revision && frame.Version==version && ReferenceEquals(frame,_media.FrameFor(layer.Id)),
            "Preset previews preserve live decoder identity and paused frame");
        Click(dialog.SaveCurrentButton); var details=dialog.OwnedWindows.OfType<PresetDetailsWindow>().Single();
        details.NameInput.Text="My inverted look"; details.TagsInput.Text="stage, night";
        // Change live values while a metadata draft is open: saving retains the snapshot taken on click.
        _engine.Execute(new(ControlAction.EffectAmount,EffectId:original.Id),.25);
        Click(details.SaveButton); await Wait(() => !dialog.Busy);
        var saved=dialog.Selected!;
        Check(!saved.BuiltIn && saved.Preset.Name=="My inverted look" && saved.Preset.Effects[0].Amount==1 && !saved.Preset.ChainEnabled,
            "Save current captures independent settings before its metadata dialog");
        _dirty=false; var history=_engine.UndoCount;
        Click(FindButton(dialog,"Edit details…")); details=dialog.OwnedWindows.OfType<PresetDetailsWindow>().Single();
        details.NameInput.Text="Evening look"; details.TagsInput.Text="warm, show"; Click(details.SaveButton); await Wait(() => !dialog.Busy);
        dialog.Search.Text="show"; await Task.Delay(30); Check(dialog.Results.ItemCount==1 && dialog.Selected!.Preset.Name=="Evening look","Personal preset metadata is editable and searchable");
        Click(dialog.ArchiveButton); await Wait(() => !dialog.Busy); Check(dialog.Results.ItemCount==0,"Archiving hides presets without deleting them");
        dialog.Filter.SelectedIndex=(int)PresetLibraryFilter.Archived;
        Check(dialog.Results.ItemCount==1 && !dialog.ReplaceButton.IsEnabled,"Archived presets can be inspected but not accidentally applied");
        Click(dialog.ArchiveButton); await Wait(() => !dialog.Busy); dialog.Filter.SelectedIndex=(int)PresetLibraryFilter.Personal;
        Check(dialog.Results.ItemCount==1 && !_dirty && _engine.UndoCount==history,"Restore and metadata edits do not dirty session or add undo steps");
        dialog.Search.Text=""; dialog.Filter.SelectedIndex=0; dialog.Search.Text="neon halo"; await Wait(() => dialog.Selected?.Preset.Name=="Neon halo");
        _engine.ClearHistory(); _engine.Execute(new(ControlAction.LayerOpacity,layer.Id),.6);
        Click(dialog.ReplaceButton); await edit;
        Check(_engine.UndoCount==1 && clip.Effects.Count==3 && clip.Effects.All(e => e.Id!=original.Id) && clip.EffectsEnabled,"Library Replace creates independent effects in one undo step");
        _engine.Undo(); Check(clip.Effects.Count==1 && ReferenceEquals(clip.Effects[0],original) && !clip.EffectsEnabled && layer.Opacity==.6 && layer.Paused && ReferenceEquals(frame,_media.FrameFor(layer.Id)),
            "Preset undo restores exact effects and bypass without rolling back live controls or decoder");
        Check(dialog.Preview.After.ReducedEffectBufferSize.Width==0,"Closing preset preview releases its GL targets");

        edit=BrowseEffectPresets(address,new(path)); dialog=OwnedWindows.OfType<PresetLibraryWindow>().Single(); await dialog.Ready;
        dialog.Filter.SelectedIndex=(int)PresetLibraryFilter.Personal; Check(dialog.Results.ItemCount==1,"Personal preset survives closing and reopening library");
        dialog.Filter.SelectedIndex=0; dialog.Search.Text="print dots"; await Wait(() => dialog.Selected?.Preset.Name=="Print dots");
        _engine.ClearHistory(); Click(dialog.AppendButton); await edit;
        Check(_engine.UndoCount==1 && clip.Effects.Count==3 && ReferenceEquals(clip.Effects[0],original) && !clip.EffectsEnabled,"Library Append preserves existing stage identity and bypass");
        for(var i=clip.Effects.Count;i<EffectCatalog.MaxPerChain;i++) _engine.AddEffect(address,EffectKind.Invert);
        edit=BrowseEffectPresets(address,new(path)); dialog=OwnedWindows.OfType<PresetLibraryWindow>().Single(); await dialog.Ready;
        Check(!dialog.AppendButton.IsEnabled && dialog.ReplaceButton.IsEnabled,"Full chain disables Append while keeping Replace available");
        history=_engine.UndoCount; Click(dialog.AppendButton); Check(_engine.UndoCount==history && dialog.IsVisible,"Capacity guard rejects even an injected Append click atomically");
        _engine.Load(ProjectStorage.CreateSnapshot(_engine.Project));
        Check(!dialog.ReplaceButton.IsEnabled && !dialog.SaveCurrentButton.IsEnabled,"Loading another project with same IDs invalidates preset target");
        Click(dialog.ReplaceButton); Check(_engine.UndoCount==0 && dialog.IsVisible,"Stale browser cannot apply to another project with matching IDs");
        dialog.Close(); await edit;

        var layoutPath=Path.Combine(directory,"preset-layout-"+Guid.NewGuid().ToString("N"),"library.json");
        var layoutStore=new PresetLibraryStore(layoutPath); await layoutStore.LoadAsync();
        var longName="Z — "+new string('M',124);
        var chain=Enumerable.Range(0,EffectCatalog.MaxPerChain).Select(index => new EffectPresetStage(EffectKind.Invert,(index+1)/16d)).ToArray();
        var longKey=await layoutStore.SaveCopyAsync(new EffectPreset(longName,chain,ChainEnabled:false),
            string.Join(", ",Enumerable.Range(1,8).Select(index => $"Long tag {index} for a stage show")));
        edit=BrowseEffectPresets(address,layoutStore); dialog=OwnedWindows.OfType<PresetLibraryWindow>().Single(); await dialog.Ready;
        dialog.Width=1100; dialog.Height=720;
        await Task.Delay(80);
        var selectedRow=dialog.Results.Items.Cast<ListBoxItem>().Single(row => ((PresetLibraryItem)row.Tag!).Key==longKey);
        dialog.Results.SelectedItem=selectedRow;
        stageScroll=StageScroll(dialog); stageViewport=InspectorViewport(stageScroll); rows=(StackPanel)stageScroll.Content!;
        await Task.Delay(80);
        var resultScroll=dialog.Results.GetVisualDescendants().OfType<ScrollViewer>().First();
        var resultViewport=InspectorViewport(resultScroll);
        Check(rows.Children.Count==EffectCatalog.MaxPerChain && !FitsIn(rows.Children[^1],stageViewport) &&
            FitsIn(selectedRow,resultViewport) && dialog.ArchiveButton.IsEnabled && dialog.ReplaceButton.IsEnabled,
            "Selecting the last preset reveals its row, and a 16-stage personal chain has a separate scrollable list",
            $"Stages {rows.Children.Count}, stage offset {stageScroll.Offset}, result offset {resultScroll.Offset}, " +
            $"selected row {selectedRow.TranslatePoint(default,resultViewport)}, archive {dialog.ArchiveButton.IsEnabled}, replace {dialog.ReplaceButton.IsEnabled}");
        pinned=PinnedActions(dialog);
        var actionPositions=pinned.Select(control => control.TranslatePoint(default,dialog)).ToArray();
        Check(stageScroll.Focus(NavigationMethod.Tab),"The preset effect order takes keyboard focus");
        stageScroll.RaiseEvent(new KeyEventArgs { RoutedEvent=InputElement.KeyDownEvent,Key=Key.End });
        await Task.Delay(80);
        Check(stageScroll.Offset.Y>0 && FitsIn(rows.Children[^1],stageViewport) &&
            pinned.All(control => FitsIn(control,dialog)) && actionPositions.SequenceEqual(pinned.Select(control => control.TranslatePoint(default,dialog))),
            "Reaching the last preset effect leaves demo selection, preset management and apply actions in place",
            $"Stage offset {stageScroll.Offset}, last effect {rows.Children[^1].TranslatePoint(default,stageViewport)}");
        await Capture(dialog,"preset-library-order-1100.png");
        dialog.Search.Text="neon halo";
        await Wait(() => dialog.Selected?.Preset.Name=="Neon halo"); await Task.Delay(80);
        Check(stageScroll.Offset.Y==0 && rows.Children.Count==3 && rows.Children.All(row => FitsIn(row,stageViewport)),
            "Selecting another preset brings its first effects back into view");
        dialog.Close(); await edit;
        checks["Preset library screenshot"]="preset-library.png"; checks["Compact preset library screenshot"]="preset-library-compact.png";
        checks["Preset library at 1100 by 720 screenshot"]="preset-library-1100.png";
        checks["Preset effect order at 1100 by 720 screenshot"]="preset-library-order-1100.png";
    }
}
