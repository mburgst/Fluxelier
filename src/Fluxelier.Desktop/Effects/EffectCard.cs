using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

internal sealed partial class EffectRack
{
    /// <summary>A numeric parameter with everything that its row and its menu need.</summary>
    private sealed record Parameter(ControlTarget Target, string Name, ValueBar Bar, Button Animate, Button Mappings)
    {
        public ControlTarget Canonical { get; } = PerformanceTargets.Canonical(Target);
        public string? Status { get; set; }
        public string? Midi { get; set; }
    }

    /// <summary>One effect of the chain: on or off, its main control and, behind the arrow, everything else.</summary>
    private sealed class EffectCard : Border
    {
        private readonly EffectRack _rack;
        private readonly EffectAddress _address;
        private readonly EffectDefinition _effect;
        private readonly EffectDescriptor _descriptor;
        private readonly List<Parameter> _parameters = [];
        private readonly List<Action<EffectDefinition>> _refresh = [];
        private readonly List<Control> _editing = [];
        private readonly CheckBox _on = new() { MinWidth = 28, Width = 28, MinHeight = 34 };
        private readonly ToggleButton _expand = new() { Content = "Parameters" };
        private readonly StackPanel _body, _details = Ui.Stack();
        private readonly ValueBar _amount;
        private bool _editable = true;

        public Guid EffectId => _effect.Id;
        public Parameter? Find(string name) => _parameters.FirstOrDefault(parameter => parameter.Name == name);

        public bool Expanded { get => _expand.IsChecked == true; set => _expand.IsChecked = value; }

        public void FocusAmount()
        {
            this.BringIntoView();
            _amount.Focus(NavigationMethod.Tab);
        }

        public EffectCard(EffectRack rack, EffectDefinition effect, int index, int count, EffectAddress address)
        {
            (_rack, _effect, _address) = (rack, effect, address);
            _descriptor = EffectCatalog.Get(effect.Kind);
            if (effect.Isf is { } shader) _descriptor = _descriptor with { Name = shader.Name };
            Padding = new Thickness(8, 3, 8, 8);
            CornerRadius = new CornerRadius(5);
            Background = Ui.Brush(StudioColors.Surface);
            BorderBrush = Ui.Brush(StudioColors.Border);
            BorderThickness = new Thickness(1);

            AutomationProperties.SetName(_on, "Enable " + _descriptor.Name);
            _on.Maps(Target(ControlAction.EffectEnabled, null));
            ToolTip.SetTip(_on, "Effect on or off");
            _on.IsCheckedChanged += (_, _) =>
            {
                if (!rack._refreshing && _on.IsChecked != effect.Enabled) rack._engine.EditEffect(new(ControlAction.EffectEnabled, address.LayerId, EffectId: effect.Id));
            };
            var name = Ui.Text(_descriptor.Name, 13, bold: true);
            name.Background = Brushes.Transparent;
            name.Padding = new Thickness(0, 7);
            ToolTip.SetTip(name, _descriptor.Description + (count > 1 ? "\nDrag to change the order." : ""));
            name.DoubleTapped += (_, _) => Expanded = !Expanded;
            rack.WireDrag(name, this, index);
            var actions = Ui.WithIcon(new Button { Content = "•••", Flyout = Menu(index, count), Classes = { "quiet" } }, IconKind.More, IconRoom.IconOnly);
            Ui.BarToggle(_expand, IconKind.Chevron, IconRoom.IconOnly);
            _expand.Classes.Add("fold");
            foreach (var control in new ContentControl[] { actions, _expand }) (control.MinHeight, control.MinWidth, control.Padding) = (32, 30, default);
            AutomationProperties.SetName(actions, _descriptor.Name + " actions");
            AutomationProperties.SetName(_expand, _descriptor.Name + " parameters");
            _editing.AddRange([_on, actions]);
            var header = Ui.Columns("Auto,*,Auto,Auto", _on, name, actions, _expand);
            header.ColumnSpacing = 2;

            var amount = Number(_descriptor.Parameter, _descriptor.Name + " amount", _descriptor.Default, NeutralPoint(_descriptor.Parameter),
                effect.Kind == EffectKind.Transform ? value => $"{Math.Pow(4, 2 * (value - .5)) * 100:0.#}%" : null,
                ControlAction.EffectParameter, null, state => state.Amount, out _amount);
            _body = Ui.Stack(header, amount, _details);
            _body.Spacing = _details.Spacing = 4;
            Child = _body;
            if (effect.Isf is { FromGlsl: true } glsl)
            {
                var kind = glsl.NeedsImage ? "Image filter" : "Generator";
                var source = Ui.Text($"GLSL · {kind} · Saved in set", 12, StudioColors.Muted);
                ToolTip.SetTip(source, "The set contains this shader. Reimport to pick up changes to the original file.");
                _details.Children.Add(source);
            }
            AddParameters();
            AddInputs();
            _details.Children.Add(Number(effect.Kind == EffectKind.HandCutout ? "Opacity" : "Mix", _descriptor.Name + " mix", 1, 0, null,
                ControlAction.EffectMix, null, state => state.Mix, out _));
            if (effect.Kind != EffectKind.HandCutout) AddMixBlend(name);
            _details.IsVisible = false;
            _expand.IsCheckedChanged += (_, _) =>
            {
                _details.IsVisible = Expanded;
                _expand.RenderTransform = Expanded ? new RotateTransform(180) : null;
                ToolTip.SetTip(_expand, Expanded ? "Hide the parameters" : "Show all parameters");
            };
            ToolTip.SetTip(_expand, "Show all parameters");
        }

