using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

/// <summary>One thing in the media browser: a folder, or a source that can become a clip.</summary>
internal sealed class MediaTile
{
    internal required string Name { get; init; }
    /// <summary>What it would be as a clip. Its id also names the poster.</summary>
    internal ClipDefinition? Clip { get; init; }
    internal string? Folder { get; init; }
    /// <summary>The entry in the library of the set, if the tile comes from there.</summary>
    internal Guid? Resource { get; init; }
    internal (FormattedText Text, double Width)? Caption;

    internal string Key => Folder ?? Resource?.ToString() ?? Clip!.Kind + ":" + Clip.Source;
}

/// <summary>
/// Pictures with names in as many columns as fit. It draws only the rows in view, so a folder with thousands of files scrolls freely.
/// The pointer on a video shows other moments of it.
/// </summary>
internal sealed class MediaGrid : DrawnControl
{
    private const double Gap = 6, CaptionHeight = 21, NarrowestTile = 98, DragDistance = 7;
    private static readonly IBrush Empty = Ui.Brush(StudioColors.Recessed), Letters = Ui.Brush(StudioColors.Text), Quiet = Ui.Brush(StudioColors.Muted), Bad = Ui.Brush(StudioColors.Danger),
        Plate = Ui.Brush("#D0141311"), Chosen = Ui.Brush("#33B5C7D9"), Mark = Ui.Brush(StudioColors.Accent);
    private static readonly IPen Outline = Line(StudioColors.Border), Hovered = Line("#857A6B"), Selected = Line(StudioColors.Selection, 2), Focused = Line(StudioColors.Focus, 1);
    private readonly HashSet<string> _selected = [];
    private IReadOnlyList<MediaTile> _tiles = [];
    private Rect _viewport;
    private int _columns = 1, _hovered = -1, _cursor = -1, _anchor = -1;
    private double _tileWidth = NarrowestTile, _rowHeight = 80, _hoverPlace;
    private (PointerPressedEventArgs Event, Point At, int Index, bool Narrows)? _press;
    private DispatcherTimer? _rest;

    internal event Action? SelectionChanged;
    /// <summary>Other rows came into view, so they need their posters.</summary>
    internal event Action? ViewChanged;
    internal event Action<MediaTile>? Opened;
    internal event Action? AddRequested;
    internal event Action<PointerPressedEventArgs>? Dragged;
    /// <summary>The pointer rests on a video, so its moments are worth reading.</summary>
    internal event Action<MediaTile>? Rested;

    internal required Func<MediaTile, Bitmap?> Poster { get; init; }
    internal required Func<MediaTile, double?> Length { get; init; }
    /// <summary>What the pointer gets to read.</summary>
    internal required Func<MediaTile, string?> Describe { get; init; }
    /// <summary>One word in the corner of the picture, and whether it is about a problem.</summary>
    internal required Func<MediaTile, (string Word, bool Bad)?> Badge { get; init; }
    /// <summary>Whether the set already uses it.</summary>
    internal required Func<MediaTile, bool> InSet { get; init; }
    /// <summary>Some moments of a video, one above the other in one picture, or null while nobody has read them.</summary>
    internal required Func<MediaTile, Bitmap?> Moments { get; init; }

    public MediaGrid()
    {
        Focusable = true;
        FocusAdorner = null;
        ClipToBounds = true;
        EffectiveViewportChanged += (_, args) =>
        {
            if (_viewport == args.EffectiveViewport) return;
            _viewport = args.EffectiveViewport;
            InvalidateVisual();
            ViewChanged?.Invoke();
        };
    }

    internal IReadOnlyList<MediaTile> Tiles => _tiles;
    internal IReadOnlyList<MediaTile> Selection => [.. _tiles.Where(tile => _selected.Contains(tile.Key))];
    internal int Columns => _columns;

    /// <summary>The rows in view and one more on each side.</summary>
    internal IEnumerable<MediaTile> InView
    {
        get
        {
            var (first, last) = RowsInView();
            for (var index = first * _columns; index < Math.Min(_tiles.Count, (last + 1) * _columns); index++) yield return _tiles[index];
        }
    }

