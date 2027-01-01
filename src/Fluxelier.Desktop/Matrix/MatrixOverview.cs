using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private MatrixOverview? _overview;

    private void OpenMatrixOverview()
    {
        if (_directGroupKind is not null) return;
        if (_overview is { } existing) { existing.Activate(); return; }
        var window = _overview = new MatrixOverview(this);
        window.Closed += (_, _) => _overview = null;
        window.ShowTool(this);
    }

    private string ActiveTileLabel(LayerState layer, bool hidden)
    {
        if (hidden) return layer.Muted ? "MUTED" : "HIDDEN";
        var ready = layer.ActiveClip?.Kind == SourceKind.Patch ? _media.PatchFor(layer.Id)?.IsReady == true :
            layer.ActiveClip?.Kind.IsLiveInput() != true || _media.FrameFor(layer.Id) is not null;
        if (!ready) return _media.ErrorFor(layer.Id) is null ? "WAIT" : "OFFLINE";
        return layer.Paused ? "PAUSED" : "LIVE";
    }

    /// <summary>A bank here is only a view. Only the explicit APC action changes the controller mapping.</summary>
    private sealed class MatrixOverview : Window
    {
        private readonly MainWindow _host;
        private readonly MixerProject _project;
        private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(160) };
        private readonly TextBlock _count = Ui.Text("", 13, StudioColors.Muted);
        private readonly TextBlock _hint = Ui.Text("Select a slot to reveal it without starting playback.   1–8  Banks   ·   ↑ ↓ ← →  Slots", 12, StudioColors.Muted);
        private readonly Grid _banks = new() { ColumnSpacing = 6 };
        private readonly Grid _detail = new() { ColumnSpacing = 4, RowSpacing = 4, ColumnDefinitions = new("112,*,*,*,*,*,*,*,*") };
        private readonly TextBlock[] _columns = new TextBlock[MatrixColumns];
        internal Button[] ReviewButtons { get; } = new Button[MatrixColumns];
        private readonly List<TextBlock> _labels = [];
        private readonly List<Button> _tiles = [];
        private readonly List<(Button Button, TextBlock Title, BankMap Map)> _pages = [];
        private readonly List<int> _active = [], _queued = [];
        private readonly Button _show, _apc;
        private int _bank, _gridSlots;
        private int _lastHit = -1;
        private bool _refreshPending = true, _watchInputs;
        public Button Active { get; }
        public Button Queued { get; }
        public Button Bank(int bank) => _pages[bank].Button;
        public Button Tile(int row, int column) => _tiles[row * MatrixColumns + column];

        private readonly record struct Cell(Guid Layer, string RowName, int Slot, Guid? Clip, string? Name, string? State, bool Queued)
        {
            public string Color => Queued ? StudioColors.Pending : State switch
            {
                "LIVE" => StudioColors.Live,
                "PAUSED" => StudioColors.Selection,
                "WAIT" or "OFFLINE" => StudioColors.Danger,
                null => Clip is null ? StudioColors.Border : StudioColors.ControlBorder,
                _ => StudioColors.Muted
            };
        }

        public MatrixOverview(MainWindow host)
        {
            _host = host;
            _project = host._engine.Project;
            _bank = host._firstVisibleSlot / MatrixColumns;
            if (!host.IsPresentationSet) _hint.Text = "Column number · review     Tile · reveal     1–8 · banks     Arrows · slots";
            Title = $"{Program.ProductName} · Matrix overview";
            (Width, Height, MinWidth, MinHeight) = (1000, 680, 820, 460);
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = Ui.Brush(StudioColors.Background);
            Active = Ui.Button("Active", () => FindNext(_active));
            Queued = Ui.Button("Queued", () => FindNext(_queued));
            Active.Foreground = Ui.Brush(StudioColors.Live);
            Queued.Foreground = Ui.Brush(StudioColors.Pending);
            ToolTip.SetTip(Active, "Focus each active clip in turn, including paused and hidden clips.");
            ToolTip.SetTip(Queued, "Focus each pending clip launch in turn.");
            _show = Ui.Button("", () => Reveal(null), "primary");
            _apc = Ui.Button("", () => { if (Current && _bank < _host._engine.BankCount) { _host._engine.SetSlotBank(_bank); RefreshView(); } });
            ToolTip.SetTip(_apc, "Change which columns the controller pads launch. This also scrolls the main matrix.");
            var close = Ui.Button("Close", Close);
            var layout = new Grid { Margin = new Thickness(16), RowDefinitions = new("Auto,Auto,*,Auto"), RowSpacing = 12 };
            Ui.Place(layout, Ui.Columns("Auto,*,Auto,Auto", Ui.Text("Matrix overview", 22, bold: true), _count, Active, Queued), 0);
            Ui.Place(layout, _banks, 0, 1);
            Ui.Place(layout, Ui.InspectorScroll(_detail), 0, 2);
            Ui.Place(layout, Ui.Columns("*,Auto,Auto,Auto", _hint, _apc, close, _show), 0, 3);
            Content = layout;
            AddHandler(KeyDownEvent, Navigate, RoutingStrategies.Tunnel);
            // Coalesce bursts of edits. Readiness of a camera or a patch can change
            // independently of the transport, so keep sampling while either is active.
            void Changed(ChangeKind _) => _refreshPending = true;
            _timer.Tick += (_, _) =>
            {
                if (_refreshPending || _watchInputs || !Current) RefreshView();
            };
            Closed += (_, _) =>
            {
                _timer.Stop();
                host._engine.Changed -= Changed;
            };
            Opened += (_, _) =>
            {
                host._engine.Changed += Changed;
                _timer.Start();
                RefreshView();
            };
            RefreshView();
        }

        private bool Current => ReferenceEquals(_project, _host._engine.Project) && _host._directGroupKind is null;

        private void BuildGrid(int banks)
        {
            _pages.Clear();
            _banks.Children.Clear();
            _banks.IsVisible = banks > 1;
            _banks.ColumnDefinitions = new(string.Join(",", Enumerable.Repeat("*", banks)));
            for (var index = 0; index < banks; index++)
            {
                var bank = index;
                var title = Ui.Text("", 12, bold: true);
                var map = new BankMap(_project.Layers.Count) { Height = 48, MaxWidth = 144 };
                var button = Ui.Button("", () => Choose(bank));
                button.Padding = new Thickness(6, 5);
                button.HorizontalAlignment = HorizontalAlignment.Stretch;
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                button.Content = Ui.Stack(title, map);
                _pages.Add((button, title, map));
                Ui.Place(_banks, button, bank);
            }

            _detail.Children.Clear();
            _labels.Clear();
            _tiles.Clear();
            _detail.RowDefinitions = new((_host.IsPresentationSet ? "24," : "38,") + string.Join(",", Enumerable.Repeat("46", _project.Layers.Count)));
            Ui.Place(_detail, Ui.Text(_host.IsPresentationSet ? "Feed" : "Layer", 12, StudioColors.Muted), 0);
            for (var column = 0; column < MatrixColumns; column++)
            {
                var label = _columns[column] = Ui.Text("", 12, StudioColors.Muted, true);
                label.TextAlignment = TextAlignment.Center;
                if (_host.IsPresentationSet) { Ui.Place(_detail, label, column + 1); continue; }
                var index = column;
                var review = ReviewButtons[column] = Ui.Button("", () =>
                {
                    if (Current) _host.OpenColumnReview(_bank * MatrixColumns + index);
                }, "quiet");
                review.Content = label;
                review.Padding = new Thickness(2);
                review.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                review.HorizontalAlignment = HorizontalAlignment.Stretch;
                label.Foreground = Ui.Brush(StudioColors.Accent);
                Ui.Place(_detail, review, column + 1);
            }
            for (var row = 0; row < _project.Layers.Count; row++)
            {
                var label = Ui.Text("", 12, bold: true);
                _labels.Add(label);
                Ui.Place(_detail, label, 0, row + 1);
                for (var column = 0; column < MatrixColumns; column++)
                {
                    var button = new Button
                    {
                        HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                        HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(5, 1)
                    };
                    button.Click += (_, _) => { if (button.Tag is Cell cell) Reveal(cell); };
                    _tiles.Add(button);
                    Ui.Place(_detail, button, column + 1, row + 1);
                }
            }
        }

        private void Choose(int bank)
        {
            if (!Current || bank < 0 || bank >= _host._engine.BankCount) return;
            _bank = bank;
            RefreshView();
        }

        // Check the placement again on click. A move, a replacement or a bank change
        // can happen between the visual refresh and the operator's next action.
        private void Reveal(Cell? cell)
        {
            if (!Current || _bank >= _host._engine.BankCount) { Close(); return; }
            if (cell is { } hit && (_host._engine.Find(hit.Layer) is not { } row || hit.Slot >= row.Clips.Count ||
                hit.Slot / MatrixColumns != _bank || row.Clips[hit.Slot]?.Id != hit.Clip))
            {
                RefreshView();
                _hint.Text = "The placement changed. Choose a slot again.";
                return;
            }
            Close();
            _host.ScrollMatrixTo(_bank * MatrixColumns);
            if (cell is { } target) _host.RevealMatrixClip(target.Layer, target.Slot);
        }

        private void FindNext(List<int> hits)
        {
            RefreshView();
            if (hits.Count == 0 || !Current) return;
            _lastHit = hits[(hits.IndexOf(_lastHit) + 1) % hits.Count];
            FocusSlot(_lastHit / _host._engine.SlotCount, _lastHit % _host._engine.SlotCount);
        }

        private void FocusSlot(int row, int slot)
        {
            if (!Current || row < 0 || row >= _project.Layers.Count || slot < 0 || slot >= _host._engine.SlotCount) return;
            Choose(slot / MatrixColumns);
            var tile = Tile(row, slot % MatrixColumns);
            tile.BringIntoView();
            tile.Focus(NavigationMethod.Directional);
        }

        private void Navigate(object? sender, KeyEventArgs args)
        {
            if (args.KeyModifiers != KeyModifiers.None) return;
            if (args.Key == Key.Escape) Close();
            else if (args.Key is >= Key.D1 and <= Key.D8)
            {
                var bank = args.Key - Key.D1;
                if (bank >= _pages.Count) return;
                FocusSlot(0, bank * MatrixColumns);
            }
            else if (FocusManager?.GetFocusedElement() is Button focused && _tiles.IndexOf(focused) is var i && i >= 0)
            {
                var (x, y) = args.Key switch { Key.Left => (-1, 0), Key.Right => (1, 0), Key.Up => (0, -1), Key.Down => (0, 1), _ => (0, 0) };
                if (x == 0 && y == 0) return;
                FocusSlot(i / MatrixColumns + y, _bank * MatrixColumns + i % MatrixColumns + x);
            }
            else return;
            args.Handled = true;
        }

        private static void Caption(TextBlock text, string value)
        {
            if (text.Text != value) text.Text = value;
        }

        private void RefreshView()
        {
            if (!Current) { if (IsVisible) Close(); return; }
            _refreshPending = _watchInputs = false;
            var engine = _host._engine;
            var slots = engine.SlotCount;
            var banks = (slots + MatrixColumns - 1) / MatrixColumns;
            if (slots != _gridSlots || _labels.Count != _project.Layers.Count)
            {
                BuildGrid(banks);
                _gridSlots = slots;
            }
            _bank = Math.Min(_bank, banks - 1);
            var first = _bank * MatrixColumns;
            _active.Clear();
            _queued.Clear();
            var total = 0;
            for (var row = 0; row < _project.Layers.Count; row++)
            {
                var layer = _project.Layers[row];
                var name = _project.NameOf(layer);
                Caption(_labels[row], name);
                var queued = engine.QueuedFor(layer.Id)?.ClipId;
                if (layer.ActiveClip is { } source && (source.Kind.IsLiveInput() || source.Kind == SourceKind.Patch)) _watchInputs = true;
                var state = layer.ActiveClip is null ? null : _host.ActiveTileLabel(layer, _project.Hides(layer));
                for (var slot = 0; slot < slots; slot++)
                {
                    var clip = slot < layer.Clips.Count ? layer.Clips[slot] : null;
                    if (clip is not null) total++;
                    var active = layer.ActiveSlot == slot && clip is not null;
                    var pending = clip is not null && queued == clip.Id;
                    if (active) _active.Add(row * slots + slot);
                    if (pending) _queued.Add(row * slots + slot);
                    var cell = new Cell(layer.Id, name, slot, clip?.Id, clip?.Name, active ? state : null, pending);
                    _pages[slot / MatrixColumns].Map.Update(row, slot % MatrixColumns, cell.Color);
                    if (slot >= first && slot < first + MatrixColumns) Fill(Tile(row, slot - first), cell);
                }
            }
            for (var bank = 0; bank < banks; bank++)
            {
                var (button, title, _) = _pages[bank];
                var start = bank * MatrixColumns;
                var range = $"{start + 1:00}–{Math.Min(start + MatrixColumns, slots):00}";
                Caption(title, bank == _project.SlotBank ? $"{range} · APC" : range);
                button.BorderBrush = Ui.Brush(bank == _bank ? StudioColors.Accent : StudioColors.Border);
                button.Background = Ui.Brush(bank == _bank ? StudioColors.Raised : StudioColors.Surface);
                if (button.Tag is not string old || old != title.Text)
                {
                    button.Tag = title.Text;
                    var description = $"Bank {bank + 1} · columns {title.Text}";
                    AutomationProperties.SetName(button, description);
                    ToolTip.SetTip(button, description);
                }
            }
            for (var i = 0; i < MatrixColumns; i++)
            {
                var slot = first + i;
                _columns[i].IsVisible = slot < slots;
                var group = _project.MatrixGroups.FirstOrDefault(g => g.FirstSlot <= slot && g.LastSlot >= slot);
                Caption(_columns[i], $"{slot + 1:00}" + (group is null ? "" : $" · {group.Name}"));
                if (ReviewButtons[i] is { } review)
                {
                    review.IsVisible = slot < slots;
                    if (review.Tag is not int old || old != slot)
                    {
                        review.Tag = slot;
                        var tip = $"Review column {slot + 1:00} without launching clips";
                        AutomationProperties.SetName(review, tip);
                        ToolTip.SetTip(review, tip);
                    }
                }
                for (var row = 0; row < _labels.Count; row++) Tile(row, i).IsVisible = slot < slots;
            }
            Caption(_count, $"{total} clips · {slots} columns");
            Active.Content = $"Active · {_active.Count}";
            Active.IsEnabled = _active.Count != 0;
            Queued.Content = $"Queued · {_queued.Count}";
            Queued.IsEnabled = _queued.Count != 0;
            Queued.IsVisible = !_host.IsPresentationSet;
            _apc.IsVisible = banks > 1;
            _apc.IsEnabled = _project.SlotBank != _bank;
            _apc.Content = _apc.IsEnabled ? $"Assign APC to bank {_bank + 1}" : $"APC on bank {_bank + 1}";
            _show.Content = $"View {first + 1:00}–{Math.Min(first + MatrixColumns, slots):00}";
        }

        private static void Fill(Button button, Cell cell)
        {
            if (button.Tag is Cell previous && previous == cell) return;
            button.Tag = cell;
            var label = Ui.Text(cell.Name ?? "–", 12, cell.Clip is null ? StudioColors.ControlBorder : StudioColors.Text, cell.Clip is not null);
            label.TextAlignment = TextAlignment.Center;
            var status = cell.State + (cell.Queued ? cell.State is null ? "QUEUED" : " · QUEUED" : "");
            if (status.Length > 0)
            {
                var tag = Ui.Text(status, 11, cell.Color, true);
                tag.TextAlignment = TextAlignment.Center;
                var pair = Ui.Stack(label, tag);
                pair.Spacing = 0;
                button.Content = pair;
            }
            else button.Content = label;
            button.Background = Ui.Brush(cell.Clip is null ? StudioColors.Recessed : StudioColors.Raised);
            button.BorderBrush = Ui.Brush(status.Length > 0 ? cell.Color : StudioColors.Border);
            var tip = $"{cell.RowName} · {cell.Slot + 1:00} · {cell.Name ?? "Empty"}" + (status.Length > 0 ? $" · {status}" : "");
            ToolTip.SetTip(button, tip);
            AutomationProperties.SetName(button, tip);
        }

        // One drawing per bank instead of hundreds of child controls. Never read files
        // or request thumbnails for off-screen clips.
        private sealed class BankMap(int rows) : DrawnControl
        {
            private readonly string?[] _colors = new string?[rows * MatrixColumns];
            public void Update(int row, int column, string color)
            {
                var i = row * MatrixColumns + column;
                if (_colors[i] == color) return;
                _colors[i] = color;
                InvalidateVisual();
            }

            protected override void Draw(DrawingContext context)
            {
                double w = Bounds.Width / MatrixColumns, h = Bounds.Height / Math.Max(1, rows);
                if (w <= 2 || h <= 2) return;
                for (var i = 0; i < _colors.Length; i++)
                    if (_colors[i] is { } color)
                    {
                        var inset = color is StudioColors.Border or StudioColors.ControlBorder ? 1 : 0;
                        context.FillRectangle(Ui.Brush(color), new Rect(i % MatrixColumns * w + inset, i / MatrixColumns * h + inset,
                            w - 2 * inset, h - 2 * inset));
                    }
            }
        }
    }
}