        private void AddMixBlend(TextBlock name)
        {
            var choice = new ComboBox
            {
                ItemsSource = BlendCatalog.EffectModes, HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 36
            };
            AutomationProperties.SetName(choice, _descriptor.Name + " mix blend");
            ToolTip.SetTip(choice, "Combine this effect with its input. Mix controls the strength. Normal uses the effect as is.");
            choice.SelectionChanged += (_, _) =>
            {
                if (_rack._refreshing || choice.SelectedItem is not BlendDescriptor selected ||
                    !ReferenceEquals(_rack._engine.FindEffect(_effect.Id), _effect)) return;
                _rack._engine.EndEditGroup();
                _rack._engine.SetEffectMixBlend(_effect.Id, selected.Mode);
            };
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            BlendMode? displayed = null;
            _refresh.Add(state =>
            {
                if (displayed == state.MixBlend) return;
                displayed = state.MixBlend;
                var entry = BlendCatalog.Get(state.MixBlend);
                choice.SelectedItem = entry;
                name.Text = entry.Mode == BlendMode.Normal ? _descriptor.Name : $"{_descriptor.Name} · {entry.Name}";
            });
            _editing.Add(choice);
            _details.Children.Add(Ui.Field("Mix blend", choice));
        }

        // "Gain · 50% = neutral" fills its bar from the middle, so the direction of the change is visible.
        private static double NeutralPoint(string label) => label.Contains("50% =", StringComparison.Ordinal) ? .5 : 0;

        private MenuFlyout Menu(int index, int count)
        {
            var engine = _rack._engine;
            var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
            MenuItem Add(string label, Action run, bool enabled = true)
            {
                var item = Ui.MenuAction(label, run);
                item.IsEnabled = enabled;
                menu.Items.Add(item);
                return item;
            }
            Add("Move up", () => engine.MoveEffect(_address, _effect.Id, -1), index > 0);
            Add("Move down", () => engine.MoveEffect(_address, _effect.Id, 1), index < count - 1);
            Add("Clone", () => engine.DuplicateEffect(_address, _effect.Id), count < EffectCatalog.MaxPerChain);
            Add("Copy", () => _rack.CopyEffect(_effect));
            Add("Reset", () => engine.ResetEffect(_effect.Id));
            menu.Items.Add(new Separator());
            Add("Learn MIDI or key for on/off", () => _rack._learn(Target(ControlAction.EffectEnabled, null)));
            menu.Items.Add(new Separator());
            Add("Remove effect", () => engine.RemoveEffect(_address, _effect.Id));
            return menu;
        }

