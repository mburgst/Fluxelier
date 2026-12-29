using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private static bool RequireNativeAuditDpi => Environment.GetEnvironmentVariable("VIDEOMIXER_SMOKE_NATIVE_DPI_ONLY") == "1";

    private async Task<IDisposable?> BeginCompactAudit(Dictionary<string,object> checks)
    {
        var compact = Program.SmokeScope == "compact-layout" || Environment.GetEnvironmentVariable("VIDEOMIXER_SMOKE_COMPACT_DPI") == "1";
        if (!compact && Environment.GetEnvironmentVariable("VIDEOMIXER_SMOKE_WINDOW_REPORT") != "1")
            return null;

        var scale = 1.25;
        var simulate = false;
        if (compact)
        {
            var requested = Environment.GetEnvironmentVariable("VIDEOMIXER_SMOKE_SCALE_PERCENT") ?? "125";
            if (!int.TryParse(requested, out var percent) || percent is < 100 or > 500)
                throw new IOException($"Invalid compact layout scaling: {requested}.");
            scale = percent / 100d;
            var nativeScreen = Screens.All.FirstOrDefault(screen => screen.Scaling == scale && (!RequireNativeAuditDpi || !screen.IsPrimary));
            if (RequireNativeAuditDpi && nativeScreen is null)
                throw new IOException($"Native compact layout audit requires a secondary monitor set to {percent}%.");
            var screen = nativeScreen ?? Screens.Primary ?? throw new IOException("The compact layout audit needs a display.");
            simulate = nativeScreen is null;
            // Windows applies the initial maximize after MainWindow.Opened. Let the native
            // window settle before sizing the test surface, as in the workspace audit.
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            WindowState = WindowState.Normal;
            Position = screen.WorkingArea.TopLeft + new PixelPoint(24, 24);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            Width = 1100;
            Height = 720;
            for (var attempt = 0; attempt < 60 && ClientSize != new Size(1100, 720); attempt++)
                await Task.Delay(50);
            if (simulate) SetAuditDpi(this,scale);
            for (var attempt = 0; attempt < 30 && (RenderScaling != scale || ClientSize != new Size(1100,720)); attempt++)
                await Task.Delay(50);
            if (RenderScaling != scale || ClientSize != new Size(1100,720))
                throw new IOException($"Expected 1100 × 720 at {percent}%, got {ClientSize} at {RenderScaling:P0}.");
            if (RequireNativeAuditDpi && Screens.ScreenFromWindow(this) is not { IsPrimary: false })
                throw new IOException("The compact layout audit window must be on the secondary monitor.");
            checks[$"1100 × 720 client area at {percent}% scaling"] = true;
            checks["Audit scaling percent"] = percent;
            checks["DPI source"] = simulate ? "Simulated WM_DPICHANGED on test windows" : "Windows display setting";
        }
        var windows = new SortedDictionary<string,object>();
        checks["Windows opened during the DPI audit"] = windows;
        return WindowOpenedEvent.AddClassHandler<Window>((window, _) =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (!window.IsVisible) return;
                if (window.Owner is not null && simulate) SetAuditDpi(window,scale);
                Dispatcher.UIThread.Post(() =>
                {
                    if (!window.IsVisible) return;
                    if (window.Owner is not null && compact)
                    {
                        // Leave room for non-client rounding when the display itself uses a different DPI.
                        var margin = simulate ? 8 : 0;
                        if (window.ClientSize.Width > 1100) window.Width = Math.Max(window.MinWidth,1100 - margin);
                        if (window.ClientSize.Height > 720) window.Height = Math.Max(window.MinHeight,720 - margin);
                    }
                    windows[window.Title ?? window.GetType().Name] = new
                    {
                        Type = window.GetType().Name, Owned = window.Owner is not null,
                        window.ClientSize.Width, window.ClientSize.Height, window.RenderScaling
                    };
                }, DispatcherPriority.Background);
            }, DispatcherPriority.Loaded);
        });
    }

    private async Task VerifyCompactPopups(Dictionary<string,object> checks, string directory)
    {
        var scale = RenderScaling;
        var scaleLabel = $"{scale * 100:0}%";
        var initialTab = _inspector.SelectedIndex;
        var (originalLayer, originalSlot) = (_selectedLayer, _selectedSlot);
        var initialBlackout = _engine.Project.Blackout;
        Button Find(Window owner, string caption) => owner.GetVisualDescendants().OfType<Button>().Single(button =>
            button.IsEffectivelyVisible && Equals(button.Content,caption));
        Button NamedButton(string name) => this.GetVisualDescendants().OfType<Button>().Single(button =>
            button.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetName(button) == name);

        try
        {
            _inspector.SelectedIndex = 0;
            var videoLayer = _engine.Project.Layers.First(layer => layer.Clips.Any(clip => clip?.Kind == SourceKind.Video));
            Select(videoLayer.Id, videoLayer.Clips.FindIndex(clip => clip?.Kind == SourceKind.Video), false);
            await Task.Delay(60);
            foreach (var anchor in new[] { Find(this,"Open ▾"), Find(this,"Save ▾"), Find(this,"Add ▾"),
                NamedButton("Application menu"), NamedButton("Output menu"), _autopilotSettings,
                _programActions, _matrixMenuButton, _clipActions })
            {
                await CheckPopup(this,anchor);
            }
            await CheckPatchTileContext(Key.F10,KeyModifiers.Shift);
            await CheckPatchTileContext(Key.Apps,KeyModifiers.None);

            _inspector.SelectedIndex = 1;
            await Task.Delay(60);
            await CheckPopup(this,_effectRack.CatalogButton);
            await CheckPopup(this,_effectRack.ChainActionsButton);
            _inspector.SelectedIndex = MidiTab;
            await Task.Delay(60);
            await CheckPopup(this,_midiCommands);

            await CheckToolPopup<ClipPlaybackWindow>(() => CreateClipExcerpts(),"Scene options…");
            await CheckToolPopup<PatchEditorWindow>(() => OpenPatchEditor(_selectedLayer,_selectedSlot),"+ Input","+ Effect");

            var fixtureDirectory = Path.Combine(directory,"popup-fixtures");
            Directory.CreateDirectory(fixtureDirectory);
            var cameraStore = new CameraProfileStore(Path.Combine(fixtureDirectory,"camera.json"));
            var cameraProfiles = new CameraProfilesWindow(cameraStore,_media,SyntheticCaptureBackend.FirstId,"Fixture camera",default,canLoad:false);
            await CheckToolPopup<CameraProfilesWindow>(() => cameraProfiles.ShowToolDialog(this),"Packages");

            var paletteStore = new RetroPaletteStore(Path.Combine(fixtureDirectory,"palettes.json"));
            await paletteStore.LoadAsync();
            if (paletteStore.Palettes.IsEmpty) await paletteStore.SaveAsync(new RetroPaletteData("Fixture palette",[0x0044ff,0xffaa44]));
            var palettes = new RetroPaletteWindow(paletteStore,canApply:false);
            await CheckToolPopup<RetroPaletteWindow>(() => palettes.ShowToolDialog(this),"Export");
        }
        finally
        {
            _inspector.SelectedIndex = initialTab;
            Select(originalLayer,originalSlot,false);
        }
        Check(_engine.Project.Blackout == initialBlackout, "Dismissing popups preserves Blackout");

        async Task CheckPatchTileContext(Key key, KeyModifiers modifiers)
        {
            var name = modifiers == KeyModifiers.Shift ? "Shift+F10" : "Context menu key";
            var tile = FindTile(_selectedLayer,_selectedSlot) ?? throw new IOException("Clip menu test needs a visible clip tile.");
            Check(tile.Focus(NavigationMethod.Tab), name + " clip tile accepts focus");
            var input = new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = key, KeyModifiers = modifiers };
            tile.RaiseEvent(input);
            await Task.Delay(70);
            Check(input.Handled && OpenedPopups.Count > 0, name + " opens the clip menu");
            var popup = OpenedPopups.Last();
            try
            {
                var root = popup.Child ?? throw new IOException("The clip menu did not create its presenter.");
                if (!RequireNativeAuditDpi && TopLevel.GetTopLevel(root) is WindowBase host && host.RenderScaling != scale)
                {
                    SetAuditDpi(host,scale);
                    await Task.Delay(50);
                }
                var commands = root.GetVisualDescendants().OfType<MenuItem>().ToArray();
                var first = commands[0];
                Check(commands.Any(item => Equals(item.Header,"New node patch…")), name + " offers a node patch from the clip");
                Check(first.IsFocused && FitsIn(first,root) && TopLevel.GetTopLevel(root)?.RenderScaling == scale,
                    name + " focuses the first command at " + scaleLabel, $"focused: {first.IsFocused}; fits: {FitsIn(first,root)}; " +
                    $"scale: {TopLevel.GetTopLevel(root)?.RenderScaling}; active window: {IsActive}; " +
                    $"focus: {TopLevel.GetTopLevel(root)?.FocusManager?.GetFocusedElement()}");
                Press(first,Key.Escape);
                for (var attempt = 0; attempt < 40 && (popup.IsOpen || !tile.IsFocused); attempt++) await Task.Delay(25);
                Check(!popup.IsOpen && tile.IsFocused, name + " Escape closes the popup and restores focus",
                    $"popup open: {popup.IsOpen}; tile focused: {tile.IsFocused}");
            }
            finally { popup.IsOpen = false; }
        }

        async Task CheckToolPopup<T>(Func<Task> open, params string[] captions) where T : Window
        {
            var pending = open();
            var window = OwnedWindows.OfType<T>().Single();
            try
            {
                await EnsureCompactSize(window);
                Check(window.RenderScaling == scale && window.ClientSize is { Width: <= 1100, Height: <= 720 },
                    window.Title + " fits the compact area at " + scaleLabel, $"client {window.ClientSize}; scale {window.RenderScaling:P0}");
                foreach (var caption in captions) await CheckPopup(window,Find(window,caption));
            }
            finally { window.Close(); await pending; }
        }

        async Task CheckPopup(Window owner, Button anchor)
        {
            var accessibleName = Avalonia.Automation.AutomationProperties.GetName(anchor);
            var name = !string.IsNullOrEmpty(accessibleName) ? accessibleName : anchor.Content?.ToString() ?? "Popup";
            var flyout = (PopupFlyoutBase)anchor.Flyout!;
            for (var attempt = 0; attempt < 100 && !anchor.IsEffectivelyEnabled; attempt++) await Task.Delay(50);
            Check(anchor.IsEffectivelyEnabled && anchor.Focus(NavigationMethod.Tab), name + " trigger accepts keyboard focus");
            flyout.ShowAt(anchor);
            try
            {
                await Task.Delay(70);
                var popup = owner.OpenedPopups.Last();
                var root = popup.Child ?? throw new IOException(name + " did not create popup content.");
                var popupWindow = TopLevel.GetTopLevel(root);
                if (!RequireNativeAuditDpi && popupWindow is WindowBase popupHost && popupHost.RenderScaling != owner.RenderScaling)
                {
                    SetAuditDpi(popupHost,scale);
                    await Task.Delay(50);
                }
                Check(popupWindow?.RenderScaling == scale, name + " uses " + scaleLabel + " scaling",
                    $"Popup scale: {popupWindow?.RenderScaling:P0}; owner scale: {owner.RenderScaling:P0}");
                var popupRect = new PixelRect(root.PointToScreen(default),
                    PixelSize.FromSize(root.Bounds.Size,owner.RenderScaling));
                var area = owner.Screens.ScreenFromWindow(owner)!.WorkingArea;
                Check(area.Contains(popupRect), name + " fits its monitor work area", $"popup {popupRect}; work area {area}");
                if (flyout is MenuFlyout menu)
                {
                    var entries = menu.Items.OfType<MenuItem>().Where(item => item.IsVisible && item.IsEffectivelyEnabled).ToArray();
                    Check(entries.Length > 0 && entries.All(item => FitsIn(item,root)), name + " menu items fit the popup",
                        root.Bounds + " · " + string.Join("; ", entries.Select(item => $"{item.Header} {item.TranslatePoint(default,root)} {item.Bounds.Size}")));
                    Check(entries[0].Focus(NavigationMethod.Tab), name + " menu accepts keyboard focus");
                    if (entries.Length > 1)
                    {
                        Press(entries[0],Key.Down);
                        Check(entries[1].IsFocused, name + " Down moves to the next enabled item");
                    }
                }
                else
                {
                    var focused = TopLevel.GetTopLevel(root)?.FocusManager?.GetFocusedElement() as Control;
                    Check(focused is not null && focused.GetVisualAncestors().Contains(root), name + " gives keyboard focus to the form");
                }
                var target = TopLevel.GetTopLevel(root)?.FocusManager?.GetFocusedElement() as Control ?? root;
                Press(target,Key.Escape);
                for (var attempt = 0; attempt < 40 && (flyout.IsOpen || !anchor.IsFocused); attempt++) await Task.Delay(25);
                Check(!flyout.IsOpen && anchor.IsFocused, name + " Escape closes the popup and restores focus",
                    $"popup open: {flyout.IsOpen}; anchor focused: {anchor.IsFocused}");
            }
            finally { flyout.Hide(); }
        }

        void Check(bool success, string name, string detail = "")
        {
            if (!success) throw new IOException($"{scaleLabel} popup audit: {name}. {detail}");
            checks[name] = true;
        }
    }

    private async Task VerifyAdditionalToolWindows(Dictionary<string,object> checks)
    {
        var scale = RenderScaling;
        var scaleLabel = $"{scale * 100:0}%";
        var video = _engine.Project.Layers.SelectMany(layer => layer.Clips).First(clip => clip?.Kind == SourceKind.Video)!;
        var palette = new RetroPaletteData("Fixture palette",[0x0044ff,0xffaa44]);
        using var bitmap = Ui.BitmapFromPixels(new ThumbnailPixels(1,1,[0,0,0,255],false));
        var cases = new (Action Open, Func<Window,bool> Match, string CloseLabel)[]
        {
            (OpenOscControl, window => window is OscControlWindow, "Close"),
            (OpenProgramScopes, window => window is ProgramScopesWindow, "Close"),
            (OpenShortcuts, window => window is ShortcutsWindow, "Close"),
            (OpenSpoutIo, window => window is SpoutIoWindow, "Close"),
            (OpenVirtualCamera, window => ReferenceEquals(window,_virtualCameraWindow), "Close"),
            (() => new ClipCuePointsWindow(video, () => true, _ => false, _ => false).ShowTool(this),
                window => window is ClipCuePointsWindow, "Close"),
            (() => new ClipKeyframesWindow(video).ShowTool(this), window => window is ClipKeyframesWindow, "Cancel"),
            (() => new ClipFramingWindow(video, (1920,1080)).ShowTool(this), window => window is ClipFramingWindow, "Cancel"),
            (() => new CameraAssignmentDeleteWindow("Fixture assignment","Fixture camera").ShowTool(this),
                window => window is CameraAssignmentDeleteWindow, "Cancel"),
            (() => new RetroPaletteDeleteWindow(palette.Name).ShowTool(this), window => window is RetroPaletteDeleteWindow, "Cancel"),
            (() => new RetroPalettePackageWindow([palette],palette).ShowTool(this), window => window is RetroPalettePackageWindow, "Cancel"),
            (() => new PresetDetailsWindow(EffectPresetCatalog.All[0],"").ShowTool(this), window => window is PresetDetailsWindow, "Cancel"),
            (() => new EffectGeometryWindow(EffectKind.Vignette,new(.5,.5,.5,.5),bitmap).ShowTool(this),
                window => window is EffectGeometryWindow, "Cancel")
        };
        foreach (var (open,match,closeLabel) in cases)
        {
            open();
            var window = OwnedWindows.Single(match);
            var name = window.Title!;
            try
            {
                await EnsureCompactSize(window);
                Check(window.RenderScaling == scale && window.ClientSize is { Width: <= 1100, Height: <= 720 },
                    name + " fits the compact area at " + scaleLabel, $"client {window.ClientSize}; scale {window.RenderScaling:P0}");
                var close = window.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content,closeLabel));
                var first = window.GetVisualDescendants().OfType<Control>().First(control => control.Focusable &&
                    control.IsEffectivelyEnabled && KeyboardNavigation.GetIsTabStop(control) && FitsIn(control,window));
                Check(first.Focus(NavigationMethod.Tab), name + " accepts keyboard focus");
                var visited = new HashSet<Control>();
                while (!close.IsFocused && window.FocusManager?.GetFocusedElement() is Control current && visited.Add(current))
                {
                    Press(current,Key.Tab);
                    await Dispatcher.UIThread.InvokeAsync(() => { },DispatcherPriority.Background);
                }
                Check(FitsIn(close,window) && close.IsFocused, name + " " + closeLabel + " is visible and reachable by Tab",
                    $"in bounds: {FitsIn(close,window)}; focus path: {string.Join(", ", visited.Select(control =>
                        control is Button button ? button.Content : control is TextBox box ? box.PlaceholderText : control.GetType().Name))}");
                Press(close,Key.Escape);
                await Task.Delay(40);
                Check(!window.IsVisible, name + " Escape closes the tool window");
            }
            finally { if (window.IsVisible) window.Close(); }
        }

        void Check(bool success, string name, string detail = "")
        {
            if (!success) throw new IOException($"{scaleLabel} tool audit: {name}. {detail}");
            checks[name] = true;
        }
    }

    private async Task VerifyCompactWorkbenches(Dictionary<string,object> checks)
    {
        var scale = RenderScaling;
        var scaleLabel = $"{scale * 100:0}%";
        var cases = new (Action Open, Func<Window?> Window, string[] Actions)[]
        {
            (OpenShow, () => _showWindow, ["Close", "Prepare", "Go", "Rehearse…"]),
            (() => OpenPerformance(), () => _performanceWindow, ["Sound input…", "Close"]),
            (OpenOutputMapping, () => _outputEditor, ["Close", "Apply outputs"]),
            (OpenNodes, () => _nodesWindow, ["Connect"]),
            (OpenReadiness, () => _showCheck, ["View report", "Output mapping…", "Open nodes", "Close", "Check media now"]),
            (OpenShowCheck, () => _showCheck, ["Close", "Check media now"])
        };
        foreach (var item in cases)
        {
            item.Open();
            var window = item.Window() ?? throw new IOException($"Workbench failed to open in the {scaleLabel} layout audit.");
            try
            {
                await EnsureCompactSize(window);
                if (window.RenderScaling != scale || window.ClientSize is not { Width: <= 1100, Height: <= 720 })
                    throw new IOException($"{window.Title} has client area {window.ClientSize} at {window.RenderScaling:P0}.");
                foreach (var label in item.Actions)
                {
                    var action = window.GetVisualDescendants().OfType<Button>().FirstOrDefault(button =>
                        Equals(button.Content,label) && FitsIn(button,window));
                    if (action is null || action.IsEffectivelyEnabled && !action.Focus(NavigationMethod.Tab))
                        throw new IOException($"{window.Title} · {label} is clipped or cannot receive keyboard focus.");
                }
                if (window is PerformanceWindow performance)
                {
                    var sliders = performance.MacroSliders;
                    var viewport = InspectorViewport(sliders[0].GetVisualAncestors().OfType<ScrollViewer>().First());
                    if (sliders.Count != 8 || sliders.Any(slider => !FitsIn(slider, viewport)))
                        throw new IOException("All eight macro faders must be visible at 1100 × 720.");
                    var visited = new HashSet<Control>();
                    sliders[0].Focus(NavigationMethod.Tab);
                    while (window.FocusManager?.GetFocusedElement() is Control current && visited.Add(current) && current != sliders[^1])
                    {
                        Press(current, Key.Tab);
                        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                    }
                    if (sliders.Any(slider => !visited.Contains(slider)))
                        throw new IOException("Tab must reach all eight macro faders.");
                    checks["All eight macro faders are visible and reachable by Tab at " + scaleLabel] = true;
                }
                var page = window is ShowCheckWindow show ? show.CurrentPage == 0 ? " · Overview" : " · Media" : "";
                checks[$"{window.Title}{page} keeps its actions visible and focusable at {scaleLabel}"] = true;
            }
            finally { window.Close(); }
        }
    }

    private async Task EnsureCompactSize(Window window)
    {
        // BeginCompactAudit posts the scaling and sizing steps at Loaded and Background.
        // On a busy machine the old fixed delay could expire before either ran.
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Loaded);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        if (window.ClientSize.Width > 1100 || window.ClientSize.Height > 720)
        {
            window.Width = Math.Min(window.ClientSize.Width, 1080);
            window.Height = Math.Min(window.ClientSize.Height, 700);
        }
        for (var attempt = 0; attempt < 60 && (window.RenderScaling != RenderScaling ||
            window.ClientSize.Width > 1100 || window.ClientSize.Height > 720); attempt++)
            await Task.Delay(50);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
    }

    private async Task VerifyCompactMatrixPlaybackLabel(Dictionary<string,object> checks)
    {
        var layer = _engine.Project.Layers.First(row => row.Clips.Any(clip => clip?.Kind == SourceKind.Video));
        var slot = layer.Clips.FindIndex(clip => clip?.Kind == SourceKind.Video);
        var compact = _compactMatrix.IsChecked;
        try
        {
            Select(layer.Id,slot,true);
            _engine.Execute(new(ControlAction.PauseLayer,layer.Id));
            foreach (var density in new[] { false, true })
            {
                _compactMatrix.IsChecked = density;
                await Dispatcher.UIThread.InvokeAsync(() => { },DispatcherPriority.Background);
                var tile = FindTile(layer.Id,slot) ?? throw new IOException("The paused clip must be visible in the matrix.");
                var state = tile.GetVisualDescendants().OfType<TextBlock>().SingleOrDefault(text => text.Text == "PAUSED");
                if (state?.TextLayout.TextLines is not [{ HasCollapsed: false }] || !FitsIn(state,tile))
                    throw new IOException($"The PAUSED label is clipped on a {tile.Bounds.Width:F1} DIP tile at {RenderScaling:P0}.");
                checks[$"The PAUSED label is fully visible on {(density ? "compact" : "standard")} tiles"] = true;
            }
        }
        finally
        {
            _compactMatrix.IsChecked = compact;
            _engine.Execute(new(ControlAction.StopLayer,layer.Id));
        }
    }

    private static void Press(Control target, Key key) =>
        target.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = key });

    private static void SetAuditDpi(WindowBase window, double scale)
    {
        if (window.RenderScaling == scale || window.TryGetPlatformHandle() is not { } handle) return;
        if (!GetWindowRect(handle.Handle, out var frame)) return;
        // The real non-client frame still uses the monitor's DPI in this simulation.
        var client = PixelSize.FromSize(window.ClientSize, window.RenderScaling);
        var target = PixelSize.FromSize(window.ClientSize, scale);
        frame.Right += target.Width - client.Width;
        frame.Bottom += target.Height - client.Height;
        var dpi = (uint)Math.Round(scale * 96);
        SendMessage(handle.Handle, 0x02E0, (nuint)(dpi | (dpi << 16)), ref frame);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DpiFrame { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint handle, out DpiFrame frame);

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint handle, uint message, nuint wParam, ref DpiFrame frame);

}