    internal void Show(IReadOnlyList<MediaTile> tiles)
    {
        // A pending click or drag belongs to the old list, even if its index is still in range.
        _press = null;
        Hover(-1, default);
        var cursor = _tiles.ElementAtOrDefault(_cursor)?.Key;
        _tiles = tiles;
        _selected.IntersectWith(tiles.Select(tile => tile.Key));
        _cursor = _anchor = cursor is null ? -1 : tiles.TakeWhile(tile => tile.Key != cursor).Count() is var place && place < tiles.Count ? place : -1;
        InvalidateMeasure();
        InvalidateVisual();
        ReportSelection();
        ViewChanged?.Invoke();
    }

    internal void Select(IEnumerable<string> keys)
    {
        _selected.Clear();
        _selected.UnionWith(keys);
        _selected.IntersectWith(_tiles.Select(tile => tile.Key));
        _cursor = _anchor = _tiles.TakeWhile(tile => !_selected.Contains(tile.Key)).Count() is var place && place < _tiles.Count ? place : -1;
        if (_cursor >= 0) this.BringIntoView(AreaOf(_cursor));
        ReportSelection();
    }

    internal void ClearSelection()
    {
        if (_selected.Count == 0 && _cursor < 0) return;
        _cursor = _anchor = -1;
        _selected.Clear();
        ReportSelection();
    }

    private void ReportSelection()
    {
        InvalidateVisual();
        AutomationProperties.SetHelpText(this, $"{_tiles.Count} entries, {_selected.Count} selected");
        SelectionChanged?.Invoke();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : 3 * NarrowestTile;
        _columns = Math.Max(2, (int)((width + Gap) / (NarrowestTile + Gap)));
        _tileWidth = Math.Floor((width - Gap * (_columns - 1)) / _columns);
        _rowHeight = Math.Round(_tileWidth * 9 / 16) + CaptionHeight + Gap;
        var rows = (_tiles.Count + _columns - 1) / _columns;
        return new Size(width, Math.Max(0, rows * _rowHeight - Gap));
    }

    private (int First, int Last) RowsInView()
    {
        var rows = (_tiles.Count + _columns - 1) / _columns;
        var area = _viewport.Height > 0 ? _viewport : new Rect(Bounds.Size).WithHeight(Math.Min(Bounds.Height, 600));
        return (Math.Clamp((int)(area.Top / _rowHeight) - 1, 0, Math.Max(0, rows - 1)), Math.Clamp((int)(area.Bottom / _rowHeight) + 1, 0, Math.Max(0, rows - 1)));
    }

    internal Rect AreaOf(int index) => new(index % _columns * (_tileWidth + Gap), index / _columns * _rowHeight, _tileWidth, _rowHeight - Gap);

    private int At(Point point)
    {
        if (point.X < 0 || point.Y < 0) return -1;
        var (column, row) = ((int)(point.X / (_tileWidth + Gap)), (int)(point.Y / _rowHeight));
        var index = row * _columns + column;
        return column < _columns && index < _tiles.Count && AreaOf(index).Contains(point) ? index : -1;
    }

    protected override void Draw(DrawingContext context)
    {
        // The whole control takes the pointer, also between the tiles.
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var (first, last) = RowsInView();
        for (var index = first * _columns; index < Math.Min(_tiles.Count, (last + 1) * _columns); index++) Draw(context, _tiles[index], index);
    }