        private ControlTarget Target(ControlAction action, string? key) =>
            new(action, _address.Scope == EffectScope.Master ? null : _address.LayerId, EffectId: _effect.Id, ParameterKey: key);

        private Control Number(string label, string name, double fallback, double origin, Func<double, string>? format, ControlAction action, string? key,
            Func<EffectDefinition, double> read, out ValueBar bar)
        {
            var target = Target(action, key);
            var engine = _rack._engine;
            var value = bar = new ValueBar(label.Split(" · 50%")[0], format) { DefaultValue = fallback, Origin = origin };
            AutomationProperties.SetName(value, name);
            var animate = Ui.WithIcon(Ui.Button("Animate " + name, () => { }, "quiet"), IconKind.Wave, IconRoom.IconOnly, 14);
            var mappings = Ui.WithIcon(Ui.Button("Show MIDI mappings for " + name, () => _rack.MidiMappingsRequested?.Invoke(PerformanceTargets.Canonical(target)), "quiet"), IconKind.Keys, IconRoom.IconOnly, 13);
            foreach (var button in new[] { animate, mappings }) (button.MinHeight, button.MinWidth, button.Width, button.Padding) = (30, 26, 26, default);
            mappings.IsVisible = false;
            ToolTip.SetTip(animate, "Let a wave, a curve, sound, the clip or a macro move this value");
            var parameter = new Parameter(target, name, value, animate, mappings);
            _parameters.Add(parameter);
            animate.Click += (_, _) => _rack.OpenAnimation(parameter);
            value.PropertyChanged += (_, change) =>
            {
                if (!_rack._refreshing && change.Property == RangeBase.ValueProperty) engine.EditEffect(target, value.Value);
            };
            value.Finished += engine.EndEditGroup;
            value.ContextRequested += (_, args) =>
            {
                _rack.OpenParameterMenu(parameter, args.TryGetPosition(value, out Point _));
                args.Handled = true;
            };
            ToolTip.SetTip(value, "Drag to change · Shift+drag for fine steps · Enter or double-click the number to type · Ctrl+click to reset · Right-click for MIDI and more");
            ToolTip.SetShowDelay(value, 1200);
            value.Maps(target);
            _editing.AddRange([value, animate]);
            _refresh.Add(state => value.Value = read(state));
            var row = Ui.Columns("*,Auto,Auto", value, mappings, animate);
            row.ColumnSpacing = 2;
            return row;
        }

        private Control Build(EffectParameterDescriptor parameter)
        {
            if (parameter.Type != EffectParameterType.Choice)
            {
                var control = Number(parameter.Label, _descriptor.Name + " / " + parameter.Label, parameter.Default, parameter.Minimum < 0 ? .5 : 0, parameter.Format,
                    ControlAction.EffectParameter, parameter.Key, state => state.Parameter(parameter.Key), out var bar);
                if (parameter.Maximum > parameter.Minimum)
                    bar.FromUnits = number => (number - parameter.Minimum) / (parameter.Maximum - parameter.Minimum);
                return control;
            }

            var target = Target(ControlAction.EffectParameter, parameter.Key);
            var choice = new ComboBox { ItemsSource = parameter.Choices, HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 34 };
            AutomationProperties.SetName(choice, _descriptor.Name + " / " + parameter.Label);
            choice.SelectionChanged += (_, _) =>
            {
                if (_rack._refreshing || choice.SelectedIndex < 0) return;
                _rack._engine.EndEditGroup();
                _rack._engine.EditEffect(target, choice.SelectedIndex / (double)(parameter.Choices!.Length - 1));
                _rack._engine.EndEditGroup();
            };
            choice.ContextRequested += (_, args) =>
            {
                _rack.OpenChoiceMenu(choice, target);
                args.Handled = true;
            };
            _refresh.Add(state => choice.SelectedIndex = (int)Math.Round(state.Parameter(parameter.Key) * (parameter.Choices!.Length - 1)));
            choice.Maps(target);
            _editing.Add(choice);
            var label = Ui.Text(parameter.Label, 12, StudioColors.Muted);
            ToolTip.SetTip(label, parameter.Label);
            var row = Ui.Columns("92,*", label, choice);
            row.Margin = new Thickness(8, 0, 0, 0);
            if (_effect.Kind == EffectKind.RetroPalette && parameter.Key == "palette") _refresh.Add(state => row.IsVisible = state.CustomPalette is null);
            return row;
        }

