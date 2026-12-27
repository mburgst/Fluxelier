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
            await Task.Delay(100);
            var tab = (Control)((TabItem)_inspector.SelectedItem!).Content!;
            var scroll = tab.GetVisualDescendants().OfType<ScrollViewer>().Single(view => view.Classes.Contains("inspectorScroll"));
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
            Check(_generator.Focus(NavigationMethod.Tab), "Set generator selector accepts keyboard focus below the fold");
            await Task.Delay(60);
            Check(scroll.Offset.Y > 0 && FitsIn(_generator, viewport) && FitsIn(ButtonNamed("Add generator"), viewport),
                "Set scrolls the focused generator selector and its Add action fully into view");
            var demos = ButtonNamed("Add missing demo media here");
            Check(demos.Focus(NavigationMethod.Tab), "Set demo insertion accepts keyboard focus");
            await Task.Delay(60);
            Check(FitsIn(demos, viewport) && pinnedPositions.SequenceEqual(pinned.Select(control => control.TranslatePoint(default, tab))),
                "Demo insertion scrolls into view while set mode, quality and output mapping stay in place");
            Capture("set-tab-content-compact.png");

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
        var catalogForm = (Panel)catalog.Content!;
        var search = catalogForm.Children.OfType<TextBox>().Single();
        try
        {
            _engine.AddEffect(address, EffectKind.Bloom);
            _engine.AddEffect(address, EffectKind.Transform);
            _engine.AddEffect(address, EffectKind.ChromaKey);
            Click(_clipFx);
            await Task.Delay(100);

            var scroll = _effectRack.ChainScroll;
            var viewport = InspectorViewport(scroll);
            var bar = scroll.GetVisualDescendants().OfType<ScrollBar>().Single(item => item.Name == "PART_VerticalScrollBar");
            var firstAmount = SliderNamed("Bloom amount");
            var mix = SliderNamed("Bloom Wet / dry");
            var toolbarPosition = catalogButton.TranslatePoint(default, _effectRack);
            Capture("effect-inspector-compact.png");
            Check(_inspector.SelectedIndex == 1 && FitsIn(catalogButton, _effectRack) && FitsIn(_effectRack.ChainActionsButton, _effectRack) &&
                FitsIn(firstAmount, viewport) && FitsIn(mix, viewport) && bar is { IsVisible: true, Bounds.Width: 16 },
                "Compact effect tab shows the toolbar and the first effect’s two main sliders with a visible scrollbar",
                $"Viewport {viewport.Bounds}, scroll {scroll.Offset}, amount {firstAmount.TranslatePoint(default, viewport)} {firstAmount.Bounds.Size}, " +
                $"mix {mix.TranslatePoint(default, viewport)} {mix.Bounds.Size}, toolbar {toolbarPosition}, scrollbar {bar.IsVisible} {bar.Bounds.Width}.");

            _effectRack.GetVisualDescendants().OfType<Expander>().First().IsExpanded = true;
            await Task.Delay(80);
            Check(FitsIn(mix, viewport), "Expanding named parameters keeps the first effect’s mix above them");
            var radius = SliderNamed("Bloom / Radius");
            Check(radius.Focus(NavigationMethod.Tab), "A named parameter accepts keyboard focus below the fold");
            await Task.Delay(60);
            var controls = radius.GetVisualParent()!.GetVisualDescendants().OfType<Button>()
                .Where(button => button.Content is "Learn" or "Drive").ToArray();
            Capture("effect-inspector-parameters-compact.png");
            Check(scroll.Offset.Y > 0 && catalogButton.TranslatePoint(default, _effectRack) == toolbarPosition &&
                FitsIn(radius, viewport) && radius.Bounds is { Width: >= 120, Height: >= 40 } && controls.Length == 2 &&
                controls.All(button => button.Bounds is { Width: >= 44, Height: >= 40 } && FitsIn(button, viewport)),
                "A focused parameter scrolls clear of the scrollbar with full-size Learn and Drive targets",
                $"Viewport {viewport.Bounds}, scroll {scroll.Offset}, radius {radius.TranslatePoint(default, viewport)} {radius.Bounds.Size}, " +
                string.Join(", ", controls.Select(button => $"{button.Content} {button.TranslatePoint(default, viewport)} {button.Bounds.Size}")));

            catalog.ShowAt(catalogButton);
            await Task.Delay(60);
            search.Text = "Invert";
            await Task.Delay(60);
            Click(catalogForm.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "+ Add")));
            await Task.Delay(100);
            Check(!catalog.IsOpen && clip.Effects.Count == 4 && clip.Effects[^1].Kind == EffectKind.Invert,
                "Filtered catalog adds the selected stage to the compact chain");
            var amount = SliderNamed("Invert amount");
            var newMix = SliderNamed("Invert Wet / dry");
            Check(amount.IsFocused && FitsIn(amount, viewport) && FitsIn(newMix, viewport),
                "Adding an effect to a long chain reveals and focuses its main sliders",
                $"Scroll {scroll.Offset}, open {catalog.IsOpen}, focused {amount.IsFocused}, " +
                $"amount {amount.TranslatePoint(default, viewport)} {amount.Bounds.Size}, mix {newMix.TranslatePoint(default, viewport)} {newMix.Bounds.Size}.");

            var actions = _effectRack.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == "Invert actions");
            var stageMenu = (MenuFlyout)actions.Flyout!;
            stageMenu.ShowAt(actions);
            await Task.Delay(60);
            var commands = stageMenu.Items.OfType<MenuItem>().ToArray();
            Check(commands.Length == 6 && commands.All(item => item.Bounds.Height >= 40) &&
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
            var ranges = _effectRack.GetVisualDescendants().OfType<Expander>().Single(e => Equals(e.Header, "Color ranges"));
            ranges.IsExpanded = true;
            await Task.Delay(60);
            var range = ranges.GetVisualDescendants().OfType<ComboBox>()
                .Single(c => AutomationProperties.GetName(c) == "HSL Color Mixer / Color range");
            var history = _engine.UndoCount;
            range.SelectedIndex = 3;
            Check(range.Focus(NavigationMethod.Tab), "The HSL range selector accepts keyboard focus");
            await Task.Delay(60);
            var green = SliderNamed("HSL Color Mixer / Green Saturation");
            Check(range.ItemCount == 8 && range.Bounds.Height >= 40 && FitsIn(range, viewport) &&
                green.Value == .5 && _engine.UndoCount == history &&
                ranges.GetVisualDescendants().OfType<Slider>().Count() == 4,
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
            search.Text = "";
            _engine.ReplaceEffects(address, originalEffects);
            _effectRack.SelectScope(EffectScope.Clip);
            _inspector.SelectedIndex = 0;
        }
    }
}
