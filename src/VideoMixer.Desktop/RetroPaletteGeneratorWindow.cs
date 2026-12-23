using System.Collections.Immutable;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using VideoMixer.Core;
using VideoMixer.Desktop.Rendering;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

internal readonly record struct RetroPaletteDithering(double Method, double Strength, double CellSize)
{
    public static EffectParameterDescriptor MethodParameter { get; } = EffectParameters.Get(EffectKind.RetroPalette, "ditherMethod")!;
    public static EffectParameterDescriptor StrengthParameter { get; } = EffectParameters.Get(EffectKind.RetroPalette, "ditherStrength")!;
    public static EffectParameterDescriptor SizeParameter { get; } = EffectParameters.Get(EffectKind.RetroPalette, "ditherSize")!;
    public static RetroPaletteDithering Default => new(MethodParameter.Default, StrengthParameter.Default, SizeParameter.Default);

    public static RetroPaletteDithering FromEffect(EffectDefinition effect) =>
        new(effect.Parameter(MethodParameter.Key), effect.Parameter(StrengthParameter.Key), effect.Parameter(SizeParameter.Key));
}

internal sealed record GeneratedRetroPalette(RetroPaletteData Palette, RetroPaletteDithering Dithering, bool Save);

internal sealed class RetroPaletteGeneratorWindow : Window
{
    private static readonly FilePickerFileType ImageFileType = new("Images")
    {
        Patterns = ["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.webp", "*.gif"]
    };

    private readonly RetroPaletteStore _store;
    private readonly Func<CancellationToken, Task<ThumbnailPixels>>? _capture;
    private readonly CancellationTokenSource _stop = new();
    private readonly TextBlock _countLabel = Ui.Text("8", bold: true);
    private readonly TextBlock _sourceLabel = Ui.Text("", 12, StudioColors.Muted);
    private readonly TextBlock _previewError = Ui.Help("");
    private readonly TextBlock _status = Ui.Help("");
    private readonly UniformGrid _swatches = new() { Columns = 8, Margin = new Thickness(-3, 0) };
    private readonly Button _fromImage;
    private readonly Control _previewCard;
    private RetroPaletteAnalysis? _analysis;
    private ThumbnailPixels? _snapshot;
    private bool _busy, _closed;
    private string? _suggestedName;

    internal TextBox PaletteName { get; } = new() { MinHeight = 40, MaxLength = RetroPaletteData.MaxNameLength };
    internal Slider ColorCount { get; } = new() { Minimum = 1, Maximum = RetroPaletteData.MaxColors, Value = 8 };
    internal ComboBox DitherMethod { get; } = new() { MinHeight = 40 };
    internal Slider DitherStrength { get; } = new() { Minimum = 0, Maximum = 1 };
    internal Slider DitherCellSize { get; } = new() { Minimum = 0, Maximum = 1 };
    internal Slider Zoom { get; } = new() { Minimum = 1, Maximum = 8, Value = 1 };
    internal Button CenterViewButton { get; }
    internal RetroPaletteComparison Comparison { get; } = new() { Height = 220 };
    internal Button CaptureFrameButton { get; }
    internal Button UseColorsButton { get; }
    internal Button SaveButton { get; }
    internal ImmutableArray<uint> PreviewColors { get; private set; } = [];
    internal Task PendingOperation { get; private set; } = Task.CompletedTask;
    internal Task Cleanup { get; private set; } = Task.CompletedTask;
    private int RequestedColors => (int)Math.Round(ColorCount.Value);
    private RetroPaletteDithering Dithering =>
        new(Math.Max(0, DitherMethod.SelectedIndex) / (double)(DitherMethod.ItemCount - 1), DitherStrength.Value, DitherCellSize.Value);

