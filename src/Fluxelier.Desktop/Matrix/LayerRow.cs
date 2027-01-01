using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    /// <summary>One layer of the matrix: its name, its switches and its opacity on the left, its clips beside them.</summary>
    private sealed class LayerRow
    {
        private const double TileHeight = 104, CompactTileHeight = 74, NarrowTile = 92;
        private static readonly IBrush TileCaption = Ui.Brush(StudioColors.Recessed);
        private static readonly IBrush TileSelected = Ui.Brush("#2F3C46");
        private static readonly IBrush TileActive = Ui.Brush("#26301F");
        private static readonly IBrush TileDrop = Ui.Brush("#433322");
        private static readonly IBrush TileEmpty = Ui.Brush("#1A1916");
        private static readonly IBrush TileOutline = Ui.Brush("#4B443A");
        private static readonly IBrush TileEmptyOutline = Ui.Brush("#2C2A26");
        private static readonly IBrush TileChip = Ui.Brush("#D9141311");
        private static readonly IBrush TileSelection = Ui.Brush(StudioColors.Selection);
        private static readonly IBrush TileLive = Ui.Brush(StudioColors.Live);
        private static readonly IBrush TileQueued = Ui.Brush(StudioColors.Pending);
        private static readonly IBrush TileMuted = Ui.Brush(StudioColors.Danger);
        private static readonly IBrush TileText = Ui.Brush(StudioColors.Text);
        private static readonly IBrush TileSecondary = Ui.Brush(StudioColors.Muted);
        private static readonly IReadOnlyDictionary<int, IBrush> PadLabelBrushes =
            PadColors.Choices.ToDictionary(pad => pad.Midi, pad => CreatePadLabelBrush(pad.Hex));
        private static readonly IBrush DefaultPadLabelBrush = CreatePadLabelBrush(PadColors.Hex(-1));

        private readonly MainWindow _host;
        private readonly LayerState _layer;
        private readonly int _rowIndex;
        private readonly MatrixClipStrip _strip = new();
        private readonly ClipTile[] _clips = new ClipTile[MatrixColumns + 1];
        private readonly TileView[] _views = new TileView[MatrixColumns + 1];
        private readonly TileLook[] _looks = new TileLook[MatrixColumns + 1];
        private readonly ValueBar _opacity;
        private readonly Button _mute, _solo, _stop, _fx;
        private readonly Grid _title;
        private readonly StackPanel _head, _notes;
        private readonly TextBlock _note = Ui.Text("", 9, StudioColors.Pending, true);
        private readonly TextBlock _muted = Ui.Text("MUTED", 10, StudioColors.Danger, true);
        private readonly TextBlock _name, _number;
        public Button Collapse { get; }
        private readonly Border _selectedMark = new() { Width = 3, CornerRadius = new CornerRadius(2), Background = Ui.Brush(StudioColors.Accent), HorizontalAlignment = HorizontalAlignment.Left, IsVisible = false };
        private ClipDefinition? _autopilotNext;
        private int _progressTile = -1;
        public Border Container { get; }
        public Control ClipStrip => _strip;

        /// <summary>The parts of a tile that change.</summary>
        private sealed class TileView
        {
            public readonly TextBlock Badge = Ui.Text("", 9, bold: true), Name = Ui.Text("", 11, StudioColors.Text, bold: true),
                State = Ui.Text("", 10, bold: true), Left = Ui.Text("", 10, bold: true),
                Follows = Ui.Text("", 10, StudioColors.Pending, bold: true), Beats = Ui.Text("", 10, StudioColors.Pending, bold: true), Group = Ui.Text("", 10, StudioColors.Text, true),
                Effects = Ui.Text("FX", 9, StudioColors.Muted, true), DropLabel = Ui.Text("", 11, StudioColors.Pending, true);
            public readonly Border BadgeChip, StateChip, FollowsChip, SelectedChip, DropChip, Caption, GroupMarker, GroupDraft, Outline, Progress, ProgressTrack;
            public readonly Image Poster = new() { Stretch = Stretch.UniformToFill };
            public readonly Panel Picture;
            public readonly Border Plus = new()
            {
                Classes = { "plus" }, Child = new Icon(IconKind.Add, 18),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            public readonly ScaleTransform Played = new(0, 1);
            public readonly Control Content;

            public TileView()
            {
                RenderOptions.SetBitmapInterpolationMode(Poster, BitmapInterpolationMode.HighQuality);
                DropChip = Chip(DropLabel, HorizontalAlignment.Center, VerticalAlignment.Center);
                DropChip.IsVisible = false;
                BadgeChip = Chip(Badge, HorizontalAlignment.Left, VerticalAlignment.Top);
                SelectedChip = Chip(Ui.Text("✓", 10, StudioColors.Selection, bold: true), HorizontalAlignment.Right, VerticalAlignment.Top);
                StateChip = Chip(Pair(State, Left), HorizontalAlignment.Left, VerticalAlignment.Bottom);
                FollowsChip = Chip(Pair(Follows, Beats), HorizontalAlignment.Left, VerticalAlignment.Bottom);
                Progress = new Border { Height = 3, VerticalAlignment = VerticalAlignment.Bottom, RenderTransformOrigin = new RelativePoint(0, .5, RelativeUnit.Relative), RenderTransform = Played };
                ProgressTrack = new Border { Height = 3, VerticalAlignment = VerticalAlignment.Bottom, Background = TileChip, IsVisible = false, Child = Progress };
                var chips = Ui.Stack(FollowsChip, StateChip);
                chips.Spacing = 2;
                chips.VerticalAlignment = VerticalAlignment.Bottom;
                chips.Margin = new Thickness(0, 0, 0, 5);
                Picture = new Panel { ClipToBounds = true, Children = { Poster, BadgeChip, SelectedChip, chips, ProgressTrack } };
                GroupMarker = new Border { Name = "MatrixClipGroupMarker", IsVisible = false, BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(4, 0, 0, 0), Child = Group };
                Name.MaxLines = 1;
                var caption = Ui.Stack(GroupMarker, Ui.Columns("*,Auto", Name, Effects));
                caption.Spacing = 0;
                Caption = new Border { Padding = new Thickness(5, 2, 5, 3), Child = caption };
                Outline = new Border { BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(3), IsVisible = false };
                GroupDraft = new Border
                {
                    Name = "MatrixClipGroupDraft", IsVisible = false, BorderBrush = Ui.Brush(StudioColors.Selection),
                    BorderThickness = new Thickness(2), Background = Ui.Brush("#14B5C7D9"), CornerRadius = new CornerRadius(3),
                    Child = new Border { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                        Background = Ui.Brush(StudioColors.Recessed), Padding = new Thickness(4, 2), Child = Ui.Text("✓", 11, StudioColors.Selection, true) }
                };
                var parts = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
                Ui.Place(parts, Picture, 0);
                Ui.Place(parts, Caption, 0, 1);
                Content = new Border
                {
                    CornerRadius = new CornerRadius(3), ClipToBounds = true, IsHitTestVisible = false,
                    Child = new Panel { Children = { parts, Plus, Outline, GroupDraft, DropChip } }
                };
            }

            private static Control Pair(TextBlock word, TextBlock number)
            {
                var row = Ui.Row(word, number);
                row.Spacing = 4;
                return row;
            }

            private static Border Chip(Control text, HorizontalAlignment horizontal, VerticalAlignment vertical) => new()
            {
                Background = TileChip, CornerRadius = new CornerRadius(3), Padding = new Thickness(4, 1), Margin = new Thickness(3, 3, 3, 0),
                HorizontalAlignment = horizontal, VerticalAlignment = vertical, Child = text
            };
        }

        public LayerRow(MainWindow host, LayerState layer, int index)
        {
            _host = host; _layer = layer; _rowIndex = index;
            var name = host._engine.Project.NameOf(layer);
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(MatrixRowColumns), ColumnSpacing = 8, MinHeight = 50 };
            _number = Ui.Text($"{index + 1:00}", 11, StudioColors.Muted, true);
            Collapse = Ui.Button($"▾ {index + 1:00}", () =>
            {
                if (layer.LayerGroupId is { } id) host.SetGroupFold(id, true);
            }, "small");
            Collapse.MinHeight = 22;
            Collapse.Padding = new Thickness(3, 0);
            Collapse.FontSize = 11;
            Collapse.IsVisible = false;
            var label = Ui.Button(layer.Name, () => host.Select(layer.Id, layer.ActiveSlot ?? 0, false), "small");
            label.Padding = new Thickness(2, 0);
            label.MinHeight = 22;
            label.Background = Brushes.Transparent;
            label.BorderThickness = new Thickness(0);
            label.HorizontalAlignment = HorizontalAlignment.Stretch;
            label.HorizontalContentAlignment = HorizontalAlignment.Left;
            label.Content = _name = Ui.Text(name, 12);
            AutomationProperties.SetName(label, layer.Name);
            ToolTip.SetTip(label, name + "\nRight-click for layer commands · drag to change the order");
            label.DoubleTapped += (_, _) => { host.Select(layer.Id, layer.ActiveSlot ?? 0, false); _ = host.RenameSelection(true); };
            _mute = Strip(Ui.Button("M", () => host._engine.ToggleMute(layer.Id)), "Mute layer");
            _solo = Strip(Ui.Button("S", () => host._engine.ToggleSolo(layer.Id)), "Solo · hides all layers without solo");
            _stop = Strip(Ui.WithIcon(Ui.Button("Stop", () => host._engine.Execute(new(ControlAction.StopLayer, layer.Id))), IconKind.Stop, IconRoom.IconOnly, 11), "Stop layer");
            _fx = Strip(Ui.Button("FX", () => { host.Select(layer.Id, layer.ActiveSlot ?? 0, false); host.OpenEffectInspector(EffectScope.Layer); }), "Layer effects");
            AutomationProperties.SetName(_stop, $"Stop {layer.Name}");
            AutomationProperties.SetName(_fx, $"{layer.Name} effects");
            _mute.Maps(new ControlTarget(ControlAction.MuteLayer, layer.Id));
            _solo.Maps(new ControlTarget(ControlAction.SoloLayer, layer.Id));
            _stop.Maps(new ControlTarget(ControlAction.StopLayer, layer.Id));
            // Feeds have screens of their own, so there is nothing to compare them with.
            var actions = host.IsPresentationSet ? Ui.Columns("*,*,*", _mute, _stop, _fx) : Ui.Columns("*,*,*,*", _mute, _solo, _stop, _fx);
            actions.ColumnSpacing = 3;
            // The free area beside the text also has to react to the pointer.
            _title = Ui.Columns("Auto,*,Auto", new Panel { Children = { _number, Collapse } }, label);
            _title.Background = Brushes.Transparent;
            _title.ColumnSpacing = 4;
            host.WireLayerDrag(_title, layer.Id);
            _opacity = new ValueBar("Opacity") { Value = layer.Opacity, DefaultValue = 1, Quiet = true };
            _opacity.PropertyChanged += (_, args) => { if (!host._updating && args.Property == Slider.ValueProperty) host._engine.Execute(new(ControlAction.LayerOpacity, layer.Id), _opacity.Value); };
            AutomationProperties.SetName(_opacity, layer.Name + " opacity");
            _opacity.Maps(new ControlTarget(ControlAction.LayerOpacity, layer.Id));
            _notes = Ui.Row(_muted, _note);
            _notes.Spacing = 6;
            _head = Ui.Stack(_title, actions, _opacity, _notes);
            var head = new Panel { Background = Brushes.Transparent, Children = { _head } };
            head.PointerReleased += (_, args) =>
            {
                if (args.InitialPressMouseButton == MouseButton.Right && host.OpenLayerMenu(head, layer.Id)) args.Handled = true;
            };
            label.KeyDown += (_, args) =>
            {
                if (args.Key != Key.Apps && (args.Key != Key.F10 || args.KeyModifiers != KeyModifiers.Shift) || !host.OpenLayerMenu(label, layer.Id, keyboard: true)) return;
                args.Handled = true;
            };
            Ui.Place(grid, head, 0);

            for (var i = 0; i < _clips.Length; i++)
            {
                var view = _views[i] = new TileView();
                var button = new ClipTile(host, layer.Id, i)
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(0),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
                    Content = view.Content
                };
                button.Classes.Add("clipTile");
                button.Maps(() => button.Slot < layer.Clips.Count ? new(ControlAction.LaunchClip, layer.Id, button.Slot) : null);
                host.WireDropTarget(button, layer.Id, () => button.Slot);
                _clips[i] = button; _strip.Children.Add(button);
            }
            _strip.SizeChanged += (_, _) => FitText();
            SetThumbnailOpacity(host._boothMode ? BoothThumbnailOpacity : NormalThumbnailOpacity);
            Ui.Place(grid, _strip, 1);

            Container = new Border
            {
                Background = Ui.Brush(StudioColors.Surface), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1),
                Child = new Panel { Children = { _selectedMark, new Border { Padding = new Thickness(6), Child = grid } } }
            };
            host.WireDropTarget(Container, layer.Id, () => layer.Clips.FindLastIndex(c => c is not null) + 1);
            SetTileDensity(host._compactMatrix.IsChecked);
        }

        private static Button Strip(Button button, string tip)
        {
            button.Classes.Add("strip");
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            ToolTip.SetTip(button, tip);
            return button;
        }

        public ClipTile? FindTile(int slot) => _clips.FirstOrDefault(tile => tile.IsVisible && tile.Slot == slot);

        public ClipTile? TileAt(Point point) => new Rect(_strip.Bounds.Size).Contains(point)
            ? _clips.FirstOrDefault(tile => tile.IsVisible && tile.Bounds.Contains(point)) : null;

        public void SetViewport(int first, int count, double fraction)
        {
            _strip.SetFraction(fraction);
            for (var i = 0; i < _clips.Length; i++)
            {
                _clips[i].SetSlot(first + i);
                _clips[i].IsVisible = i < count;
            }
        }

        public void SetThumbnailOpacity(double opacity)
        {
            foreach (var view in _views) view.Poster.Opacity = opacity;
        }

        public void SetTileDensity(bool compact)
        {
            foreach (var tile in _clips) tile.Height = compact ? CompactTileHeight : TileHeight;
            foreach (var button in new[] { _mute, _solo, _stop, _fx }) button.MinHeight = compact ? 26 : 33;
            _opacity.Height = _opacity.MinHeight = compact ? 20 : 26;
            _title.Height = compact ? 22 : 24;
            _head.Spacing = compact ? 2 : 3;
            // A low row has no line of its own for the notes.
            _head.Children.Remove(_notes);
            _title.Children.Remove(_notes);
            if (compact) Ui.Place(_title, _notes, 2); else _head.Children.Add(_notes);
            RefreshVisibility(_host._engine.Project);
        }

        // Narrow tiles use a second line for the name, because one line would only show its first letters.
        private void FitText()
        {
            var narrow = MatrixColumnWidth(_strip.Bounds.Width) < NarrowTile;
            foreach (var view in _views)
            {
                view.Name.MaxLines = narrow ? 2 : 1;
                view.Name.TextWrapping = narrow && view.Name.Text?.Any(char.IsWhiteSpace) == true ? TextWrapping.WrapWithOverflow : TextWrapping.NoWrap;
                view.Effects.Opacity = narrow ? 0 : 1;
                view.Effects.Width = narrow ? 0 : double.NaN;
                foreach (var chip in new[] { view.BadgeChip, view.StateChip, view.FollowsChip, view.SelectedChip })
                {
                    chip.Padding = new Thickness(narrow ? 2 : 4, 1);
                    chip.Margin = narrow ? new Thickness(1, 2, 1, 0) : new Thickness(3, 3, 3, 0);
                }
                view.State.FontSize = view.Follows.FontSize = narrow ? 9 : 10;
            }
        }

        public void RefreshDrivenOpacity(PerformanceFrame frame)
        {
            var target = new ControlTarget(ControlAction.LayerOpacity, _layer.Id);
            var driven = _host._engine.IsDriven(target);
            _opacity.ShowLive(driven ? frame.Read(target, _layer.Opacity) : null);
            var tip = "Opacity of the layer" + (driven ? "\nMoved by " + _host._engine.DriverStatus(target) : "");
            if (!Equals(ToolTip.GetTip(_opacity), tip)) ToolTip.SetTip(_opacity, tip);
        }

        public void Refresh()
        {
            _opacity.Value = _layer.Opacity;
            RefreshNote();
            var project = _host._engine.Project;
            var stack = _host.IsPresentationSet ? null : project.LayerGroupFor(_layer.LayerGroupId);
            Collapse.IsVisible = stack is not null;
            _number.IsVisible = stack is null;
            if (stack is not null)
            {
                var action = $"Collapse group · {stack.Name}";
                if (AutomationProperties.GetName(Collapse) != action)
                {
                    AutomationProperties.SetName(Collapse, action);
                    ToolTip.SetTip(Collapse, action + "\nCollapse in the matrix only · playback continues");
                }
            }
            _name.Text = stack is null ? project.NameOf(_layer) : $"{_layer.Name} · {stack.Name}";
            ToolTip.SetTip(_name, _name.Text);
            RefreshVisibility(project);
            _mute.Classes.Set("muted", _layer.Muted);
            _solo.Classes.Set("solo", _layer.Solo);
            AutomationProperties.SetName(_mute, $"{(_layer.Muted ? "Unmute" : "Mute")} {_layer.Name}");
            AutomationProperties.SetName(_solo, $"{(_layer.Solo ? "End solo of" : "Solo")} {_layer.Name}");
            _fx.Content = _layer.Effects.Count > 0 ? $"{_layer.Effects.Count} FX" : "FX";
            _fx.Classes.Set("effects", _layer.EffectsEnabled && _layer.Effects.Any(e => e.Enabled && e.Mix > 0));
            ToolTip.SetTip(_fx, "Layer effects · applied to every clip" + (_layer.EffectsEnabled ? "" : " · chain bypassed"));
            var current = _host._selectedLayer == _layer.Id;
            _selectedMark.IsVisible = current;
            _name.FontWeight = current ? FontWeight.SemiBold : FontWeight.Normal;
            Container.BorderBrush = Ui.Brush(_host._dropLayer == _layer.Id ? StudioColors.Accent : StudioColors.Border);
            RefreshSlots();
        }

        private void RefreshVisibility(MixerProject project)
        {
            _muted.IsVisible = project.Hides(_layer);
            if (!_muted.IsVisible) return;
            var (label, reason) = HiddenReason(project);
            _muted.Text = _host._compactMatrix.IsChecked && !_layer.Muted ? "HIDDEN" : label;
            if (!Equals(ToolTip.GetTip(_muted), reason)) ToolTip.SetTip(_muted, reason);
        }

        // Project.Hides determines visibility. Explain which control needs attention on a hidden row.
        private (string Label, string Reason) HiddenReason(MixerProject project)
        {
            if (_layer.Muted) return ("MUTED", "Unmute this layer to include it in the mix.");
            for (var group = project.LayerGroupFor(_layer.LayerGroupId); group is not null; group = project.LayerGroupFor(group.ParentId))
            {
                if (group.Muted) return ("GROUP MUTED", $"Group {group.Name} is muted.");
                if (group.Opacity <= 0) return ("GROUP AT 0%", $"Group {group.Name} has zero opacity.");
            }
            return ("HIDDEN BY SOLO", "Solo is active on another layer or group. Use Clear all solos above the layers.");
        }

        /// <summary>What the operator should know about the row besides its clips.</summary>
        private void RefreshNote()
        {
            string text;
            string? tip;
            if (_host.IsPresentationSet)
            {
                var state = _host._engine.ReadPlaylist(_layer.Id);
                text = state.Phase is PlaylistPhase.Preparing or PlaylistPhase.Waiting or PlaylistPhase.Blocked or PlaylistPhase.Scheduled
                    ? state.Phase.ToString().ToUpperInvariant() : "";
                tip = state.Phase == PlaylistPhase.Scheduled ? PlaylistWindow.ScheduleNote(state) : state.Error ?? state.Next?.Name;
            }
            else if (_host._engine.AutopilotRunning && _layer.Clips.Any(clip => clip is not null) && !(_layer.IgnoreColumnLaunch && _host._engine.Project.Autopilot.WholeColumns))
                (text, tip) = AutopilotNote(_host._engine.ReadAutopilot(_layer.Id));
            else (text, tip) = (_layer.IgnoreColumnLaunch ? "COLUMN PROTECTED" : "", null);
            if (_note.Text != text) _note.Text = text;
            _note.IsVisible = text.Length > 0;
            if (!Equals(ToolTip.GetTip(_note), tip)) ToolTip.SetTip(_note, tip);
        }

        public void RefreshAutopilot()
        {
            RefreshNote();
            if (!ReferenceEquals(_autopilotNext, _host._engine.ReadAutopilot(_layer.Id).Next)) RefreshSlots();
        }

        /// <summary>Everything a tile shows. Most refreshes change none or one of the visible tiles, and building its texts is the expensive part.</summary>
        private readonly record struct TileLook(int Slot, Guid? Clip, string? Name, SourceKind Kind, string? Source, int Pad, ClipPlayback? Playback,
            ClipTrigger Trigger, bool SkipAutopilot, bool SkipColumn, bool HasEffects, string? State, IBrush? StateBrush, string? Follows, bool Selected, bool Current, string? DropLabel, bool Cut,
            bool Picked, MatrixClipGroup? Group, MatrixAreaGroup? Area, string? Input, string? Error, bool Selecting, bool Playlist, bool Locked, bool Grouping)
        {
            public bool Drop => DropLabel is not null;
        }

        public void RefreshSlots()
        {
            var project = _host._engine.Project;
            var hidden = project.Hides(_layer);
            var activeState = _host.ActiveTileLabel(_layer, hidden);
            var activeBrush = hidden ? TileMuted : activeState is "WAIT" or "OFFLINE" ? TileQueued : _layer.Paused ? TileText : TileLive;
            var playlist = _host.IsPresentationSet;
            var run = playlist ? _host._engine.ReadPlaylist(_layer.Id) : default;
            var queued = playlist ? null : _host._engine.QueuedFor(_layer.Id)?.ClipId;
            _autopilotNext = _host._engine.ReadAutopilot(_layer.Id).Next;
            var next = playlist ? (run.Phase != PlaylistPhase.Stopped && run.Next?.Id != run.Current?.Id ? run.Next?.Id : null) : _autopilotNext?.Id;
            for (var i = 0; i < _clips.Length; i++)
            {
                if (!_clips[i].IsVisible) continue;
                var slot = _clips[i].Slot;
                var clip = slot < _layer.Clips.Count ? _layer.Clips[slot] : null;
                var active = _layer.ActiveSlot == slot;
                RefreshTile(i, new(slot, clip?.Id, clip?.Name, clip?.Kind ?? default, clip?.Source, clip?.PadColor ?? -1, clip?.Playback,
                    clip?.Trigger ?? default, clip?.SkipAutopilot == true, !playlist && clip?.IgnoreColumnLaunch == true,
                    clip?.Effects.Count > 0, active ? activeState : null, active ? activeBrush : null,
                    clip is null ? null : queued == clip.Id ? "QUEUED" : queued is null && next == clip.Id ? "NEXT" : null,
                    clip is not null && _host._selection.LayerId == _layer.Id && _host._selection.Ids.Contains(clip.Id),
                    _host._selectedLayer == _layer.Id && _host._selectedSlot == slot,
                    _host._dropLayer == _layer.Id && _host._dropSlot == slot ? _host._dropLabel : null,
                    clip is not null && _host._cutClips?.Ids.Contains(clip.Id) == true,
                    clip is not null && _host._matrixGroupPicks.Contains(clip.Id),
                    clip is null ? null : _host._clipGroupsById.GetValueOrDefault(clip.Id), _host._areaGroupsByCell.GetValueOrDefault((_rowIndex, slot)),
                    active && clip?.Kind.IsLiveInput() == true ? _host._media.LiveInputStatus(_layer.Id) : null,
                    clip is null ? null : _host._thumbnails.ErrorFor(clip.Id),
                    _host._selectionMode, playlist, _host._engine.PerformanceLocked, _host._directGroupKind is not null), clip);
            }
            RefreshThumbnails();
            RefreshTime();
        }

        private void RefreshTile(int index, TileLook look, ClipDefinition? clip)
        {
            if (_looks[index] == look) return;
            _looks[index] = look;
            var button = _clips[index];
            var view = _views[index];
            var empty = clip is null;
            button.Background = look.Drop ? TileDrop : empty ? TileEmpty : TileCaption;
            button.BorderBrush = empty ? TileEmptyOutline : TileOutline;
            button.Opacity = look.Cut ? .55 : 1;
            button.Classes.Set("empty", empty);
            view.Plus.IsVisible = empty && !look.Locked && !look.Drop;
            view.DropLabel.Text = look.DropLabel ?? "";
            view.DropChip.IsVisible = look.Drop;
            view.Picture.IsVisible = view.Caption.IsVisible = !empty;
            // The outline tells what a tile does, the color of its caption what is selected. A tile can be both.
            var outline = look.Drop || look.Follows is not null ? TileQueued : look.StateBrush ?? (look.Current || look.Selected ? TileSelection : null);
            view.Outline.BorderBrush = outline;
            view.Outline.IsVisible = outline is not null;
            view.Caption.Background = look.Drop ? TileDrop : look.Selected ? TileSelected : look.State is not null ? TileActive : TileCaption;
            view.SelectedChip.IsVisible = look.Selected;
            var type = empty ? "" : ClipPresentation.TypeLabel(clip!);
            if (!empty)
            {
                var badge = look.Trigger switch
                {
                    ClipTrigger.Hold when !look.Playlist => "HOLD",
                    ClipTrigger.Toggle when !look.Playlist => "ON/OFF",
                    _ => clip!.Kind switch { SourceKind.Generator => "GEN", SourceKind.LiveCapture => "INPUT", SourceKind.Spout => "SPOUT", _ => type }
                };
                view.Badge.Text = look.SkipColumn ? "⊘ " + badge : badge;
                view.Badge.Foreground = PadLabelBrushes.GetValueOrDefault(clip!.PadColor, DefaultPadLabelBrush);
            }
            view.State.Text = look.State ?? "";
            view.State.Foreground = look.StateBrush ?? TileText;
            view.StateChip.IsVisible = look.State is not null;
            view.Follows.Text = look.Follows ?? "";
            view.Beats.Text = "";
            view.FollowsChip.IsVisible = look.Follows is not null;
            view.Effects.IsVisible = look.HasEffects;
            var name = look.Name ?? "";
            if (view.Name.Text != name)
            {
                view.Name.Text = name;
                FitText();
            }
            view.GroupDraft.IsVisible = look.Picked;
            view.GroupMarker.Tag = look.Group;
            view.GroupMarker.IsVisible = look.Group is not null;
            if (look.Group is { } group)
            {
                view.GroupMarker.BorderBrush = Ui.Brush(group.Color);
                view.Group.Text = group.Name;
            }

            AutomationProperties.SetName(button, $"{_layer.Name}, slot {look.Slot + 1:00}, {clip?.Name ?? "empty"}"
                + (look.State is { } state ? $", {state.ToLowerInvariant()}" : "") + (look.Follows is { } follows ? ", " + follows.ToLowerInvariant() : "")
                + (look.Selected ? ", selected" : "") + (look.Cut ? ", cut" : "") + (look.Picked ? ", picked for group" : ""));
            var action = look.Selecting ? "Toggle selection"
                : look.Playlist && clip is not null && !PlaylistSettings.Supports(clip.Kind) ? "Select a media slide to play"
                : look.Playlist ? "Play feed from this slide" : look.Trigger switch
                {
                    ClipTrigger.Hold => "Runs while you hold it down", ClipTrigger.Toggle => "Start or stop the clip", _ => "Launch clip"
                };
            var notes = (look.SkipColumn ? "\n⊘ Skipped on column launches" : "") +
                (look.SkipAutopilot && !look.Playlist ? "\nLeft out of the autopilot" : "") + (look.Area is null ? "" : $"\nArea · {look.Area.Name}") +
                (look.Group is null ? "" : $"\nClip group · {look.Group.Name}");
            var menuHelp = look.Locked || look.Playlist || look.Grouping ? "" : " Shift+F10 opens the menu.";
            AutomationProperties.SetHelpText(button,
                (clip is null ? (look.Locked ? "Empty slot. Edits locked." : "Empty slot. Paste or drop media here.") : $"{action} with Enter or Space.") + menuHelp + (clip is not null && !look.Locked ? " Drag to move. Ctrl-drag to copy." : "") + notes);
            if (clip is null)
            {
                ToolTip.SetTip(button, $"Slot {look.Slot + 1} · " + (look.Locked ? "Edits locked" : "Press + or drop files here") + notes);
                return;
            }
            if (look.Error is not null)
            {
                ToolTip.SetTip(button, $"{clip.Name}\nPreview unavailable: {look.Error}\nClick to try playback. Preview shows the source without effects." + notes);
                return;
            }
            var origin = look.Input ?? (clip.Kind == SourceKind.LiveCapture ? "Windows video device" : clip.Source);
            var range = ClipPlayback.Supports(clip.Kind) ? (look.Playlist ? "" : clip.Playback.ModeLabel + " · ") + clip.Playback.RangeLabel : "";
            ToolTip.SetTip(button, $"{type} · {clip.Name}\n{origin}\n{range}\n{action} · Ctrl/Shift-click: select" +
                (look.Locked ? "" : "\nDrag to move · Ctrl-drag to copy · Drag near the top or bottom to scroll") + notes);
        }

        /// <summary>The time that is left of the running pass and the beats until a queued start. Called several times per second.</summary>
        public void RefreshTime()
        {
            var tile = _layer.ActiveSlot is { } active ? Array.FindIndex(_clips, clip => clip.IsVisible && clip.Slot == active) : -1;
            if (_progressTile != tile && _progressTile >= 0) _views[_progressTile].ProgressTrack.IsVisible = false;
            _progressTile = tile;
            var narrow = MatrixColumnWidth(_strip.Bounds.Width) < NarrowTile;
            if (tile >= 0 && _looks[tile] is { State: { } state } look)
            {
                var view = _views[tile];
                var time = _host._media.PassTime(_layer);
                view.ProgressTrack.IsVisible = time is not null;
                if (time is { Length: > 0 } pass)
                {
                    view.Played.ScaleX = Math.Clamp(1 - pass.Remaining / pass.Length, 0, 1);
                    if (!ReferenceEquals(view.Progress.Background, look.StateBrush)) view.Progress.Background = look.StateBrush;
                }
                // The numbers of a very short loop would only flicker.
                var left = time is { Length: >= 2 } known ? Countdown(known.Remaining) : "";
                if (view.Left.Text != left) view.Left.Text = left;
                if (!ReferenceEquals(view.Left.Foreground, look.StateBrush)) view.Left.Foreground = look.StateBrush;
                // A narrow tile has room for one of them.
                view.Left.IsVisible = left.Length > 0 && (!narrow || state == "LIVE");
                view.State.IsVisible = !narrow || state != "LIVE" || left.Length == 0;
            }
            if (_host._engine.QueuedFor(_layer.Id) is { } queued)
                for (var i = 0; i < _clips.Length; i++)
                    if (_clips[i].IsVisible && _looks[i] is { Follows: "QUEUED" })
                    {
                        var beats = narrow ? "" : Math.Ceiling(Math.Max(0, queued.Beat - _host._engine.Transport.Position)).ToString("0", System.Globalization.CultureInfo.InvariantCulture);
                        if (_views[i].Beats.Text != beats) _views[i].Beats.Text = beats;
                    }
        }

        internal static string Countdown(double seconds)
        {
            var time = TimeSpan.FromSeconds(Math.Ceiling(Math.Clamp(seconds, 0, 359999)));
            return time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}" : $"{(int)time.TotalMinutes}:{time.Seconds:00}";
        }

        private static IBrush CreatePadLabelBrush(string hex)
        {
            var color = Color.Parse(hex);
            return new ImmutableSolidColorBrush(Color.FromRgb((byte)(color.R * .48 + 255 * .52),
                (byte)(color.G * .48 + 255 * .52), (byte)(color.B * .48 + 255 * .52)));
        }

        public void RefreshThumbnails()
        {
            for (var i = 0; i < _clips.Length; i++)
            {
                var clip = _clips[i].IsVisible ? _layer.Clips.ElementAtOrDefault(_clips[i].Slot) : null;
                _views[i].Poster.Source = clip is null ? null : _host._thumbnails.Get(clip.Id);
                // Posters arrive later than the row. Their error belongs to the tooltip.
                if (clip is not null && _looks[i].Clip == clip.Id && _looks[i] is var look && look.Error != _host._thumbnails.ErrorFor(clip.Id))
                    RefreshTile(i, look with { Error = _host._thumbnails.ErrorFor(clip.Id) }, clip);
            }
        }
    }
}
