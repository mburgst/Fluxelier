using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private ColumnReviewWindow? _columnReview;

    private void OpenColumnReview(int slot)
    {
        if (_directGroupKind is not null || IsPresentationSet || slot < 0 || slot >= _engine.SlotCount) return;
        if (_columnReview is { } existing)
        {
            existing.Choose(slot);
            existing.Activate();
            return;
        }
        var window = _columnReview = new ColumnReviewWindow(this, slot);
        window.Closed += (_, _) => _columnReview = null;
        window.ShowTool(this);
    }

    /// <summary>Browsing here cannot issue a launch, touch the APC bank or alter the selected slot.</summary>
    private sealed class ColumnReviewWindow : Window
    {
        private readonly MainWindow _host;
        private readonly MixerEngine _engine;
        private readonly MixerProject _project;
        private readonly TextBlock _title = Ui.Text("", 22, bold: true);
        private readonly TextBlock _timing = Ui.Text("", 14, StudioColors.Accent, true);
        private readonly TextBlock _counts = Ui.Text("", 14);
        private readonly TextBlock _warning = Ui.Help("");
        private readonly TextBlock _hint = Ui.Help("");
        private readonly StackPanel _rows = new() { Spacing = 4 };
        private readonly ScrollViewer _scroll;
        private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
        private readonly Button _previous, _next;
        private readonly Button[] _slots = new Button[MatrixColumns];
        private int _slot;
        private bool _refreshPending = true;
        internal ColumnReview Snapshot { get; private set; } = null!;
        internal CheckBox ChangesOnly { get; } = new() { Content = "Changes only", MinHeight = 38 };
        internal Button Draft { get; }
        internal int VisibleRows => _rows.Children.Count;

        internal ColumnReviewWindow(MainWindow host, int slot)
        {
            _host = host;
            _engine = host._engine;
            _project = _engine.Project;
            _slot = slot;
            Title = $"{Program.ProductName} · Review column";
            (Width, Height, MinWidth, MinHeight) = (884, 694, 690, 474);
            Background = Ui.Brush(StudioColors.Background);
            var layout = new Grid { Margin = new Thickness(18), RowDefinitions = new("Auto,Auto,Auto,Auto,*,Auto,Auto"), RowSpacing = 9 };
            var title = Ui.Stack(Ui.Text("COLUMN REVIEW  ·  LOCAL", 11, StudioColors.Accent, true), _title);
            title.Spacing = 2;
            Ui.Place(layout, Ui.Columns("*,Auto", title, _timing), 0);
            _previous = Ui.Button("‹", () => Choose(_slot - MatrixColumns));
            _next = Ui.Button("›", () => Choose(_slot + MatrixColumns));
            AutomationProperties.SetName(_previous, "Previous eight columns");
            AutomationProperties.SetName(_next, "Next eight columns");
            var strip = new Grid { ColumnDefinitions = new("44,*,*,*,*,*,*,*,*,44"), ColumnSpacing = 5 };
            Ui.Place(strip, _previous, 0);
            Ui.Place(strip, _next, MatrixColumns + 1);
            for (var i = 0; i < _slots.Length; i++)
            {
                var index = i;
                var button = _slots[i] = Ui.Button("", () => Choose(PageStart + index));
                button.Padding = new Thickness(2);
                button.HorizontalContentAlignment = HorizontalAlignment.Center;
                Ui.Place(strip, button, i + 1);
            }
            foreach (var button in strip.Children.OfType<Button>())
            {
                button.MinHeight = 40;
                button.HorizontalAlignment = HorizontalAlignment.Stretch;
            }
            Ui.Place(layout, strip, 0, 1);
            Ui.Place(layout, Ui.Columns("*,Auto", _counts, ChangesOnly), 0, 2);
            Ui.Place(layout, Columns(Cell("LAYER"), Cell("CURRENT"), Cell("IN COLUMN"), Cell("ACTION")), 0, 3);
            _scroll = new ScrollViewer { Content = _rows, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            Ui.Place(layout, _scroll, 0, 4);
            _warning.Foreground = Ui.Brush(StudioColors.Pending);
            AutomationProperties.SetLiveSetting(_warning, AutomationLiveSetting.Polite);
            Ui.Place(layout, _warning, 0, 5);
            Draft = Ui.Button("Draft cue…", CreateDraft);
            var close = Ui.Button("Close", Close);
            close.IsCancel = true;
            Draft.MinHeight = close.MinHeight = 40;
            Ui.Place(layout, Ui.Columns("*,Auto,Auto", _hint, Draft, close), 0, 6);
            Content = layout;
            ChangesOnly.IsCheckedChanged += (_, _) => ShowRows();
            AddHandler(KeyDownEvent, Navigate, RoutingStrategies.Tunnel);
            _timer.Tick += (_, _) =>
            {
                if (WindowState == WindowState.Minimized) return;
                if (_refreshPending || !Current) RefreshView();
                else UpdateDraftAvailability(Snapshot);
            };
            Opened += (_, _) =>
            {
                _engine.Changed += Changed;
                _engine.PerformanceLockChanged += LockChanged;
                RefreshView();
                _timer.Start();
            };
            Closed += (_, _) =>
            {
                _timer.Stop();
                _engine.Changed -= Changed;
                _engine.PerformanceLockChanged -= LockChanged;
            };
        }

        private int PageStart => _slot / MatrixColumns * MatrixColumns;
        private bool Current => ReferenceEquals(_engine.Project, _project) && !_host.IsPresentationSet &&
            _host._directGroupKind is null && _slot < _engine.SlotCount;

        private void Changed(ChangeKind kind)
        {
            if (!Current) Close();
            else _refreshPending = true;
        }

        private void LockChanged() => _refreshPending = true;

        private void Navigate(object? sender, KeyEventArgs args)
        {
            if (args.KeyModifiers != KeyModifiers.None) return;
            var target = args.Key switch
            {
                Key.Left => _slot - 1, Key.Right => _slot + 1,
                Key.PageUp => _slot - MatrixColumns, Key.PageDown => _slot + MatrixColumns,
                Key.Home => 0, Key.End => _engine.SlotCount - 1,
                _ => (int?)null
            };
            if (target is null) return;
            args.Handled = true;
            Choose(target.Value);
            _slots[_slot % MatrixColumns].Focus(NavigationMethod.Directional);
        }

        internal void Choose(int slot)
        {
            if (!Current) return;
            _slot = Math.Clamp(slot, 0, _engine.SlotCount - 1);
            RefreshView();
        }

        private void RefreshView()
        {
            if (!Current || ColumnReview.Read(_engine, _slot) is not { } review) { Close(); return; }
            _refreshPending = false;
            var changed = Snapshot?.Slot != _slot;
            var update = changed || !Snapshot!.Rows.SequenceEqual(review.Rows);
            Snapshot = review;
            var name = _project.MatrixGroups.FirstOrDefault(g => g.FirstSlot <= _slot && g.LastSlot >= _slot)?.Name;
            var title = $"Column {_slot + 1:00}" + (name is null ? "" : $"  ·  {name}");
            if (_title.Text != title) { _title.Text = title; ToolTip.SetTip(_title, title); }
            _timing.Text = LaunchGrid.Choices.First(x => x.Value == _project.LaunchQuantization).Name;
            _previous.IsEnabled = PageStart > 0;
            _next.IsEnabled = PageStart + MatrixColumns < _engine.SlotCount;
            for (var i = 0; i < _slots.Length; i++)
            {
                var slot = PageStart + i;
                var button = _slots[i];
                button.IsVisible = slot < _engine.SlotCount;
                if (!button.IsVisible) continue;
                var state = (slot, slot == _slot);
                if (button.Tag is ValueTuple<int, bool> previous && previous == state) continue;
                button.Tag = state;
                button.Content = $"{slot + 1:00}";
                button.Background = Ui.Brush(slot == _slot ? StudioColors.Raised : StudioColors.Surface);
                button.BorderBrush = button.Foreground = Ui.Brush(slot == _slot ? StudioColors.Accent : StudioColors.Muted);
                AutomationProperties.SetName(button, $"Review column {slot + 1}" + (slot == _slot ? ", selected" : ""));
                ToolTip.SetTip(button, "Review only · arrow keys change column");
            }
            if (update)
            {
                var total = review.Rows.Count(r => r.Target.HasValue);
                var held = review.Rows.Count(r => r.Cell is ColumnCell.ProtectedClip or ColumnCell.ProtectedLayer);
                var hidden = review.Rows.Count(r => r.Target.HasValue && r.HiddenBy is not null);
                _counts.Text = $"{total} to launch     {held} protected     {review.Rows.Length - total - held} empty" +
                    (hidden == 0 ? "" : $"     {hidden} hidden now");
                ShowRows(changed);
            }
            var warnings = new List<string>();
            if (_project.Blackout) warnings.Add("Blackout on");
            if (_project.MasterOpacity == 0) warnings.Add("Master at 0%");
            if (review.CancelsCue) warnings.Add("Launching this column cancels the queued cue or follow");
            if (review.Rows.Any(row => row.MatrixOnly)) warnings.Add("Includes a live input or patch");
            if (!review.Rows.Any(row => row.Target.HasValue)) warnings.Add("No launch targets. All queued clips would stay queued.");
            _warning.Text = string.Join("  ·  ", warnings);
            _warning.IsVisible = warnings.Count > 0;
            UpdateDraftAvailability(review);
        }

        private void UpdateDraftAvailability(ColumnReview review)
        {
            var reason = DraftBlocked(review);
            Draft.IsEnabled = reason is null;
            _hint.Text = reason ?? "Review only. Draft cue copies launch targets into Show for editing.";
        }

        private string? DraftBlocked(ColumnReview review)
        {
            if (_engine.PerformanceLocked) return "Edits locked. Browse columns with ← and → without launching.";
            if (review.Rows.Any(r => r.MatrixOnly)) return "Live inputs and patches cannot be prepared in a cue.";
            if (review.Rows.Count(r => r.Target.HasValue) > ShowState.MaxCueLayers) return "Too many targets for one cue.";
            if (!review.CanDraft) return "Choose a column with launch targets.";
            if (_project.Show.Cues.Length >= ShowState.MaxCues) return "The cue list is full.";
            if (_host._showWindow?.HasPendingCueEdits == true) return "Save or reload the draft in Show first.";
            return null;
        }

        private void CreateDraft()
        {
            if (!Current || DraftBlocked(Snapshot) is not null || Snapshot.DraftTargets(_engine) is not { } clips)
            {
                RefreshView();
                return;
            }
            _host.OpenShow();
            if (_host._showWindow is not { HasPendingCueEdits: false } show || !Current || _engine.PerformanceLocked) return;
            show.OpenCueEditor();
            show.SetDraft($"Column {_slot + 1:00}", clips);
            Close();
            show.Activate();
        }

        private static TextBlock Cell(string label, string color = StudioColors.Muted, bool bold = false)
        {
            var text = Ui.Text(label, bold ? 14 : 12, color, bold);
            ToolTip.SetTip(text, label);
            return text;
        }

        private static Grid Columns(Control layer, Control active, Control candidate, Control action)
        {
            var grid = Ui.Columns("1.1*,1.4*,1.4*,124", layer, active, candidate, action);
            grid.Margin = new Thickness(10, 0);
            return grid;
        }

        private void ShowRows(bool reset = true)
        {
            if (reset) _scroll.Offset = default;
            _rows.Children.Clear();
            for (var i = 0; i < Snapshot.Rows.Length; i++)
            {
                var row = Snapshot.Rows[i];
                if (ChangesOnly.IsChecked == true && !row.Changes) continue;
                var color = row.Action switch { CueChange.Start => StudioColors.Live, CueChange.Keep => StudioColors.Muted, _ => StudioColors.Accent };
                var layer = Ui.Stack(Cell($"{i + 1:00}   {row.Layer}", StudioColors.Text, true));
                if (row.HiddenBy is { } why) layer.Children.Add(Cell(why, StudioColors.Pending));
                var current = Ui.Stack(Cell(row.Current ?? "—", StudioColors.Muted, true));
                if (row.Paused) current.Children.Add(Cell("Paused", StudioColors.Selection));
                var target = Ui.Stack(Cell(row.Candidate ?? "—", row.Target.HasValue ? StudioColors.Text : StudioColors.Muted, true));
                if (row.Queued is { } queue)
                {
                    var prefix = row.QueueChange switch
                    {
                        ColumnQueueChange.Remove => "Clears queue",
                        ColumnQueueChange.Replace => "Replaces queue",
                        _ => "Keeps queue"
                    };
                    target.Children.Add(Cell($"{prefix} · {queue}", StudioColors.Pending));
                }
                var action = Ui.Stack(Cell(row.Action.ToString(), color, true));
                var reason = row.Cell switch
                {
                    ColumnCell.ProtectedLayer => "Layer protected",
                    ColumnCell.ProtectedClip => "Clip protected",
                    ColumnCell.Empty => "Empty",
                    _ => row.MatrixOnly ? "Matrix only" : null
                };
                if (reason is not null) action.Children.Add(Cell(reason));
                layer.Spacing = current.Spacing = target.Spacing = action.Spacing = 2;
                _rows.Children.Add(new Border
                {
                    MinHeight = 49, Padding = new Thickness(0, 6), CornerRadius = new CornerRadius(4),
                    BorderBrush = Ui.Brush(color), BorderThickness = new Thickness(3, 0, 0, 0),
                    Background = Ui.Brush(row.Changes ? StudioColors.Raised : StudioColors.Surface),
                    Child = Columns(layer, current, target, action)
                });
            }
            if (_rows.Children.Count == 0) _rows.Children.Add(Ui.Help("No changes to show."));
        }
    }
}