    public RetroPaletteGeneratorWindow(RetroPaletteStore store, bool canApply, Func<CancellationToken, Task<ThumbnailPixels>>? capture,
        RetroPaletteDithering dithering)
    {
        _store = store;
        _capture = capture;
        Title = "Fluxelier · Generate retro palette";
        Width = 780;
        Height = 650;
        MinWidth = 550;
        MinHeight = 510;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _fromImage = Ui.Button("From image…", () => _ = FromImage());
        CaptureFrameButton = Ui.Button("Capture frame", () => _ = CaptureFrame());
        CaptureFrameButton.IsVisible = capture is not null;
        _fromImage.MinHeight = CaptureFrameButton.MinHeight = 40;
        AutomationProperties.SetName(PaletteName, "Generated palette name");
        AutomationProperties.SetName(Comparison, "Original and mapped palette preview");
        AutomationProperties.SetName(_swatches, "Generated colors");
        Ui.ConfigureFader(ColorCount, "Number of palette colors");
        ColorCount.SmallChange = ColorCount.TickFrequency = 1;
        ColorCount.LargeChange = 4;
        ColorCount.IsSnapToTickEnabled = true;
        ColorCount.PropertyChanged += (_, change) =>
        {
            if (change.Property != Slider.ValueProperty) return;
            _countLabel.Text = RequestedColors.ToString();
            if (_analysis is { } source && _snapshot is { } snapshot)
                _ = Run(cancellation => RebuildPreview(source, snapshot, cancellation));
        };
        var choices = RetroPaletteDithering.MethodParameter.Choices!;
        DitherMethod.ItemsSource = choices;
        DitherMethod.SelectedIndex = (int)Math.Round(dithering.Method * (choices.Length - 1));
        AutomationProperties.SetName(DitherMethod, "Dithering method");
        DitherMethod.SelectionChanged += (_, _) => UpdateComparison();
        DitherStrength.Value = dithering.Strength;
        var strengthControl = Ui.Fader(DitherStrength, RetroPaletteDithering.StrengthParameter.Label, inlineValue: true);
        DitherStrength.PropertyChanged += (_, change) =>
        {
            if (change.Property == Slider.ValueProperty) UpdateComparison();
        };
        var cellSize = RetroPaletteDithering.SizeParameter;
        DitherCellSize.Value = dithering.CellSize;
        Ui.ConfigureFader(DitherCellSize, cellSize.Label);
        var cellSizeValue = Ui.Text(cellSize.Format(DitherCellSize.Value), 12, StudioColors.Text, bold: true);
        DitherCellSize.PropertyChanged += (_, change) =>
        {
            if (change.Property != Slider.ValueProperty) return;
            cellSizeValue.Text = cellSize.Format(DitherCellSize.Value);
            UpdateComparison();
        };
        var zoomControl = Ui.Fader(Zoom, "Synchronized preview zoom", inlineValue: true);
        Zoom.TickFrequency = Zoom.SmallChange = .25;
        Zoom.LargeChange = 1;
        Zoom.IsSnapToTickEnabled = true;
        Zoom.PropertyChanged += (_, change) =>
        {
            if (change.Property == Slider.ValueProperty) UpdateComparison();
        };
        CenterViewButton = Ui.Button("Center", Comparison.CenterView);
        CenterViewButton.MinHeight = 36;
        AutomationProperties.SetName(CenterViewButton, "Center both preview panes");
        ToolTip.SetTip(CenterViewButton, "Center the crop at the current zoom.");
        ToolTip.SetTip(Comparison, "At a higher zoom, drag either image to move both views.");
        UseColorsButton = Ui.Button("Use colors", () => Accept(save: false));
        SaveButton = Ui.Button(canApply ? "Save and apply" : "Save palette", () => Accept(save: true), "primary");
        var cancel = Ui.Button("Cancel", Close);
        cancel.IsCancel = true;
        var labels = Ui.Columns("*,*", Ui.Text("Original", 12, bold: true), Ui.Text("With palette", 12, StudioColors.Accent, bold: true));
        labels.ColumnSpacing = RetroPaletteComparison.PaneGap;
        _previewError.Foreground = Ui.Brush(StudioColors.Danger);
        _previewError.IsVisible = false;
        Comparison.RenderErrorChanged += message =>
        {
            if (_closed) return;
            _previewError.Text = message is null ? "" : $"Could not render the palette preview. {message}";
            _previewError.IsVisible = message is not null;
        };
        var header = Ui.Columns("*,Auto,170,Auto", _sourceLabel, Ui.Text("Zoom", 12, StudioColors.Muted), zoomControl, CenterViewButton);
        var ditherControls = Ui.Columns("1.15*,*,1.2*",
            Ui.Field("Dithering method", DitherMethod),
            Ui.Field("Dither strength", strengthControl),
            Ui.Field(cellSize.Label, Ui.Columns("*,Auto", DitherCellSize, cellSizeValue)));
        _previewCard = Ui.Card(Ui.Stack(header, labels, Comparison, ditherControls, _previewError), 8);
        _previewCard.IsVisible = false;
        var sources = Ui.Row(_fromImage, CaptureFrameButton);
        var editor = Ui.Stack(Ui.Field("Colors", Ui.Columns("*,30", ColorCount, _countLabel)), _swatches, Ui.Field("Name", PaletteName));
        var root = new Grid { RowDefinitions = new("Auto,Auto,*,Auto"), RowSpacing = 12, Margin = new Thickness(20) };
        Ui.Place(root, sources, 0);
        Ui.Place(root, _previewCard, 0, 1);
        Ui.Place(root, Ui.InspectorScroll(editor), 0, 2);
        Ui.Place(root, Ui.Stack(_status, Ui.DialogFooter(cancel, UseColorsButton, SaveButton)), 0, 3);
        Content = root;
        SizeChanged += (_, change) => Comparison.Height = Math.Clamp(change.NewSize.Height - 420, 110, 250);
        RefreshControls();
        Closed += (_, _) =>
        {
            _closed = true;
            _stop.Cancel();
            Comparison.Clear();
            _snapshot = null;
            _analysis = null;
            Cleanup = Finish();
        };
    }

