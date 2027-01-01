using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private const double TopBarHeight = 56;
    // Below this width the top bar gives up the labels of its switches and the icons of its windows.
    private const double WideTopBar = 1330;
    private Button _openOutput = null!;

    /// <summary>From left to right: the set, what goes into it, the windows of a show, switches and the output.</summary>
    private Border BuildTopBar()
    {
        _undoButton = Ui.BarButton("Undo", IconKind.Undo, () => RestoreEdit(false), IconRoom.IconOnly);
        _redoButton = Ui.BarButton("Redo", IconKind.Redo, () => RestoreEdit(true), IconRoom.IconOnly);
        var add = EditOnly(Ui.BarMenu("Add ▾", IconKind.Add, BuildAddMenu(), tip: "Add media, inputs, generators and text to the selected slot"));
        var library = Ui.BarButton("Media", IconKind.Library, () => ShowInspector(MediaTab), tip: "Folders, generators and the sources of this set, ready to drag into the matrix");
        var set = Bar(_undoButton, _redoButton, Ui.Separator(), EditOnly(OpenMenuButton()), SaveMenuButton(), Ui.Separator(), add, library);

        _showOrPlaylists = Ui.BarButton("Show", IconKind.Show, OpenShowOrPlaylists, IconRoom.DropsIcon, "Cues, A/B mixing and layer fades");
        var perform = Ui.BarButton("Perform", IconKind.Sliders, () => OpenPerformance(), IconRoom.DropsIcon, "Macros, modulation, looks and gestures");
        _nodesButton = Ui.BarButton("Nodes", IconKind.Nodes, OpenNodes, IconRoom.DropsIcon, "Other computers of the show");
        Ui.BarToggle(_performanceLock, IconKind.Lock, IconRoom.DropsLabel);
        Ui.BarToggle(_boothButton, IconKind.Moon, IconRoom.DropsLabel);
        _openOutput = Ui.WithIcon(Ui.Button("Open output", () =>
        {
            if (IsPresentationSet) ShowPlaylistOutput(_engine.AssignedPlaylistFeed ?? _selectedLayer);
            else OpenOutput();
        }, "primary"), IconKind.Monitor);
        _openOutput.MinHeight = 40;
        var outputMenu = BuildOutputMenu();
        outputMenu.MinHeight = 40;
        var output = Bar(_openOutput, outputMenu);
        output.Spacing = 3;
        output.Margin = new Thickness(6, 0, 0, 0);
        var live = Bar(_showOrPlaylists, perform, _nodesButton, Ui.Separator(), _performanceLock, _boothButton, output);

        var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), ColumnSpacing = 10, Margin = new Thickness(20, 0) };
        var name = BuildAppMenu();
        Ui.Place(bar, name, 0);
        Ui.Place(bar, set, 1);
        Ui.Place(bar, live, 3);
        bar.SizeChanged += (_, args) =>
        {
            var narrow = args.NewSize.Width < WideTopBar;
            bar.SetValue(IconLabel.NarrowProperty, narrow);
            name.MaxWidth = narrow ? 112 : double.PositiveInfinity;
        };
        return new Border
        {
            Child = bar, Background = Ui.Brush(StudioColors.Surface), BorderBrush = Ui.Brush(StudioColors.Border), BorderThickness = new Thickness(0, 0, 0, 1)
        };
    }

    private static StackPanel Bar(params Control[] controls)
    {
        var row = Ui.Row(controls);
        row.Spacing = 2;
        return row;
    }

    /// <summary>Everything that can fill a slot. The bar and every empty slot open the same list.</summary>
    private MenuFlyout BuildAddMenu()
    {
        var menu = new MenuFlyout();
        void Fill()
        {
            menu.Items.Clear();
            AddSources(menu.Items);
        }
        Fill();
        menu.Opening += (_, _) => Fill();
        return menu;
    }

    private void AddSources(ItemCollection items)
    {
        void Add(string label, Action run, string? tip = null, Avalonia.Input.KeyGesture? keys = null)
        {
            var item = Ui.MenuAction(label, run);
            item.InputGesture = keys;
            if (tip is not null) ToolTip.SetTip(item, tip);
            items.Add(item);
        }
        if (_browser?.Selection is { Count: > 0 } chosen && _inspector.IsVisible && _inspector.SelectedIndex == MediaTab)
        {
            Add(chosen.Count == 1 ? $"“{chosen[0].Name}”" : $"{chosen.Count} selected sources", () => _ = AddFromBrowser(chosen), "Selected in the Media tab");
            items.Add(new Separator());
        }
        Add("Media files…", () => _ = ImportMedia(), "Videos, images, GIFs, APNGs and shaders", new(Avalonia.Input.Key.I, Avalonia.Input.KeyModifiers.Control));
        Add("From this set…", () => OpenBrowser(MediaPanel.Place.Set), "The sources that this set already has");
        Add("From YouTube…", () => _ = OpenYoutubeImport());
        Add("From Shadertoy…", () => _ = OpenShadertoyImport());
        if (!IsPresentationSet) Add("ISF or GLSL shader…", () => _ = ImportIsf(), "ISF and GLSL main() keep controls in the set. A mainImage clip stays linked to its file.");
        items.Add(new Separator());
        Add("Camera or video input…", () => _ = AddLiveInput(), "USB cameras, HDMI grabbers and virtual cameras");
        Add("Spout input…", OpenSpoutIo, "The picture of another program on this computer");
        items.Add(new Separator());
        if (!IsPresentationSet)
        {
            var generators = new MenuItem { Header = "Generator" };
            generators.Items.Add(Ui.MenuAction("Browse generators…", () => OpenBrowser(MediaPanel.Place.Generators)));
            generators.Items.Add(Ui.MenuAction("Open generator look…", () => _ = OpenVisualLook()));
            generators.Items.Add(new Separator());
            foreach (var alpha in new[] { false, true })
            {
                var group = new MenuItem { Header = alpha ? "Overlays" : "Backgrounds" };
                foreach (var name in GeneratorBrowser.Visuals.Where(name => GeneratorBrowser.IsOverlay(name) == alpha))
                    group.Items.Add(Ui.MenuAction(name, () => AddGenerator(name)));
                generators.Items.Add(group);
            }
            generators.Items.Add(Ui.MenuAction(GeneratorCatalog.Color, () => AddGenerator(GeneratorCatalog.Color)));
            items.Add(generators);
            var text = new MenuItem { Header = "Text" };
            foreach (var name in GeneratorCatalog.Names.Where(GeneratorCatalog.IsTitle)) text.Items.Add(Ui.MenuAction(name, () => AddGenerator(name)));
            items.Add(text);
            Add("Blank clip", AddBlankClip, "Launch a transparent clip to reveal the layers below. Uses the layer transition.");
            Add("Adjustment clip", () => AddAdjustmentClip(), "Its effects change everything below its layer.");
            Add("Node patch…", () => _ = OpenPatchEditor(_selectedLayer, FreeSlot()));
            items.Add(new Separator());
        }
        Add("Missing demo media", () => _ = ImportDemoMedia(), "Inserts the demo sources that are not in the matrix.");
    }

    private void AddBlankClip()
    {
        if (IsPresentationSet || !AddClip(GeneratorClip(GeneratorCatalog.Blank))) return;
        SetStatus("Blank clip added · launch it to reveal the layers below using this layer's transition");
    }

    /// <summary>The selected slot, or the next empty one of its layer.</summary>
    /// <param name="count">How many empty ones have to follow each other.</param>
    private int FreeSlot(int count = 1)
    {
        var clips = _engine.Find(_selectedLayer)!.Clips;
        for (var slot = _selectedSlot; slot < clips.Count;)
        {
            var next = clips.FindIndex(slot, clip => clip is not null);
            if (next < 0 || next - slot >= count) return slot;
            slot = next + 1;
        }
        return clips.Count;
    }

    /// <summary>Puts a clip into the next free slot without moving or starting others.</summary>
    private bool AddClip(ClipDefinition clip)
    {
        if (!CanEdit()) return false;
        var slot = FreeSlot();
        var result = _engine.InsertClips(_selectedLayer, slot, [clip]);
        if (!result.Success) { SetStatus(result.Error!); return false; }
        SelectPlaced(_selectedLayer, slot, result.ClipIds);
        return true;
    }
}