        private void AddParameters()
        {
            var parameters = EffectParameters.For(_effect);
            if (_effect.Kind == EffectKind.ColorCurves)
            {
                AddCurves();
                foreach (var parameter in parameters.Skip(ColorCurves.Parameters.Count)) _details.Children.Add(Build(parameter));
                return;
            }
            if (_effect.Kind == EffectKind.HslColorMixer)
            {
                AddColorRanges();
                return;
            }
            var colors = EffectColors.For(_effect);
            foreach (var parameter in parameters)
            {
                var color = colors.FirstOrDefault(field => field.Uses(parameter.Key));
                if (color?.Red == parameter.Key) _details.Children.Add(Swatch(color, [.. parameters.Where(entry => color.Uses(entry.Key))]));
                if (color is null) _details.Children.Add(Build(parameter));
            }
        }

        /// <summary>A color is one decision. Its three parts appear only for those who want to move them one by one.</summary>
        private StackPanel Swatch(EffectColorField field, EffectParameterDescriptor[] parts)
        {
            var swatch = new Border { Width = 34, Height = 18, CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1), BorderBrush = Ui.Brush(StudioColors.Muted) };
            var code = Ui.Text("", 12, StudioColors.Muted);
            var button = new Button { MinHeight = 34, Padding = new Thickness(8, 2), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = Ui.Columns("*,Auto,Auto", Ui.Text(field.Name, 12), code, swatch) };
            AutomationProperties.SetName(button, field.Name);
            ToolTip.SetTip(button, "Choose the color or take it from the picture");
            button.Click += (_, _) => _rack.OpenColor(button, _effect, field);
            _editing.Add(button);
            var sliders = Ui.Stack([.. parts.Select(Build)]);
            sliders.Spacing = 4;
            sliders.IsVisible = false;
            var parted = Ui.BarToggle(new ToggleButton { Content = "Red, green and blue of " + field.Name }, IconKind.Sliders, IconRoom.IconOnly);
            (parted.MinHeight, parted.MinWidth, parted.Width, parted.Padding) = (34, 30, 30, default);
            ToolTip.SetTip(parted, "Red, green and blue, for MIDI and animation");
            parted.IsCheckedChanged += (_, _) => sliders.IsVisible = parted.IsChecked == true;
            _refresh.Add(state =>
            {
                var color = RgbColor.FromEffect(state, field);
                swatch.Background = Ui.Brush(color.Hex);
                code.Text = color.Hex;
            });
            var row = Ui.Columns("*,Auto", button, parted);
            row.ColumnSpacing = 2;
            var block = Ui.Stack(row, sliders);
            block.Spacing = 4;
            return block;
        }

