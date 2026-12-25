using System.Net;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Fluxelier.Core;
using Fluxelier.Media;
using Fluxelier.Network;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint value);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint value);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(nint target, int x, int y, int width, int height, nint source, int sx, int sy, uint operation);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, int[] header, uint usage, out nint bits, nint section, uint offset);

    private PixelPoint? _tourPointer;
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int x, int y, uint data, nuint extra);

    private async Task RunDocsTour(Dictionary<string, object> checks, string directory)
    {
        async Task Step(string name, Func<Task> work)
        {
            try { await work(); checks[name] = true; }
            catch (Exception error) { checks[name] = error.ToString(); }
        }
        async Task Shot(Window window, string name, int settle)
        {
            if (_tourPointer is { } pointer) SetCursorPos(pointer.X, pointer.Y);
            else SetCursorPos(1919, 1079);
            window.Activate();
            SetForegroundWindow(window.TryGetPlatformHandle()!.Handle);
            await Task.Delay(settle);
            var origin = window.PointToScreen(default);
            var scale = window.RenderScaling;
            int width = (int)(window.Bounds.Width * scale), height = (int)(window.Bounds.Height * scale);
            var screen = GetDC(0);
            var memory = CreateCompatibleDC(screen);
            var bitmap = CreateDIBSection(screen, [40, width, -height, 1 | 32 << 16, 0, 0, 0, 0, 0, 0], 0, out var bits, 0, 0);
            var previous = SelectObject(memory, bitmap);
            BitBlt(memory, 0, 0, width, height, screen, origin.X, origin.Y, 0x40CC0020);
            using (var image = new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Opaque, bits, new PixelSize(width, height), new Vector(96, 96), width * 4))
                image.Save(Path.Combine(directory, "docs-" + name + ".png"), PngBitmapEncoderOptions.Default);
            SelectObject(memory, previous);
            DeleteObject(bitmap);
            DeleteDC(memory);
            ReleaseDC(0, screen);
        }
        static void Press(Window window, string label) => window.GetVisualDescendants().OfType<Button>()
            .First(button => Equals(button.Content, label)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        MixerProject Starter()
        {
            var project = DemoLibrary.CreateStarterProject(DemoLibrary.FindDirectory()!);
            project.Name = "Demo set";
            return project;
        }

        _engine.Load(Starter());
        var layers = _engine.Project.Layers;
        LayerState generators = layers[0], motion = layers[1], stills = layers[2], shaders = layers[3];
        ShowCue Cue(string name, string note, params (LayerState Layer, int Slot)[] clips) =>
            new(Guid.NewGuid(), name, note, [.. clips.Select(c => new CueClip(c.Layer.Id, c.Layer.Clips[c.Slot]!.Id))]);
        var opening = Cue("Opening", "Slow start, two layers.", (generators, 0), (shaders, 4));
        var build = Cue("Build-up", "Ribbons over the tunnel.", (generators, 4), (motion, 1), (stills, 4));
        var drop = Cue("Drop", "Switch on the first beat.", (generators, 5), (motion, 0));
        var finale = Cue("Finale", "Hold until the lights come up.", (stills, 0), (motion, 7));

        await Step("vj", async () =>
        {
            foreach (var cue in new[] { opening, build, drop, finale }) _engine.SaveCue(cue);
            _engine.SelectCue(drop.Id);
            _engine.SetClipBlend(motion.Id, motion.Clips[1]!.Id, BlendMode.Screen);
            _engine.SetClipBlend(shaders.Id, shaders.Clips[1]!.Id, BlendMode.Screen);
            _engine.Execute(new(ControlAction.LaunchClip, generators.Id, 4));
            _engine.Execute(new(ControlAction.LaunchClip, motion.Id, 1));
            _engine.Execute(new(ControlAction.LaunchClip, stills.Id, 4));
            _engine.Execute(new(ControlAction.LayerOpacity, motion.Id), .8);
            Select(motion.Id, 1, false);
            for (var i = 0; i < 200 && this.GetVisualDescendants().OfType<ClipTile>()
                .Count(tile => tile.IsVisible && tile.GetVisualDescendants().OfType<Image>().Any(image => image.Source is not null)) < 32; i++) await Task.Delay(50);
            await Shot(this, "vj", 4000);
        });
        await Step("effects", async () =>
        {
            var address = new EffectAddress(EffectScope.Clip, motion.Id, motion.Clips[1]!.Id);
            _engine.AddEffect(address, EffectKind.HueShift)!.Amount = .35;
            _engine.AddEffect(address, EffectKind.Kaleidoscope)!.Amount = .5;
            _engine.AddEffect(address, EffectKind.Bloom)!.Amount = .6;
            OpenEffectInspector(EffectScope.Clip);
            await Shot(this, "effects", 2500);
        });
        await Step("library", async () =>
        {
            OpenLibrary();
            await Shot(_libraryWindow!, "library", 2500);
            _libraryWindow!.Close();
        });
        await Step("show", async () =>
        {
            _engine.SetLayerGroup(generators.Id, _engine.Project.Show.A.Id);
            _engine.SetLayerGroup(motion.Id, _engine.Project.Show.B.Id);
            _engine.SetCrossfadeEnabled(true);
            _engine.Execute(new(ControlAction.Crossfade), .35);
            OpenShow();
            _engine.PrepareCue(drop.Id);
            await Shot(_showWindow!, "show", 3500);
            _engine.CancelCue();
            _showWindow!.Close();
            _engine.SetCrossfadeEnabled(false);
        });
        await Step("perform", async () =>
        {
            var master = new EffectAddress(EffectScope.Master);
            var bloom = _engine.AddEffect(master, EffectKind.Bloom)!;
            var zoom = _engine.AddEffect(master, EffectKind.Zoom)!;
            var macros = _engine.Project.Performance.Macros;
            _engine.ConfigureMacro(macros[0].Id, "Glow", true);
            _engine.ConfigureMacro(macros[1].Id, "Zoom", true);
            _engine.ConfigureMacro(macros[2].Id, "Ribbons", true);
            _engine.AssignDriver(new(ControlAction.EffectParameter, EffectId: bloom.Id), macros[0].Id);
            _engine.AssignDriver(new(ControlAction.EffectParameter, EffectId: zoom.Id), macros[1].Id);
            _engine.AssignDriver(new(ControlAction.LayerOpacity, motion.Id), macros[2].Id);
            _engine.Execute(new(ControlAction.MacroValue, MacroId: macros[0].Id), .7);
            _engine.Execute(new(ControlAction.MacroValue, MacroId: macros[1].Id), .4);
            _engine.Execute(new(ControlAction.MacroValue, MacroId: macros[2].Id), .85);
            OpenPerformance();
            await Shot(_performanceWindow!, "perform", 2000);
            _performanceWindow!.Close();
        });
        await Step("patch", async () =>
        {
            _engine.StopAll();
            Guid Resource(string name) => _engine.Project.Resources.Single(r => r.Name == name).Id;
            var tunnel = new PatchNode(PatchNodeKind.Input, 30, 50) { ResourceId = Resource("Neon tunnel") };
            var flower = new PatchNode(PatchNodeKind.Input, 30, 230) { ResourceId = Resource("Paper cut") };
            var hue = new PatchNode(PatchNodeKind.Effect, 270, 50) { Effect = new(EffectKind.HueShift, .3), Inputs = [new(tunnel.Id)] };
            var mirror = new PatchNode(PatchNodeKind.Effect, 270, 230) { Effect = new(EffectKind.Kaleidoscope, .5), Inputs = [new(flower.Id)] };
            var mix = new PatchNode(PatchNodeKind.Mix, 510, 120) { Inputs = [new(hue.Id), new(mirror.Id, .85)] };
            var glow = new PatchNode(PatchNodeKind.Effect, 750, 120) { Effect = new(EffectKind.Bloom, .6), Inputs = [new(mix.Id)] };
            var sink = new PatchNode(PatchNodeKind.Output, 990, 120) { Inputs = [new(glow.Id)] };
            var target = layers[4];
            var placed = _engine.InsertPatch(target.Id, 0, "Neon flower", new([tunnel, flower, hue, mirror, mix, glow, sink]));
            if (!placed.Success) throw new IOException(placed.Error);
            Select(target.Id, 0, true);
            _ = OpenPatchEditor(target.Id, 0);
            await Task.Delay(800);
            var editor = OwnedWindows.OfType<PatchEditorWindow>().Single();
            Press(editor, "Preview draft");
            await Task.Delay(1500);
            Press(editor, "Fit graph");
            await Shot(editor, "patch", 3000);
            Press(editor, "Stop");
            editor.Close();
            await Task.Delay(500);
        });
        await Step("mapping", async () =>
        {
            _engine.Execute(new(ControlAction.LaunchClip, generators.Id, 4));
            _engine.Execute(new(ControlAction.LaunchClip, motion.Id, 1));
            _engine.ApplyOutputs(_engine.Project, _engine.Project.Outputs, OutputConfiguration.ThreeScreens());
            OpenOutputMapping();
            await Task.Delay(800);
            _outputEditor!.GetVisualDescendants().OfType<ListBox>().First().SelectedIndex = 1;
            _outputEditor!.GetVisualDescendants().OfType<ComboBox>().Single(box => Avalonia.Automation.AutomationProperties.GetName(box) == "Editor preview pattern").SelectedIndex = 2;
            await Shot(_outputEditor!, "mapping", 3500);
            _outputEditor!.Close();
        });
        await Step("nodes", async () =>
        {
            var hosts = new List<(NodeServer Server, NodeSession Session)>();
            try
            {
                _engine.ApplyOutputs(_engine.Project, _engine.Project.Outputs, new());
                _engine.StopAll();
                foreach (var effect in _engine.Project.MasterEffects.ToArray()) _engine.RemoveEffect(new(EffectScope.Master), effect.Id);
                _engine.Execute(new(ControlAction.LaunchClip, motion.Id, 0));
                Select(motion.Id, 0, false);
                OpenOutput();
                _outputWindow!.WindowState = WindowState.Normal;
                StartNodeHost("Left screen", 0, IPAddress.Loopback, false);
                AllowNodeMonitor = AllowNodeDeployment = true;
                foreach (var (name, width, height, slot) in new[] { ("Middle screen", 3840, 2160, 1), ("Right screen", 1920, 1080, 0) })
                {
                    var engine = new MixerEngine();
                    engine.Load(Starter());
                    engine.SaveCue(new(Guid.NewGuid(), "Drop", "", [new(engine.Project.Layers[1].Id, engine.Project.Layers[1].Clips[slot]!.Id)]));
                    engine.LaunchColumn(slot);
                    var session = new NodeSession(engine, name, () => new(true, width, height, 60));
                    var server = new NodeServer(IPAddress.Loopback, 0, async (command, token) =>
                        await Dispatcher.UIThread.InvokeAsync(() => session.Apply(command), DispatcherPriority.Normal, token));
                    hosts.Add((server, session));
                }
                OpenNodes();
                var nodes = _nodesWindow!;
                nodes.Width = 1080;
                nodes.Height = 860;
                await Task.Delay(500);
                foreach (var server in hosts.Select(h => h.Server).Prepend(_nodeServer!))
                {
                    var box = nodes.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.PlaceholderText?.StartsWith("Paste a vmix://") == true);
                    if (box is null)
                    {
                        nodes.GetVisualDescendants().OfType<Expander>().Single(e => e.Header as string == "Find & pair a node").IsExpanded = true;
                        await Task.Delay(400);
                        box = nodes.GetVisualDescendants().OfType<TextBox>().First(t => t.PlaceholderText?.StartsWith("Paste a vmix://") == true);
                    }
                    box.Text = server.Invitation("127.0.0.1").ToString();
                    Press(nodes, "Connect");
                    await Task.Delay(1500);
                }
                var images = nodes.GetVisualDescendants().OfType<CheckBox>().First(c => c.Name == "NodeMonitorImages");
                images.IsChecked = true;
                nodes.GetVisualDescendants().OfType<ComboBox>().First(c => c.Name == "NodeMonitorQuality").SelectedIndex = 1;
                nodes.GetVisualDescendants().OfType<ComboBox>().First(c => c.Name == "NodeCueChoice").SelectedIndex = 2;
                await Shot(nodes, "nodes-top", 9000);
                var disconnect = nodes.GetVisualDescendants().OfType<Button>().First(b => Equals(b.Content, "Disconnect"));
                disconnect.BringIntoView();
                var scroll = disconnect.GetVisualAncestors().OfType<ScrollViewer>().First();
                scroll.Offset = new Vector(0, scroll.Offset.Y + 600);
                await Shot(nodes, "nodes-cards", 1500);
                nodes.GetVisualDescendants().OfType<TabControl>().Single().SelectedIndex = 1;
                await Shot(nodes, "nodes-host", 2500);
                _nodesWindow!.Close();
                await StopNodeHost();
                _outputWindow?.Close();
            }
            finally
            {
                foreach (var (server, session) in hosts) { await server.DisposeAsync(); session.Dispose(); }
            }
        });
        await Step("presentation", async () =>
        {
            var fixture = new MixerEngine();
            fixture.Project.Name = "Bar and foyer screens";
            var names = new[] { "Drinks menu", "Schedule", "Promotions" };
            for (var row = 0; row < names.Length; row++)
            {
                var layer = fixture.Project.Layers[row];
                layer.Name = names[row];
                var files = Directory.GetFiles(Environment.GetEnvironmentVariable("DOCS_SLIDES")!, (row + 1) + "-*.png").Order().ToArray();
                for (var slot = 0; slot < files.Length; slot++)
                {
                    var label = Path.GetFileNameWithoutExtension(files[slot])[2..].Replace('-', ' ');
                    fixture.SetClip(layer.Id, slot, MediaImport.FromFile(files[slot]) with { Name = char.ToUpperInvariant(label[0]) + label[1..] });
                }
            }
            var demos = DemoLibrary.FindDirectory()!;
            fixture.SetClip(fixture.Project.Layers[2].Id, 2, MediaImport.FromFile(Directory.GetFiles(demos, "*ribbons*.mp4", SearchOption.AllDirectories).First()) with { Name = "Trailer" });
            fixture.SetProjectMode(SetMode.Presentation);
            _engine.Load(fixture.Project);
            _inspector.SelectedIndex = 3;
            var feeds = _engine.Project.Layers;
            _engine.SetPlaylistDefaults(feeds[0].Id, new(12, PlaylistTransition.Dissolve, 1));
            _engine.SetPlaylistDefaults(feeds[1].Id, new(20, PlaylistTransition.Wipe, 1));
            _engine.SetPlaylistDefaults(feeds[2].Id, new(8, PlaylistTransition.Push, .75));
            Select(feeds[0].Id, 1, false);
            for (var row = 0; row < 3; row++) _engine.StartPlaylist(feeds[row].Id);
            await Shot(this, "presentation", 4000);
            OpenPlaylists(feeds[0].Clips[1]!.Id);
            await Shot(_playlistsWindow!, "playlists", 2000);
            _playlistsWindow!.Close();
        });
        await Review(checks, Step, Shot, Starter);
    }

    private async Task Review(Dictionary<string, object> checks, Func<string, Func<Task>, Task> step, Func<Window, string, int, Task> shot, Func<MixerProject> starter)
    {
        var life = (Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
        async Task Pop(string name, Action open, int settle = 1500) => await step("r-" + name, async () =>
        {
            var before = life.Windows.ToArray();
            open();
            await Task.Delay(1200);
            var opened = life.Windows.Except(before).ToArray();
            if (opened.Length == 0) throw new InvalidOperationException("No window opened. " + _status.Text);
            foreach (var window in opened) await shot(window, "r-" + name, settle);
            foreach (var window in opened) window.Close();
            await Task.Delay(500);
        });
        _engine.Load(starter());
        var layers = _engine.Project.Layers;
        _engine.Execute(new(ControlAction.LaunchClip, layers[1].Id, 1));
        Select(layers[1].Id, 1, false);
        _inspector.SelectedIndex = 0;
        await Task.Delay(1500);
        for (var tab = 0; tab < 4; tab++) { _inspector.SelectedIndex = tab; await step("r-tab" + tab, () => shot(this, "r-tab" + tab, 1500)); }
        _inspector.SelectedIndex = 0;
        await step("r-clip-scrolled", async () =>
        {
            var scroll = _inspector.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.IsEffectivelyVisible && s.Extent.Height > s.Viewport.Height);
            scroll.Offset = new Vector(0, 500);
            await shot(this, "r-clip-scrolled", 600);
        });
        await step("r-menu-program", async () =>
        {
            var button = this.GetVisualDescendants().OfType<Button>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Program actions");
            button.Flyout!.ShowAt(button);
            await shot(this, "r-menu-program", 700);
            button.Flyout.Hide();
        });
        RememberSet(Path.Combine(Path.GetTempPath(), "Friday_club night.mix.json"));
        RememberSet(Path.Combine(Path.GetTempPath(), "Festival main stage 2026.mix.json"));
        await step("r-menu-open", async () =>
        {
            var button = this.GetVisualDescendants().OfType<Button>().First(b => b.Content is "Open ▾");
            button.Flyout!.ShowAt(button);
            await shot(this, "r-menu-open", 700);
            button.Flyout.Hide();
        });
        await Pop("shortcuts", OpenShortcuts);
        await step("r-recording", async () =>
        {
            _settings.RecordingFolder = Path.GetTempPath();
            await StartRecording();
            await Task.Delay(3000);
            RefreshRecording();
            await shot(this, "r-recording", 200);
            await StopRecording();
        });
        foreach (var label in new[] { "Save ▾", "Import link…", "Live inputs…" })
            await step("r-menu-" + label, async () =>
            {
                var button = this.GetVisualDescendants().OfType<Button>().First(b => Equals(b.Content, label));
                button.Flyout!.ShowAt(button);
                await shot(this, "r-menu-" + (label[0] == 'S' ? "save" : label[0] == 'I' ? "link" : "live"), 700);
                button.Flyout.Hide();
            });
        await step("r-tile-menu", async () =>
        {
            var tile = this.GetVisualDescendants().OfType<ClipTile>().First(t => t.IsEffectivelyVisible);
            _tourPointer = tile.PointToScreen(new Point(tile.Bounds.Width / 2, tile.Bounds.Height / 2));
            await shot(this, "r-tile-hover", 700);
            mouse_event(0x0008, 0, 0, 0, 0);
            await Task.Delay(60);
            mouse_event(0x0010, 0, 0, 0, 0);
            await shot(this, "r-tile-menu", 900);
            checks["r-tile-popups"] = OpenedPopups.Count + " · selected " + _selectedLayer + "/" + _selectedSlot + " · " + (layers[0].Id == _selectedLayer);
            foreach (var popup in OpenedPopups.ToArray()) popup.IsOpen = false;
            _tourPointer = null;
        });
        await Pop("looper", OpenBeatLooper);
        await Pop("playback", () => _ = EditClipPlayback(), 2500);
        await Pop("poster", () => _ = EditClipPoster(), 2500);
        await Pop("cuepoints", () => _ = OpenClipCuePoints());
        await Pop("framing", () => _ = EditClipFraming(), 2500);
        await Pop("keyframes", () => _ = EditClipKeyframes());
        await Pop("camera", () => _ = EditCameraMove(), 2500);
        await Pop("title", () => _ = EditTitleGraphic());
        await Pop("audition", () => _ = OpenAudition(null), 2500);
        await Pop("midi", () => OpenMidiMappings());
        await Pop("osc", OpenOscControl);
        await Pop("live-input", () => _ = AddLiveInput(), 2500);
        await Pop("system", () => _ = OpenSystemInfo());
        await Pop("showcheck", OpenShowCheck, 4000);
        await Pop("recovery", () => _ = OpenRecovery());
        await Pop("scopes", OpenProgramScopes, 2500);
        await Pop("spout", OpenSpoutIo);
        await Pop("virtualcamera", OpenVirtualCamera);
        await Pop("shadertoy", () => _ = OpenShadertoyImport());
        await Pop("youtube", () => _ = OpenYoutubeImport());
        await Pop("groups", () => _ = OpenMatrixGroups());
        await Pop("presets", () => _ = BrowseEffectPresets(new EffectAddress(EffectScope.Clip, layers[1].Id, layers[1].Clips[1]!.Id)), 3000);
        await Pop("palettes", () => _ = OpenRetroPalettes());
        await Pop("rename", () => _ = RenameSelection(false));
        await Pop("unsaved", () => _ = ConfirmClose());
        await step("r-small", async () =>
        {
            WindowState = WindowState.Normal;
            Width = 1100; Height = 720;
            await Task.Delay(800);
            await shot(this, "r-small", 1200);
        });
    }
}