    internal Task FromImage(string? path = null) => Run(async cancellation =>
    {
        if (path is null)
        {
            var files = await StorageProvider.OpenFilePickerAsync(new()
            {
                Title = "Choose an image for the palette",
                FileTypeFilter = [ImageFileType]
            });
            if (_closed || files.Count == 0) return;
            path = files[0].TryGetLocalPath() ?? throw new IOException("Choose a local image file.");
        }
        _status.Text = "Reading image…";
        var pixels = await Task.Run(() => EffectImageDecoder.Read(path, cancellation), cancellation);
        await ShowSource(pixels, Path.GetFileName(path), Path.GetFileNameWithoutExtension(path), cancellation);
    }, loadingSource: true);

    private Task CaptureFrame()
    {
        if (_capture is null) return Task.CompletedTask;
        return Run(async cancellation =>
        {
            _status.Text = "Reading the current effect input…";
            var pixels = await _capture(cancellation);
            await ShowSource(pixels, "Captured frame", "Frame palette", cancellation);
        }, loadingSource: true);
    }

    private async Task ShowSource(ThumbnailPixels pixels, string label, string name, CancellationToken cancellation)
    {
        var source = await Task.Run(() => RetroPaletteAnalysis.Analyze(pixels, cancellation), cancellation);
        if (_closed) return;
        _sourceLabel.Text = label;
        if (string.IsNullOrWhiteSpace(PaletteName.Text) || PaletteName.Text == _suggestedName)
        {
            var suggestion = new string(name.Where(character => !char.IsControl(character)).Take(RetroPaletteData.MaxNameLength).ToArray()).Trim();
            if (suggestion.Length > 0 && char.IsHighSurrogate(suggestion[^1])) suggestion = suggestion[..^1].TrimEnd();
            _suggestedName = _store.SuggestName(suggestion.Length == 0 ? "Image palette" : suggestion);
            PaletteName.Text = _suggestedName;
        }
        _analysis = source;
        await RebuildPreview(source, pixels, cancellation);
    }

    private async Task RebuildPreview(RetroPaletteAnalysis source, ThumbnailPixels snapshot, CancellationToken cancellation)
    {
        while (!_closed)
        {
            var count = RequestedColors;
            var colors = await Task.Run(() => source.Extract(count, cancellation), cancellation);
            if (_closed) return;
            if (count != RequestedColors) continue;

            _snapshot = snapshot;
            PreviewColors = colors;
            _swatches.Children.Clear();
            foreach (var value in colors)
            {
                var rgb = RgbColor.FromPacked(value);
                var swatch = new Border
                {
                    MinHeight = 28, Margin = new Thickness(3), CornerRadius = new CornerRadius(4),
                    BorderThickness = new Thickness(1), BorderBrush = Ui.Brush(StudioColors.Muted),
                    Background = new SolidColorBrush(Color.FromRgb(rgb.Red, rgb.Green, rgb.Blue))
                };
                AutomationProperties.SetName(swatch, rgb.Hex);
                ToolTip.SetTip(swatch, rgb.Hex);
                _swatches.Children.Add(swatch);
            }
            _previewCard.IsVisible = true;
            UpdateComparison();
            _status.Text = colors.Length < count ? $"This source has {colors.Length} visible colors." : "";
            return;
        }
    }

    private void UpdateComparison()
    {
        if (_closed || _snapshot is not { } pixels || PreviewColors.IsEmpty) return;
        var dither = Dithering;
        Comparison.Show(pixels, PreviewColors, dither.Method, dither.Strength, dither.CellSize, Zoom.Value);
        CenterViewButton.IsEnabled = Zoom.Value > 1;
    }

    private void Accept(bool save)
    {
        if (_busy || _closed || (save ? !SaveButton.IsEnabled : !UseColorsButton.IsEnabled)) return;
        try { Close(new GeneratedRetroPalette(new(PaletteName.Text ?? "", PreviewColors), Dithering, save)); }
        catch (InvalidDataException error) { _status.Text = error.Message; PaletteName.Focus(); }
    }

    private Task Run(Func<CancellationToken, Task> work, bool loadingSource = false)
    {
        if (_closed || _busy) return Task.CompletedTask;
        _busy = true;
        ColorCount.IsEnabled = !loadingSource;
        RefreshControls();
        return PendingOperation = FinishWork(work);
    }

    private async Task FinishWork(Func<CancellationToken, Task> work)
    {
        await Task.Yield();
        try
        {
            _stop.Token.ThrowIfCancellationRequested();
            await work(_stop.Token);
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (Exception error) { if (!_closed) _status.Text = error.Message; }
        finally
        {
            _busy = false;
            if (!_closed)
            {
                ColorCount.IsEnabled = true;
                RefreshControls();
            }
        }
    }

    private void RefreshControls()
    {
        _fromImage.IsEnabled = CaptureFrameButton.IsEnabled = !_busy;
        Zoom.IsEnabled = DitherMethod.IsEnabled = DitherStrength.IsEnabled = DitherCellSize.IsEnabled = _snapshot is not null;
        CenterViewButton.IsEnabled = _snapshot is not null && Zoom.Value > 1;
        UseColorsButton.IsEnabled = !_busy && !PreviewColors.IsEmpty;
        SaveButton.IsEnabled = UseColorsButton.IsEnabled && _store.Loaded;
    }

    private async Task Finish()
    {
        try { await PendingOperation; }
        finally { _stop.Dispose(); }
    }
}