        private void AddCurves()
        {
            var channel = new ComboBox { ItemsSource = ColorCurves.Channels, SelectedIndex = 0, MinHeight = 34, HorizontalAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(channel, "Color curve channel");
            var graph = new CurveEditor();
            _editing.AddRange([channel, graph]);
            var current = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
            var editors = new Control?[ColorCurves.Channels.Count];
            void Show()
            {
                if (channel.SelectedItem is not string selected || channel.SelectedIndex < 0) return;
                current.Content = editors[channel.SelectedIndex] ??= Rows(Enumerable.Range(0, ColorCurves.PointCount)
                    .Select(point => EffectParameters.Get(_effect.Kind, ColorCurves.Key(selected, point))!));
                graph.Refresh(selected, _effect);
            }
            channel.SelectionChanged += (_, _) => Show();
            graph.Edited += (point, level) =>
            {
                if (channel.SelectedItem is string selected)
                    _rack._engine.EditEffect(new(ControlAction.EffectParameter, _address.LayerId, EffectId: _effect.Id, ParameterKey: ColorCurves.Key(selected, point)), level);
            };
            graph.EditFinished += _rack._engine.EndEditGroup;
            _refresh.Add(state => { if (channel.SelectedItem is string selected) graph.Refresh(selected, state); });
            Show();
            _details.Children.AddRange([channel, graph, current]);
        }

        private void AddColorRanges()
        {
            var bands = HslColorMixer.Bands;
            var range = new ComboBox { ItemsSource = bands, SelectedIndex = 0, MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(range, "HSL Color Mixer / Color range");
            _editing.Add(range);
            var editors = new Control?[bands.Length];
            var current = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
            void Show()
            {
                if (range.SelectedIndex >= 0) current.Content = editors[range.SelectedIndex] ??= Rows(bands[range.SelectedIndex].Parameters);
            }
            range.SelectionChanged += (_, _) => Show();
            Show();
            _details.Children.AddRange([range, current, Build(HslColorMixer.SkinProtection)]);
        }

        // The rows of a channel appear later than the card. They take over the present state and the edit lock at once.
        private StackPanel Rows(IEnumerable<EffectParameterDescriptor> parameters)
        {
            var known = (_refresh.Count, _editing.Count);
            var rows = Ui.Stack([.. parameters.Select(Build)]);
            rows.Spacing = 4;
            var refreshing = _rack._refreshing;
            _rack._refreshing = true;
            foreach (var refresh in _refresh.Skip(known.Item1)) refresh(_effect);
            _rack._refreshing = refreshing;
            foreach (var control in _editing.Skip(known.Item2)) control.IsEnabled = _editable;
            return rows;
        }

        /// <summary>Files, positions and generators that some effects need besides their numbers.</summary>
        private void AddInputs()
        {
            var engine = _rack._engine;
            var inputs = Ui.Stack();
            inputs.Spacing = 4;
            Button Command(string label, Action run, string? name = null)
            {
                var button = Ui.Button(label, run, "small");
                button.MinHeight = 34;
                button.HorizontalAlignment = HorizontalAlignment.Stretch;
                if (name is not null) AutomationProperties.SetName(button, name);
                _editing.Add(button);
                return button;
            }
            TextBlock Caption()
            {
                var caption = Ui.Text("", 11, StudioColors.Muted);
                caption.Margin = new Thickness(8, 2, 0, 0);
                return caption;
            }
            if (EffectGeometry.Supports(_effect.Kind)) inputs.Children.Add(Command("Position on the picture…", () => _rack.GeometryRequested?.Invoke(_effect)));
            if (EffectParameters.SupportsImageMask(_effect.Kind))
            {
                var name = Caption();
                var clear = Command("Clear", () => engine.SetEffectImageMask(_address, _effect, _effect.ImageMask, null), "Clear mask image");
                _refresh.Add(state =>
                {
                    name.Text = state.ImageMask?.Name ?? (_effect.Kind == EffectKind.ImageMask ? "Choose a PNG to activate the mask" : "Optional grade mask");
                    ToolTip.SetTip(name, state.ImageMask?.Name);
                    clear.IsVisible = state.ImageMask is not null;
                });
                inputs.Children.AddRange([name, Ui.Columns("*,Auto", Command("Choose PNG mask…", () => _rack.MaskRequested?.Invoke(_address, _effect)), clear)]);
            }
            if (_effect.Kind == EffectKind.Displacement)
            {
                var generators = new ComboBox { ItemsSource = DisplacementMap.Generators, PlaceholderText = "Generator map…", HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 34 };
                AutomationProperties.SetName(generators, "Displacement generator");
                generators.SelectionChanged += (_, _) =>
                {
                    if (!_rack._refreshing && generators.SelectedItem is string generator)
                        engine.SetEffectDisplacementMap(_address, _effect, _effect.DisplacementMap, new(null, generator));
                };
                _editing.Add(generators);
                var status = Caption();
                var clear = Command("Clear", () => engine.SetEffectDisplacementMap(_address, _effect, _effect.DisplacementMap, null), "Clear displacement map");
                _refresh.Add(state =>
                {
                    var map = state.DisplacementMap;
                    generators.SelectedItem = map?.Generator;
                    status.Text = map?.Image is { } image ? $"Map · {image.Name}" : "Choose an image or a generator as the map.";
                    status.IsVisible = map?.Generator is null;
                    ToolTip.SetTip(status, status.Text);
                    clear.IsVisible = map is not null;
                });
                inputs.Children.AddRange([status, Ui.Columns("*,Auto", Command("Choose map image…", () => _rack.DisplacementImageRequested?.Invoke(_address, _effect)), clear), generators]);
            }
            if (_effect.Kind == EffectKind.RetroPalette)
            {
                var name = Caption();
                var system = Command("Use system palette", () => engine.SetEffectRetroPalette(_address, _effect, _effect.CustomPalette, null));
                _refresh.Add(state =>
                {
                    name.IsVisible = system.IsVisible = state.CustomPalette is not null;
                    name.Text = state.CustomPalette?.Name;
                    ToolTip.SetTip(name, state.CustomPalette?.Name);
                });
                inputs.Children.AddRange([name, Ui.Columns("*,Auto", Command("Custom palette…", () => _rack.CustomPaletteRequested?.Invoke(_address, _effect)), system)]);
            }
            if (_effect.Kind == EffectKind.CubeLut)
            {
                var name = Caption();
                var clear = Command("Clear", () => engine.SetEffectLut(_address, _effect, _effect.Lut, null), "Clear 3D LUT");
                _refresh.Add(state =>
                {
                    name.Text = state.Lut is { } lut ? $"{lut.Name} · {lut.Size}³" : "Choose a 3D .cube table";
                    ToolTip.SetTip(name, state.Lut?.Name);
                    clear.IsVisible = state.Lut is not null;
                });
                inputs.Children.AddRange([name, Ui.Columns("*,Auto", Command("Choose .cube…", () => _rack.LutRequested?.Invoke(_address, _effect)), clear)]);
            }
            if (inputs.Children.Count == 0) return;
            // Without its file such an effect does nothing, so the choice stays outside the folded part.
            if (_effect.Kind is EffectKind.ImageMask or EffectKind.CubeLut or EffectKind.Displacement or EffectKind.RetroPalette) _body.Children.Insert(2, inputs);
            else _details.Children.Add(inputs);
        }

        public void Refresh(bool editable)
        {
            if (_editable != editable)
            {
                _editable = editable;
                foreach (var control in _editing) control.IsEnabled = editable;
            }
            _on.IsChecked = _effect.Enabled;
            foreach (var refresh in _refresh) refresh(_effect);
            _body.Opacity = _effect.Enabled ? 1 : .55;
        }

        public void RefreshDrivers(PerformanceFrame frame)
        {
            if (!IsEffectivelyVisible) return;
            foreach (var parameter in _parameters)
                if (parameter.Bar.IsEffectivelyVisible) _rack.RefreshDriver(parameter, frame);
        }
    }
}
