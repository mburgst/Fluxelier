using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyDemoStartup(Dictionary<string,object> checks,string directory)
    {
        void Check(bool ok,string name) { if (!ok) throw new IOException("Demo startup test failed: "+name); checks[name] = true; }
        var clips = _engine.Project.Layers.SelectMany(l => l.Clips).OfType<ClipDefinition>().ToArray();
        Check(clips.Length == 32 && clips.Select(c => c.ResourceId).Distinct().Count() == 32 && clips.Select(c => c.Name).Distinct().Count() == 32,
            "Actual app startup has thirty-two unique named demo sources");
        Check(_engine.Project.Layers.Take(4).All(l => l.Clips.OfType<ClipDefinition>().Count() == 8) &&
            _engine.Project.Layers.Skip(4).All(l => l.Clips.All(c => c is null)),"Starter categories occupy four explicit rows without repeats");
        Check(_engine.Project.Layers.Count(l => l.ActiveClip is not null) == 1 && _engine.Project.Layers[0].ActiveClip?.Kind == SourceKind.Generator,
            "Starter set runs only its first generator");
        bool AllStarterPostersShown() => this.GetVisualDescendants().OfType<ClipTile>()
            .Count(tile => tile.IsVisible && tile.GetVisualDescendants().OfType<Image>().Any(image => image.Source is not null)) == clips.Length;
        for (var i = 0; i < 250 && !AllStarterPostersShown(); i++) await Task.Delay(40);
        Check(AllStarterPostersShown(),"All starter tiles show source previews");
        using (var bitmap = new RenderTargetBitmap(new PixelSize((int)Bounds.Width,(int)Bounds.Height),new Vector(96,96)))
        { bitmap.Render(this); bitmap.Save(Path.Combine(directory,"demo-startup.png"),PngBitmapEncoderOptions.Default); }
        checks["Unique starter screenshot"] = "demo-startup.png";
        _inspector.SelectedIndex = SetTab; await Task.Delay(40);
        void InsertDemos()
        {
            var menu = BuildAddMenu();
            menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Missing demo media")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }
        var ids = clips.Select(c => c.Id).ToArray(); var selection = _selection.Ids.ToArray(); var history = _engine.UndoCount; var dirty = _dirty;
        InsertDemos();
        Check(_status.Text!.Contains("no duplicates") && _engine.UndoCount == history && _dirty == dirty && selection.SequenceEqual(_selection.Ids) &&
            ids.SequenceEqual(_engine.Project.Layers.SelectMany(l => l.Clips).OfType<ClipDefinition>().Select(c => c.Id)),
            "Repeated demo button leaves grid selection history and dirty state unchanged");
        var removed = _engine.Project.Layers[1].Clips[0]!; _engine.DeleteClips(_engine.Project.Layers[1].Id,[removed.Id]);
        var target = _engine.Project.Layers[6]; _selectedLayer = target.Id; _selectedSlot = 0; Refresh();
        var playing = _engine.Project.Layers[0]; var active = playing.ActiveClip; var revision = playing.PlaybackRevision;
        InsertDemos();
        Check(target.Clips[0]?.ResourceId == removed.ResourceId && target.Clips.OfType<ClipDefinition>().Count() == 1 &&
            target.ActiveClip is null && ReferenceEquals(active,playing.ActiveClip) && revision == playing.PlaybackRevision,
            "Demo button restores only the missing source in the selected layer without launching");
        var restored = target.Clips[0]; RestoreEdit(false); Check(target.Clips[0] is null,"Demo insertion undo removes only the newly added placement");
        RestoreEdit(true); Check(ReferenceEquals(restored,target.Clips[0]),"Demo insertion redo preserves the new placement identity");
        await VerifyCompactSetInspector(checks, directory);
        _engine.Load(DemoLibrary.CreateStarterProject(DemoLibrary.FindDirectory()!)); _selectedLayer = _engine.Project.Layers[0].Id; _selectedSlot = 0;
        _inspector.SelectedIndex = 0; Refresh();
    }
}
