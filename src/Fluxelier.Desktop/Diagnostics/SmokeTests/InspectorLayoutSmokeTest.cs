using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private static ScrollContentPresenter InspectorViewport(ScrollViewer scroll) =>
        scroll.GetVisualDescendants().OfType<ScrollContentPresenter>().First();

    private static bool FitsIn(Control control, Visual container) =>
        control.IsEffectivelyVisible && control.TranslatePoint(default, container) is { } origin &&
        origin.X >= -.5 && origin.Y >= -.5 && origin.X + control.Bounds.Width <= container.Bounds.Width + .5 &&
        origin.Y + control.Bounds.Height <= container.Bounds.Height + .5;

    private async Task VerifyCompactSetInspector(Dictionary<string, object> checks, string directory)
    {
        void Check(bool ok, string name)
        {
            if (!ok) throw new IOException("Compact Set inspector: " + name);
            checks[name] = true;
        }
        void Capture(string name)
        {
            using var image = new RenderTargetBitmap(new PixelSize((int)Bounds.Width, (int)Bounds.Height), new Vector(96, 96));
            image.Render(this);
            image.Save(Path.Combine(directory, name), PngBitmapEncoderOptions.Default);
        }

        var windowState = WindowState; var width = Width; var height = Height;
        WindowState = WindowState.Normal; Width = 1100; Height = 720;
        _inspector.SelectedIndex = SetTab;
        Select(_engine.Project.Layers[0].Id, 0, false);
        try
        {
            var tab = (Control)((TabItem)_inspector.SelectedItem!).Content!;
            // The starter view can already have a presenter at the old window size.
            // Wait for both the native resize and the selected tab's layout.
            ScrollViewer? ReadyScroll() => Bounds is { Width: 1100, Height: 720 } && tab.IsEffectivelyVisible
                ? tab.GetVisualDescendants().OfType<ScrollViewer>().SingleOrDefault(view =>
                    view.Classes.Contains("inspectorScroll") && view.GetVisualDescendants().OfType<ScrollContentPresenter>()
                        .Any(presenter => presenter.TemplatedParent == view && presenter.Bounds.Height > 0))
                : null;
            for (var attempt = 0; attempt < 100 && ReadyScroll() is null; ++attempt) await Task.Delay(20);
            var scroll = ReadyScroll() ?? throw new IOException($"Compact Set inspector did not finish layout at 1100 × 720 (actual {Bounds.Size}).");
            var viewport = InspectorViewport(scroll);
            // Text fields have scroll bars of their own.
            var bar = scroll.GetVisualDescendants().OfType<ScrollBar>().Single(item => item.Name == "PART_VerticalScrollBar" && item.TemplatedParent == scroll);
            Button ButtonNamed(string name) => tab.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, name));
            var output = ButtonNamed("Output profiles & mapping…");
            var pinned = new Control[] { _setMode, _resolution, output };
            Check(Bounds is { Width: 1100, Height: 720 } && pinned.All(control => control.Bounds.Height >= 40 && FitsIn(control, tab)) &&
                Math.Abs(_setMode.TranslatePoint(default, tab)!.Value.Y - _resolution.TranslatePoint(default, tab)!.Value.Y) < 1,
                "Compact Set shows mode and decode quality side by side and the output mapping action below");
            Check(new Control[] { ColumnProtection, ButtonNamed("Layer effects"), ButtonNamed("Rename layer") }
                    .All(control => control.Bounds.Height >= 40 && FitsIn(control, viewport)) && bar is { IsVisible: true, Bounds.Width: 16 },
                "Compact Set shows column protection, layer effects and rename before scrolling");
            Capture("set-tab-compact.png");

            var pinnedPositions = pinned.Select(control => control.TranslatePoint(default, tab)).ToArray();
            _layerAutopilot.SelectedIndex = 1;
            await Task.Delay(60);
            var order = _layerPlan.GetVisualDescendants().OfType<ComboBox>().Last();
            Check(order.Focus(NavigationMethod.Tab), "The last field of a layer plan accepts keyboard focus below the fold");
            await Task.Delay(60);
            Check(scroll.Offset.Y > 0 && FitsIn(order, viewport) && pinnedPositions.SequenceEqual(pinned.Select(control => control.TranslatePoint(default, tab))),
                "Set scrolls the focused field into view while set mode, quality and output mapping stay in place");
            Capture("set-tab-content-compact.png");

            _layerAutopilot.SelectedIndex = 0;
            _setMode.SelectedIndex = (int)SetMode.Presentation;
            await Task.Delay(70);
            Check(IsPresentationSet && !ColumnProtection.IsVisible && _setLayerName.Text!.StartsWith("Feed · ") &&
                pinned.All(control => FitsIn(control, tab)), "Compact Set keeps its settings visible in Presentation mode");
            _setMode.SelectedIndex = (int)SetMode.Vj;
        }
        finally { Width = width; Height = height; WindowState = windowState; }
    }

    private async Task VerifyCompactEffectInspector(Dictionary<string, object> checks, string directory, LayerState layer)
    {
        void Check(bool ok, string name, string? detail = null)
        {
            if (!ok) throw new IOException($"Compact effect inspector: {name}. {detail}");
            checks[name] = true;
        }
        void Capture(string name)
        {
            using var image = new RenderTargetBitmap(new PixelSize((int)Bounds.Width, (int)Bounds.Height), new Vector(96, 96));
            image.Render(this);
            image.Save(Path.Combine(directory, name), PngBitmapEncoderOptions.Default);
        }
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Slider SliderNamed(string name) => _effectRack.ChainScroll.GetVisualDescendants().OfType<Slider>()
            .Single(slider => AutomationProperties.GetName(slider) == name);

        var clip = SelectedClip!;
        var address = new EffectAddress(EffectScope.Clip, layer.Id, clip.Id);
        var frame = _media.FrameFor(layer.Id);
        var playbackRevision = layer.PlaybackRevision;
        var originalEffects = clip.Effects.ToArray();
        var catalogButton = _effectRack.CatalogButton;
        var catalog = (Flyout)catalogButton.Flyout!;
        try
        {
            var bloom = _engine.AddEffect(address, EffectKind.Bloom)!;
            _engine.AddEffect(address, EffectKind.Transform);
            _engine.AddEffect(address, EffectKind.ChromaKey);
            Click(_clipFx);
            await Task.Delay(100);

            var scroll = _effectRack.ChainScroll;
            var viewport = InspectorViewport(scroll);
            var bar = scroll.GetVisualDescendants().OfType<ScrollBar>().Single(item => item.Name == "PART_VerticalScrollBar");
            var mains = new[] { SliderNamed("Bloom amount"), SliderNamed("Transform amount"), SliderNamed("Chroma key amount") };
            var toolbarPosition = catalogButton.TranslatePoint(default, _effectRack);
            Capture("effect-inspector-compact.png");
            Check(_inspector.SelectedIndex == EffectsTab && FitsIn(catalogButton, _effectRack) && FitsIn(_effectRack.ChainActionsButton, _effectRack) &&
                mains.Take(2).All(control => FitsIn(control, viewport) && control.Bounds is { Width: >= 200, Height: >= 30 }),
                "Compact effect tab shows the toolbar and the main control of the first effects",
                $"Viewport {viewport.Bounds}, scroll {scroll.Offset}, toolbar {toolbarPosition}, " +
                string.Join(", ", mains.Select(control => $"{control.TranslatePoint(default, viewport)} {control.Bounds.Size}")));

            _effectRack.Expand(bloom.Id);
            await Task.Delay(80);
            Check(FitsIn(mains[0], viewport) && bar is { IsVisible: true, Bounds.Width: 16 }, "Opening an effect keeps its main control in place and shows the scrollbar");
            var radius = SliderNamed("Bloom / Radius");
            var mix = SliderNamed("Bloom mix");
            Check(mix.Focus(NavigationMethod.Tab), "The last control of an open effect accepts keyboard focus below the fold");
            await Task.Delay(60);
            var animate = radius.GetVisualParent()!.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == "Animate Bloom / Radius");
            Capture("effect-inspector-parameters-compact.png");
            Check(catalogButton.TranslatePoint(default, _effectRack) == toolbarPosition && FitsIn(mix, viewport) &&
                radius.Bounds is { Width: >= 200, Height: >= 30 } && animate.Bounds is { Width: >= 24, Height: >= 30 },
                "A focused parameter scrolls clear of the scrollbar and keeps its wave button",
                $"Viewport {viewport.Bounds}, scroll {scroll.Offset}, mix {mix.TranslatePoint(default, viewport)} {mix.Bounds.Size}, radius {radius.Bounds.Size}, animate {animate.Bounds}");

            var before = bloom.Parameter("radius");
            _engine.ClearHistory();
            Click(animate);
            await Task.Delay(80);
            var panel = AnimatePanel.Current;
            Check(panel is { IsEffectivelyVisible: true }, "The wave button opens the animation of its parameter");
            Click(panel!.Movers[(int)AnimatePanel.Mover.Wave]);
            await Task.Delay(80);
            var target = new ControlTarget(ControlAction.EffectParameter, EffectId: bloom.Id, ParameterKey: "radius");
            Check(_engine.IsDriven(target) && bloom.Parameter("radius") == before && _engine.UndoCount == 1, "One click lets a wave move the parameter and keeps its own value");
            _effectRack.RefreshPerformance();
            Check(((ValueBar)radius).Live is not null, "The bar shows the value that the wave gives");
            Click(panel.Movers[(int)AnimatePanel.Mover.Curve]);
            await Task.Delay(80);
            Check(_engine.ReadDriver(target).Driver is { Wave: ModulationWave.Curve, Shape: not null } && panel.Shape.IsEffectivelyVisible, "The curve shows its drawing field");
            Click(panel.Movers[(int)AnimatePanel.Mover.Sound]);
            await Task.Delay(80);
            Check(_engine.ReadDriver(target).Driver is { Clock: ModulationClock.Sound } && panel.BandBox.IsEffectivelyVisible, "Sound offers its frequency ranges");
            Click(panel.Movers[0]);
            await Task.Delay(80);
            _effectRack.RefreshPerformance();
            Check(!_engine.IsDriven(target) && ((ValueBar)radius).Live is null && bloom.Parameter("radius") == before, "Off gives the parameter back");
            panel.Close();
            await Task.Delay(60);

            await AddEffectFromList("Invert", EffectKind.Invert);
            await Task.Delay(100);
            Check(!catalog.IsOpen && clip.Effects.Count == 4 && clip.Effects[^1].Kind == EffectKind.Invert,
                "The list adds the found effect to the compact chain");
            var amount = SliderNamed("Invert amount");
            Check(amount.IsFocused && FitsIn(amount, viewport),
                "Adding an effect to a long chain reveals and focuses its main control",
                $"Scroll {scroll.Offset}, open {catalog.IsOpen}, focused {amount.IsFocused}, amount {amount.TranslatePoint(default, viewport)} {amount.Bounds.Size}.");

            var actions = _effectRack.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == "Invert actions");
            var stageMenu = (MenuFlyout)actions.Flyout!;
            stageMenu.ShowAt(actions);
            await Task.Delay(60);
            var commands = stageMenu.Items.OfType<MenuItem>().ToArray();
            Check(commands.Length == 7 && commands.All(item => item.Bounds.Height >= 40) &&
                !commands.Single(item => Equals(item.Header, "Move down")).IsEnabled,
                "Effect actions use full-height menu items and preserve the chain boundaries");
            var moveUp = commands.Single(item => Equals(item.Header, "Move up"));
            Check(moveUp.Focus(NavigationMethod.Tab), "Effect action accepts menu keyboard focus");
            moveUp.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Enter });
            await Task.Delay(40);
            Check(!stageMenu.IsOpen && clip.Effects[2].Kind == EffectKind.Invert && layer.Paused &&
                layer.PlaybackRevision == playbackRevision && ReferenceEquals(frame, _media.FrameFor(layer.Id)),
                "Reordering through the effect menu preserves the paused video and its decoder");
            _effectRack.SelectScope(EffectScope.Layer);
            await Task.Delay(50);
            Check(scroll.Offset.Y == 0, "Changing effect scope returns the chain view to the top");

            _effectRack.SelectScope(EffectScope.Clip);
            var mixer = _engine.AddEffect(address, EffectKind.HslColorMixer)!;
            _effectRack.Expand(mixer.Id);
            await Task.Delay(60);
            var range = _effectRack.GetVisualDescendants().OfType<ComboBox>()
                .Single(c => AutomationProperties.GetName(c) == "HSL Color Mixer / Color range");
            var history = _engine.UndoCount;
            range.SelectedIndex = 3;
            Check(range.Focus(NavigationMethod.Tab), "The HSL range selector accepts keyboard focus");
            await Task.Delay(60);
            var green = SliderNamed("HSL Color Mixer / Green Saturation");
            Check(range.ItemCount == 8 && range.Bounds.Height >= 40 && FitsIn(range, viewport) &&
                green.Value == .5 && _engine.UndoCount == history &&
                _effectRack.GetVisualDescendants().OfType<Slider>().Count(slider => slider.IsEffectivelyVisible && AutomationProperties.GetName(slider)?.StartsWith("HSL Color Mixer / ", StringComparison.Ordinal) == true) == 4,
                "The compact HSL editor shows just the selected range's three sliders and skin protection");
            green.Value = .25;
            _engine.EndEditGroup();
            range.SelectedIndex = 5;
            await Task.Delay(60);
            var blue = SliderNamed("HSL Color Mixer / Blue Lightness");
            Check(blue.Value == .5 && mixer.Parameter("greenSaturation") == .25 && _engine.UndoCount == history + 1,
                "Choosing Blue keeps the edited Green value and does not create an edit");
            blue.Value = .35;
            _engine.EndEditGroup();
            _engine.Undo();
            Check(blue.Value == .5 && mixer.Parameter("blueLightness") == .5 && mixer.Parameter("greenSaturation") == .25 &&
                layer.Paused && layer.PlaybackRevision == playbackRevision && ReferenceEquals(frame, _media.FrameFor(layer.Id)),
                "HSL Undo restores only the edited band and keeps the paused decoder");
        }
        finally
        {
            catalog.Hide();
            AnimatePanel.Current?.Close();
            _engine.ReplaceEffects(address, originalEffects);
            _effectRack.SelectScope(EffectScope.Clip);
            _inspector.SelectedIndex = 0;
        }
    }
}