    private void Draw(DrawingContext context, MediaTile tile, int index)
    {
        var area = AreaOf(index);
        var picture = new Rect(area.X, area.Y, area.Width, area.Height - CaptionHeight);
        var hovered = index == _hovered;
        using (context.PushClip(new RoundedRect(picture, 3)))
        {
            context.FillRectangle(Empty, picture);
            if (tile.Folder is not null)
                Icon.Draw(context, IconKind.Folder, picture.CenterRect(new Rect(0, 0, 30, 30)), hovered ? Letters : Quiet);
            else if (hovered && Moments(tile) is { } moments)
            {
                var count = Math.Max(1, (int)(moments.Size.Height * 16 / 9 / moments.Size.Width + .5));
                var moment = Math.Clamp((int)(_hoverPlace * count), 0, count - 1);
                var height = moments.Size.Height / count;
                context.DrawImage(moments, new Rect(0, moment * height, moments.Size.Width, height), picture);
                context.FillRectangle(Mark, new Rect(picture.X + picture.Width * moment / count, picture.Bottom - 3, picture.Width / count, 3));
            }
            else if (Poster(tile) is { } poster) context.DrawImage(poster, new Rect(poster.Size), picture);
            if (_selected.Contains(tile.Key)) context.FillRectangle(Chosen, picture);
        }
        if (tile.Clip is { } clip)
        {
            var label = clip.Kind == SourceKind.Video ? Length(tile) is { } seconds ? Duration(seconds) : null
                : clip.Kind switch { SourceKind.Gif => ClipPresentation.TypeLabel(clip), SourceKind.Image => "Image", SourceKind.Shader => "Shader", SourceKind.LiveCapture => "Live", SourceKind.Spout => "Spout", _ => null };
            if (label is not null) DrawWord(context, label, Letters, picture, right: true);
            if (Badge(tile) is { } badge) DrawWord(context, badge.Word, badge.Bad ? Bad : Letters, picture, right: false);
            if (InSet(tile)) context.DrawEllipse(Mark, Line(StudioColors.Recessed, 1.5), new Point(picture.Right - 8, picture.Y + 8), 4, 4);
        }
        context.DrawRectangle(null, _selected.Contains(tile.Key) ? Selected : hovered ? Hovered : Outline, picture.Deflate(_selected.Contains(tile.Key) ? 1 : .5), 3, 3);
        if (IsFocused && index == _cursor) context.DrawRectangle(null, Focused, picture.Deflate(2.5), 2, 2);
        if (tile.Caption is not { } caption || caption.Width != area.Width)
        {
            var text = new FormattedText(tile.Name, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11.5, Letters)
            { MaxTextWidth = Math.Max(10, area.Width - 2), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
            tile.Caption = caption = (text, area.Width);
        }
        context.DrawText(caption.Text, new Point(area.X + 1, picture.Bottom + (CaptionHeight - caption.Text.Height) / 2));
    }

    private static void DrawWord(DrawingContext context, string word, IBrush brush, Rect picture, bool right)
    {
        var text = new FormattedText(word, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 10.5, brush);
        var plate = new Rect(right ? picture.Right - text.Width - 9 : picture.X + 2, picture.Bottom - 18, text.Width + 7, 15);
        context.DrawRectangle(Plate, null, plate, 2, 2);
        context.DrawText(text, new Point(plate.X + 3.5, plate.Center.Y - text.Height / 2));
    }

    internal static string Duration(double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Round(seconds));
        return time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) : time.ToString(@"m\:ss", CultureInfo.InvariantCulture);
    }

    /// <summary>Selects like a file list: a plain click takes one, Ctrl adds or removes one and Shift takes everything up to it.</summary>
    internal void Select(int index, KeyModifiers modifiers = KeyModifiers.None)
    {
        if (index < 0 || index >= _tiles.Count) return;
        var tile = _tiles[index];
        if (modifiers.HasFlag(KeyModifiers.Shift) && _anchor >= 0)
        {
            if (!modifiers.HasFlag(KeyModifiers.Control)) _selected.Clear();
            for (var place = Math.Min(_anchor, index); place <= Math.Max(_anchor, index); place++)
                if (_tiles[place].Folder is null) _selected.Add(_tiles[place].Key);
        }
        else if (modifiers.HasFlag(KeyModifiers.Control))
        {
            if (!_selected.Remove(tile.Key)) _selected.Add(tile.Key);
            _anchor = index;
        }
        else
        {
            _selected.Clear();
            _selected.Add(tile.Key);
            _anchor = index;
        }
        _cursor = index;
        ReportSelection();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus(NavigationMethod.Pointer);
        var point = e.GetCurrentPoint(this);
        var index = At(point.Position);
        if (index < 0) { if (e.KeyModifiers == KeyModifiers.None) ClearSelection(); return; }
        var known = _selected.Contains(_tiles[index].Key);
        if (point.Properties.IsRightButtonPressed) { if (!known) Select(index); return; }
        // A finger may start to scroll here, so it selects when it leaves without having moved.
        var touch = e.Pointer.Type == PointerType.Touch;
        if (e.ClickCount == 2 && _tiles[index].Folder is null && !touch)
        {
            _press = null;
            e.Handled = true;
            Opened?.Invoke(_tiles[index]);
            return;
        }
        if (!touch && (!known || e.KeyModifiers != KeyModifiers.None) && _tiles[index].Folder is null) Select(index, e.KeyModifiers);
        _press = (e, point.Position, index, touch || known && e.KeyModifiers == KeyModifiers.None);
        if (!touch) e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var point = e.GetPosition(this);
        Hover(At(point), point);
        if (_press is not { } press) return;
        var way = point - press.At;
        if (way.X * way.X + way.Y * way.Y < DragDistance * DragDistance) return;
        _press = null;
        if (e.Pointer.Type == PointerType.Touch) return;
        if (!_selected.Contains(_tiles[press.Index].Key)) Select(press.Index);
        e.Pointer.Capture(null);
        e.Handled = true;
        Dragged?.Invoke(press.Event);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_press is not { } press) return;
        _press = null;
        if (press.Index >= _tiles.Count) return;
        if (_tiles[press.Index].Folder is not null)
        {
            if (e.KeyModifiers == KeyModifiers.None) Opened?.Invoke(_tiles[press.Index]);
            else Select(press.Index, e.KeyModifiers);
        }
        else if (press.Narrows) Select(press.Index, e.KeyModifiers);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _press = null;
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        Hover(-1, default);
    }

    private void Hover(int index, Point point)
    {
        var place = index < 0 ? 0 : (point.X - AreaOf(index).X) / _tileWidth;
        if (index == _hovered)
        {
            if (index >= 0 && Math.Abs(place - _hoverPlace) > .01) { _hoverPlace = place; if (Moments(_tiles[index]) is not null) InvalidateVisual(); }
            return;
        }
        (_hovered, _hoverPlace) = (index, place);
        ToolTip.SetTip(this, index < 0 ? null : Describe(_tiles[index]));
        _rest?.Stop();
        if (index >= 0 && _tiles[index].Clip is { Kind: SourceKind.Video })
        {
            if (_rest is null)
            {
                _rest = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
                _rest.Tick += (_, _) =>
                {
                    _rest.Stop();
                    if (_hovered >= 0 && _hovered < _tiles.Count) Rested?.Invoke(_tiles[_hovered]);
                };
            }
            _rest.Start();
        }
        InvalidateVisual();
    }

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        if (_cursor < 0 && _tiles.Count > 0 && e.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional) _cursor = 0;
        InvalidateVisual();
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        InvalidateVisual();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _rest?.Stop();
        _hovered = -1;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || _tiles.Count == 0) return;
        var page = Math.Max(1, (int)(_viewport.Height / _rowHeight)) * _columns;
        var next = e.Key switch
        {
            Key.Left => _cursor - 1, Key.Right => _cursor + 1, Key.Up => _cursor - _columns, Key.Down => _cursor < 0 ? 0 : _cursor + _columns,
            Key.PageUp => _cursor - page, Key.PageDown => _cursor + page, Key.Home => 0, Key.End => _tiles.Count - 1, _ => int.MinValue
        };
        if (next != int.MinValue)
        {
            next = Math.Clamp(next, 0, _tiles.Count - 1);
            if (e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift) Select(next, e.KeyModifiers);
            this.BringIntoView(AreaOf(next));
        }
        else if (e.Key == Key.A && e.KeyModifiers == KeyModifiers.Control)
        {
            Select(_tiles.Where(tile => tile.Folder is null).Select(tile => tile.Key));
        }
        else if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None)
        {
            if (_selected.Count > 0 && _tiles.Any(tile => tile.Clip is not null && _selected.Contains(tile.Key))) AddRequested?.Invoke();
            else if (_tiles.ElementAtOrDefault(_cursor) is { } tile) Opened?.Invoke(tile);
        }
        else return;
        e.Handled = true;
    }

    private static ImmutablePen Line(string color, double width = 1) => new(Color.Parse(color).ToUInt32(), width);
}
