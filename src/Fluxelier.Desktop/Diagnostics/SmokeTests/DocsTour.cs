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

    private readonly PixelPoint? _tourPointer = null;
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
        await Step("audio", async () =>
        {
            using var player = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("powershell", ["-NoProfile", "-Command",
                $"(New-Object Media.SoundPlayer '{Environment.GetEnvironmentVariable("AUDIO_WAV")}').PlaySync()"]) { UseShellExecute = false, CreateNoWindow = true })!;
            SelectAudioSource(AudioSource.SystemSound);
            _audioTempo.IsChecked = true;
            _recordSound.IsChecked = true;
            _bandMacros[0].SelectedIndex = 1;
            _bandMacros[2].SelectedIndex = 2;
            ShowAudioTab();
            for (var i = 0; i < 300 && !_engine.FollowsExternalClock; i++) await Task.Delay(50);
            await Task.Delay(1500);
            await Shot(this, "audio", 300);
            WindowState = WindowState.Normal; Width = 1100; Height = 720;
            await Shot(this, "r-audio-compact", 1200);
            _inspector.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.IsEffectivelyVisible && s.Extent.Height > s.Viewport.Height).ScrollToEnd();
            await Shot(this, "r-audio-compact-end", 500);
            WindowState = WindowState.Maximized;
            await Task.Delay(1000);
            OpenPerformance();
            await Shot(_performanceWindow!, "r-audio-perform", 1500);
            _performanceWindow!.Close();
            var actions = this.GetVisualDescendants().OfType<Button>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Program actions");
            actions.Flyout!.ShowAt(actions);
            await Shot(this, "r-audio-menu", 700);
            actions.Flyout.Hide();
            SelectAudioSource(null);
            _audioTempo.IsChecked = _recordSound.IsChecked = false;
            _bandMacros[0].SelectedIndex = _bandMacros[2].SelectedIndex = 0;
            if (!player.HasExited) player.Kill(true);
        });
        await Step("media", async () =>
        {
            ShowInspector(MediaTab);
            _browser.Open(DemoLibrary.FindDirectory()!);
            await Task.Delay(400);
            for (var i = 0; i < 200 && !_browser.VisiblePosters.All(clip => _thumbnails.Get(clip.Id) is not null); i++) await Task.Delay(50);
            _browser.Sources.Select(4);
            await Shot(this, "r-media", 1500);
            SetInspectorWidth(560);
            await Shot(this, "r-media-wide", 2500);
            _browser.ShowPlace(MediaPanel.Place.Generators);
            await Shot(this, "r-media-generators", 2500);
            SetInspectorWidth(NarrowInspector);
        });
        await Step("generators", async () =>
        {
            var free = _engine.Project.Layers[4];
            Select(free.Id, 0, false);
            AddGenerator(GeneratorCatalog.Text);
            await Task.Delay(200);
            _textClip.TextField.Text = "FLUXELIER\none set for stage and screens";
            await Shot(this, "r-text", 1500);
            _engine.SetTitleGraphic(free.Id, free.Clips[0]!, free.Clips[0]!.TitleGraphic, free.Clips[0]!.TitleGraphic! with { Look = TitleLook.Outline, Motion = TitleMotion.Wave, Color = 0xFFD28A });
            _engine.Execute(new(ControlAction.LaunchClip, free.Id, 0));
            await Shot(this, "r-text-live", 1500);
            AddGenerator(GeneratorCatalog.Color);
            await Shot(this, "r-color", 1500);
            _engine.Execute(new(ControlAction.StopLayer, free.Id));
        });
        await Step("library", async () =>
        {
            OpenSetSources();
            await Shot(this, "library", 2500);
            _browser.ManageButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Shot(this, "r-manage", 600);
            ShowInspector(ClipTab);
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
        async Task Look(string name, Action open, Func<Window, Task>? prepare = null, int settle = 1300)
        {
            var before = OwnedWindows.ToHashSet();
            try
            {
                open();
                Window? window = null;
                for (var tries = 0; tries < 80 && (window = OwnedWindows.FirstOrDefault(w => !before.Contains(w))) is null; tries++) await Task.Delay(50);
                if (window is null) { checks["w-" + name] = "did not open · " + _status.Text; return; }
                await Task.Delay(300);
                if (prepare is not null) await prepare(window);
                await Shot(window, "w-" + name, settle);
                window.Close();
                await Task.Delay(200);
            }
            catch (Exception error) { checks["w-" + name] = error.ToString(); }
            foreach (var left in OwnedWindows.Where(w => !before.Contains(w)).ToArray()) left.Close();
        }
        await Step("windows", async () =>
        {
            ShowInspector(ClipTab);
            _engine.Execute(new(ControlAction.LaunchClip, motion.Id, 0));
            Select(motion.Id, 0, false);
            await Task.Delay(800);
            var address = new EffectAddress(EffectScope.Clip, motion.Id, motion.Clips[0]!.Id);
            var vignette = _engine.AddEffect(address, EffectKind.Vignette)!;
            var tint = _engine.AddEffect(address, EffectKind.RetroPalette)!;
            await Look("timing", () => _ = EditClipPlayback(), settle: 2500);
            await Look("poster", () => _ = EditClipPoster(), settle: 2500);
            await Look("excerpts", () => _ = CreateClipExcerpts(), settle: 2500);
            await Look("cue-points", () => _ = OpenClipCuePoints());
            await Look("keyframes", () => _ = EditClipKeyframes());
            await Look("framing", () => _ = EditClipFraming());
            await Look("camera-move", () => _ = EditCameraMove(), settle: 2500);
            await Look("looper", OpenBeatLooper);
            await Look("audition", () => _ = PreviewSelectedClip(), settle: 2000);
            await Look("groups", () => _ = OpenMatrixGroups());
            await Look("finder", () => _ = FindMatrixClip());
            await Look("show-check", OpenShowCheck, settle: 2500);
            await Look("osc", OpenOscControl);
            await Look("mappings", () => OpenMidiMappings());
            await Look("scopes", OpenProgramScopes, settle: 2000);
            await Look("spout", OpenSpoutIo);
            await Look("camera", OpenVirtualCamera);
            await Look("live-input", () => _ = ShowLiveInputWindow(this), settle: 2500);
            await Look("youtube", () => _ = OpenYoutubeImport());
            await Look("shadertoy", () => _ = OpenShadertoyImport());
            await Look("presets", () => _ = BrowseEffectPresets(address), settle: 3000);
            await Look("palettes", () => _ = EditRetroPalette(address, tint), settle: 2000);
            await Look("place", () => _ = PlaceEffect(vignette));
            await Look("inspect", () => _ = InspectResource(motion.Clips[0]!.ResourceId!.Value));
            await Look("system", () => _ = OpenSystemInfo());
            await Look("recovery", () => _ = OpenRecovery());
            await Look("question", () => _ = new QuestionWindow("Example question", "Something is about to happen. Is that what you want?", "Do it").ShowToolDialog<bool>(this));
            _engine.RemoveEffect(address, vignette.Id);
            _engine.RemoveEffect(address, tint.Id);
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
            _outputEditor!.SetDraft(new() { Enabled = true, Profiles = [new() { Name = "Pillar behind the bar", Slices = [new() { Name = "Pillar", Destination = new()
                { TopLeft = new(.2, .14), TopRight = new(.78, .1), BottomRight = new(.74, .9), BottomLeft = new(.23, .84) } }] }] });
            _outputEditor.Curve.SelectedItem = "5 × 2";
            foreach (var (point, bend) in new[] { (1, .1), (2, .135), (3, .1), (6, .1), (7, .135), (8, .1) })
                if (_outputEditor.Warp.HandlePlace(4 + point) is { } place) _outputEditor.Warp.MoveHandle(4 + point, new(place.X, place.Y + bend));
            _outputEditor.GetVisualDescendants().OfType<ComboBox>().Single(box => Avalonia.Automation.AutomationProperties.GetName(box) == "Editor preview pattern").SelectedIndex = 2;
            _outputEditor.ShowOnOutputs.IsChecked = true;
            await Shot(_outputEditor!, "curve", 2500);
            _outputEditor.LargePreview.IsChecked = true;
            await Shot(_outputEditor!, "curve-large", 1500);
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
                    var (output, pictures) = (Guid.NewGuid(), 0L);
                    var session = new NodeSession(engine, name, () => new(true, width, height, 60))
                    {
                        MonitorCapability = () => new(true), DeploymentCapability = () => new(true),
                        HealthReport = () => new([new(output, null, "Program output", width, height, 600, 12, 60, 2.1, 3.4, 4)], [])
                    };
                    var server = new NodeServer(IPAddress.Loopback, 0, async (command, token) =>
                        await Dispatcher.UIThread.InvokeAsync(() => session.Apply(command), DispatcherPriority.Normal, token),
                        monitor: (request, _) => Task.FromResult(new NodeMonitorReply(request.Sequence, true, null,
                            new(session.Id, request.Layout, request.Output, ++pictures, request.Width, request.Height, Waves(request.Width, request.Height, slot * 2.1)))));
                    hosts.Add((server, session));
                }
                OpenNodes();
                var nodes = _nodesWindow!;
                await Task.Delay(500);
                await Shot(nodes, "nodes-start", 300);
                foreach (var server in hosts.Select(h => h.Server).Prepend(_nodeServer!))
                {
                    var box = nodes.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "NodeInvitation");
                    if (!box.IsEffectivelyVisible) Press(nodes, "Add a node");
                    await Task.Delay(200);
                    box.Text = server.Invitation("127.0.0.1").ToString();
                    Press(nodes, "Connect");
                    await Task.Delay(1500);
                }
                nodes.Height = 860;
                // The runner draws without a graphics card and sometimes falls below the limit for a moment.
                for (var i = 0; i < 300 && nodes.Cards.Any(card => NodeMonitoring.Condition(card.Client.State, true, 0) != NodeCondition.Running); i++) await Task.Delay(100);
                await Shot(nodes, "nodes", 100);
                nodes.Cards[0].ShowsDetails = true;
                await Shot(nodes, "nodes-details", 1500);
                nodes.Cards[0].ShowsDetails = false;
                nodes.Open(NodesPage.Cues);
                await Task.Delay(300);
                foreach (var cue in nodes.GetVisualDescendants().OfType<ComboBox>().Where(c => c.Name == "NodeCueChoice")) cue.SelectedIndex = Math.Min(2, cue.ItemCount - 1);
                nodes.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == "NodeCueStart").SelectedIndex = 2;
                await Shot(nodes, "nodes-cues", 800);
                nodes.Open(NodesPage.SendSet);
                await Shot(nodes, "nodes-set", 800);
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
            _inspector.SelectedIndex = SetTab;
            var feeds = _engine.Project.Layers;
            _engine.SetPlaylistDefaults(feeds[0].Id, new(12, TransitionStyle.Dissolve, 1));
            _engine.SetPlaylistDefaults(feeds[1].Id, new(20, TransitionStyle.Wipe, 1));
            _engine.SetPlaylistDefaults(feeds[2].Id, new(8, TransitionStyle.Push, .75));
            Select(feeds[0].Id, 1, false);
            for (var row = 0; row < 3; row++) _engine.StartPlaylist(feeds[row].Id);
            await Shot(this, "presentation", 4000);
            _engine.SetPlaylistItem(feeds[0].Id, feeds[0].Clips[1]!.Id, new(Schedule: new(Days: ScheduleDays.Weekdays, Start: new(17, 0), End: new(19, 0))));
            _engine.SetPlaylistItem(feeds[0].Id, feeds[0].Clips[2]!.Id, new(Schedule: new(Days: ScheduleDays.Weekend)));
            OpenPlaylists(feeds[0].Clips[1]!.Id);
            await Shot(_playlistsWindow!, "playlists", 2000);
            _playlistsWindow!.Close();
            var plan = _settings.Unattended;
            plan.SetPath = @"D:\Shows\Bar and foyer screens.mix.json";
            plan.Playback = UnattendedPlayback.Feeds;
            plan.Outputs = [new() { Feed = feeds[0].Id, Screen = new("Samsung QB55", 1920, 0, 1920, 1080), Index = 1, FullScreen = true },
                new() { Feed = feeds[1].Id, Screen = new("LG 43UH5F", 3840, 0, 1920, 1080), Index = 2, FullScreen = true }];
            plan.Enabled = plan.Remote = true;
            _settings.Remote.Key ??= "AAAAAAAAAAAAAAAAAAAAAA";
            OpenUnattendedStart();
            await Shot(_unattendedWindow!, "unattended", 1200);
            _unattendedWindow!.Close();
            plan.Enabled = plan.Remote = false; plan.Outputs = []; plan.SetPath = null; _settings.Remote.Key = null;
            var upright = _engine.Project.Layers[3];
            _engine.RenameLayer(upright.Id, "Menu board");
            var boards = Directory.GetFiles(Environment.GetEnvironmentVariable("DOCS_SLIDES")!, "4-*.png").OrderDescending().ToArray();
            for (var slot = 0; slot < boards.Length; slot++)
                _engine.SetClip(upright.Id, slot, MediaImport.FromFile(boards[slot]) with { Name = slot == 0 ? "Menu board" : "Welcome" });
            _engine.SetPlaylistDefaults(upright.Id, new(20, TransitionStyle.Dissolve, 1, Screen: FeedScreen.PortraitTurnedRight));
            Select(upright.Id, 0, false);
            _engine.StartPlaylist(upright.Id);
            await Shot(this, "upright", 3500);
            OpenPlaylists(upright.Clips[0]!.Id);
            await Shot(_playlistsWindow!, "upright-playlist", 1500);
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
        await step("r-app-menu", async () =>
        {
            var menu = this.GetVisualDescendants().OfType<Button>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Application menu");
            menu.Flyout!.ShowAt(menu); await shot(this, "r-app-menu", 700); menu.Flyout.Hide(); await Task.Delay(200);
            menu = this.GetVisualDescendants().OfType<Button>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Output menu");
            menu.Flyout!.ShowAt(menu); await shot(this, "r-output-menu", 700); menu.Flyout.Hide(); await Task.Delay(200);
        });
        await step("r-menus", async () =>
        {
            foreach (var (label, name) in new[] { ("Add ▾", "r-add-menu"), ("Matrix ▾", "r-matrix-menu") })
            {
                var menu = this.GetVisualDescendants().OfType<Button>().First(b => Equals(b.Content, label));
                menu.Flyout!.ShowAt(menu); await shot(this, name, 700); menu.Flyout.Hide(); await Task.Delay(200);
            }
            OpenLayerMenu(_rowViews[layers[1].Id].Container, layers[1].Id, keyboard: true); await shot(this, "r-layer-menu", 700);
            Focus(); await Task.Delay(300);
            _engine.SetClipCuePoints(layers[1].Id, layers[1].Clips[1]!, null, new(.4, 1.5, null, 3));
            _engine.SetLayerGroup(layers[0].Id, _engine.Project.Show.A.Id); _engine.SetLayerGroup(layers[1].Id, _engine.Project.Show.B.Id);
            _engine.SetCrossfadeEnabled(true); _engine.Project.Show.Crossfade = .6;
            _engine.ToggleMute(layers[2].Id); _engine.ToggleSolo(layers[1].Id);
            _engine.SetTempo(40); _engine.SetLaunchQuantization(LaunchQuantization.Bar); _engine.SynchronizeBeat();
            _engine.Execute(new(ControlAction.LaunchClip, layers[3].Id, 2));
            await shot(this, "r-crossfader", 900);
            _engine.SetLaunchQuantization(LaunchQuantization.Immediate); _engine.SetTempo(120);
            _engine.ToggleMute(layers[2].Id); _engine.ToggleSolo(layers[1].Id);
            _engine.SetCrossfadeEnabled(false);
        });
        await step("r-autopilot", async () =>
        {
            _engine.SetTempo(124);
            _engine.SetLayerAutopilot(layers[2].Id, new(AutopilotOrder.Random, AutopilotClock.Beats, 32));
            _engine.ToggleLayerAutopilot(layers[3].Id);
            _engine.SetClipTrigger(layers[0].Id, [layers[0].Clips[2]!.Id], ClipTrigger.Hold);
            _engine.SetClipTrigger(layers[0].Id, [layers[0].Clips[3]!.Id], ClipTrigger.Toggle);
            _engine.SetAutopilotRunning(true);
            await Task.Delay(2500);
            await shot(this, "r-autopilot", 500);
            _autopilotSettings.Flyout!.ShowAt(_autopilotSettings); await shot(this, "r-autopilot-settings", 700); _autopilotSettings.Flyout.Hide(); await Task.Delay(200);
            OpenCommandSearch(); _commandSearch.Query.Text = "out"; await shot(this, "r-command-search", 500); _commandSearch.Close();
            _engine.SetAutopilotRunning(false);
            WindowState = WindowState.Normal; Width = 1100; Height = 720;
            await shot(this, "r-compact", 1200);
            WindowState = WindowState.Maximized; await Task.Delay(1000);
            _padSettings.IsExpanded = true; await shot(this, "r-start", 600); _padSettings.IsExpanded = false;
        });
        await step("r-remote", async () =>
        {
            OpenRemoteControl();
            var phones = _remoteWindow!;
            phones.Toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(1500);
            const string link = "http://192.168.2.20:8765/#EXAMPLE-ONLY-NOT-A-KEY";
            phones.GetVisualDescendants().OfType<SelectableTextBlock>().First(text => text.Text?.StartsWith("http") == true).Text = link;
            phones.Qr.Code = QrCode.Encode(link);
            var network = phones.GetVisualDescendants().OfType<ComboBox>().First();
            network.ItemsSource = new[] { System.Net.IPAddress.Parse("192.168.2.20") };
            network.SelectedIndex = 0;
            await shot(phones, "r-remote", 800);
            phones.Close();
        });
        await StopRemote();
        await Pop("leds", () =>
        {
            Leds.Fixtures.Clear();
            Leds.Fixtures.Add(new("Matrix behind the DJ", "192.168.2.40", 32, 12) { Area = new(.2, .15, .6, .7) });
            Leds.Fixtures.Add(new("Bar shelf", "192.168.2.41", 120, 1) { Area = new(0, .45, 1, .1) });
            Leds.Fixtures.Add(new("Entrance", "192.168.2.42", 170, 2, LedProtocol.ArtNet, Zigzag: true));
            _ledPortForTest = 9; Leds.Enabled = true; ApplyLeds(save: false); OpenLeds();
        }, 1500);
        Leds.Enabled = false; ApplyLeds(save: false); Leds.Fixtures.Clear();
        await Pop("shortcuts", OpenShortcuts);
        for (var tab = 0; tab < 7; tab++) { _inspector.SelectedIndex = tab; await step("r-tab" + tab, () => shot(this, "r-tab" + tab, 1500)); }
        _inspector.SelectedIndex = 0;
    }

    /// <summary>A quiet picture for the nodes of the tour that have no graphics card of their own.</summary>
    private static byte[] Waves(int width, int height, double shift)
    {
        var rgb = new byte[width * height * 3];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var (u, v) = (x / (double)width * 3, y / (double)height * 2);
                var light = .2 + .8 * Math.Pow(Math.Sin(u * 2 + shift + Math.Sin(v * 2.3 + shift) * 1.4) * .5 + .5, 1.6);
                for (var channel = 0; channel < 3; channel++)
                    rgb[(y * width + x) * 3 + channel] = (byte)(255 * light * (.5 + .5 * Math.Cos(shift + u * .35 + v * .2 + channel * 2.1)));
            }
        return rgb;
    }
}
