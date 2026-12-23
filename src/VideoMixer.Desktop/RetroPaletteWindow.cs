using System.Collections.Immutable;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using VideoMixer.Core;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

internal sealed record RetroPaletteApplication(RetroPaletteData Palette, double? DitherMethod, double? DitherStrength, double? DitherSize);

internal sealed class RetroPaletteWindow : Window
{
    private sealed record ColorRow(Control View, TextBox Hex, Button Remove);
    private static readonly FilePickerFileType PaletteFileType = new("Retro palette") { Patterns = ["*" + RetroPaletteStore.FileExtension] };
    private static readonly FilePickerFileType PackageFileType = new("Retro palette package") { Patterns = ["*" + RetroPaletteStore.PackageExtension] };

    private readonly RetroPaletteStore _store;
    private readonly Func<CancellationToken, Task<ThumbnailPixels>>? _captureFrame;
    private readonly Func<bool>? _targetMatches;
    private readonly RetroPaletteDithering _initialDithering;
    private readonly CancellationTokenSource _stop = new();
    private readonly StackPanel _colorList = Ui.Stack();
    private readonly TextBlock _status = Ui.Help("");
    private readonly List<ColorRow> _colors = [];
    private readonly Button _newPalette, _reload, _export;
    private readonly MenuItem _exportOne;
    private readonly Grid _editor;
    private Task _work = Task.CompletedTask;
    private bool _updating, _busy, _closed;
    private double? _ditherMethod, _ditherStrength, _ditherSize;

    internal TextBox PaletteName { get; } = new()
    {
        MinHeight = 40, MaxLength = RetroPaletteData.MaxNameLength, PlaceholderText = "Palette name"
    };
    internal ListBox SavedPalettes { get; } = new();
    internal Button AddColorButton { get; }
    internal Button ApplyButton { get; }
    internal Button SaveButton { get; }
    internal Button SaveAndApplyButton { get; }
    internal Button DeleteButton { get; }
    internal Button ImportButton { get; }
    internal Button GenerateButton { get; }
    internal Window? ActionDialog { get; private set; }
    internal Task PendingOperation => _work;
    internal Task Cleanup { get; private set; } = Task.CompletedTask;
    internal TextBox ColorInput(int index) => _colors[index].Hex;
    internal RetroPaletteApplication ApplicationFor(RetroPaletteData palette) => new(palette, _ditherMethod, _ditherStrength, _ditherSize);

    private RetroPaletteData? Selected => SavedPalettes.SelectedItem as RetroPaletteData;

    public RetroPaletteWindow(RetroPaletteStore store, RetroPaletteData? initial = null, bool canApply = true,
        Func<CancellationToken, Task<ThumbnailPixels>>? captureFrame = null, Func<bool>? targetMatches = null,
        RetroPaletteDithering? dithering = null)
    {
        _store = store;
        _captureFrame = captureFrame;
        _targetMatches = targetMatches;
        _initialDithering = dithering ?? RetroPaletteDithering.Default;
        Title = "Fluxelier · Retro palettes";
        Width = 760;
        Height = 540;
        MinWidth = 610;
        MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        AutomationProperties.SetName(PaletteName, "Palette name");
        AutomationProperties.SetName(SavedPalettes, "Saved palettes");
        ScrollViewer.SetAllowAutoHide(SavedPalettes, false);
        ScrollViewer.SetHorizontalScrollBarVisibility(SavedPalettes, ScrollBarVisibility.Disabled);
        SavedPalettes.ItemTemplate = new FuncDataTemplate<RetroPaletteData>((palette, _) => PaletteSummary(palette));
        SavedPalettes.SelectionChanged += (_, _) =>
        {
            if (_updating) return;
            if (Selected is { } selected)
            {
                FillEditor(selected);
                _status.Text = "";
            }
            else RefreshControls();
        };
        _newPalette = Ui.Button("New palette", () =>
        {
            SavedPalettes.SelectedItem = null;
            FillEditor(null);
            _status.Text = "";
            PaletteName.Focus();
        });
        _reload = Ui.Button("Reload", () => _ = Reload(Selected));
        GenerateButton = Ui.Button("Generate…", () => _ = GeneratePalette());
        ImportButton = Ui.Button("Import…", () => _ = ImportPalettes());
        DeleteButton = Ui.Button("Delete…", () => _ = DeletePalette());
        AutomationProperties.SetName(DeleteButton, "Delete selected palette");
        _exportOne = new MenuItem { Header = "Selected palette…" };
        var exportPackage = new MenuItem { Header = "Palette package…" };
        _exportOne.Click += (_, _) => _ = ExportPalette();
        exportPackage.Click += (_, _) => _ = ExportPackage();
        _export = new Button
        {
            Content = "Export",
            Flyout = new MenuFlyout { Items = { _exportOne, exportPackage } }
        };
        foreach (var button in new[] { _newPalette, _reload, GenerateButton, ImportButton, _export, DeleteButton }) button.MinHeight = 40;
        AddColorButton = Ui.Button("Add color", () =>
        {
            if (_colors.Count >= RetroPaletteData.MaxColors) return;
            AddColor("").Focus();
            RefreshControls();
        });
        ApplyButton = Ui.Button("Apply", Apply);
        SaveButton = Ui.Button("Save palette", () => Save(apply: false), canApply ? null : "primary");
        SaveAndApplyButton = Ui.Button("Save and apply", () => Save(apply: true), "primary");
        ApplyButton.IsVisible = SaveAndApplyButton.IsVisible = canApply;
        var close = Ui.Button("Close", Close);
        close.IsCancel = true;

        _editor = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 8 };
        Ui.Place(_editor, Ui.Stack(Ui.Field("Name", PaletteName), Ui.Help("Colors · #RRGGBB or #RGB")), 0);
        Ui.Place(_editor, Ui.InspectorScroll(_colorList), 0, 1);
        Ui.Place(_editor, AddColorButton, 0, 2);
        Content = BuildContent(close);
        FillEditor(initial);
        Opened += (_, _) => _ = Reload(initial);
        Closed += (_, _) =>
        {
            _closed = true;
            _stop.Cancel();
            if (ActionDialog is { IsVisible: true } dialog) dialog.Close();
            Cleanup = Finish();
        };
    }

    private Grid BuildContent(Button close)
    {
        var library = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 8 };
        Ui.Place(library, Ui.Columns("*,Auto", Ui.Text("Saved palettes", 14, bold: true), _reload), 0);
        Ui.Place(library, SavedPalettes, 0, 1);
        Ui.Place(library, Ui.Columns("*,*", _newPalette, DeleteButton), 0, 2);
        var body = new Grid { ColumnDefinitions = new("*,1.35*"), ColumnSpacing = 12 };
        Ui.Place(body, Ui.Card(library, 12), 0);
        Ui.Place(body, Ui.Card(_editor, 12), 1);
        var root = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 14, Margin = new Thickness(20) };
        Ui.Place(root, Ui.Columns("*,Auto,Auto,Auto", Ui.Text("Retro palettes", 22, bold: true), GenerateButton, ImportButton, _export), 0);
        Ui.Place(root, body, 0, 1);
        Ui.Place(root, Ui.Stack(_status, Ui.DialogFooter(close, SaveButton, ApplyButton, SaveAndApplyButton)), 0, 2);
        return root;
    }

    internal static Control PaletteSummary(RetroPaletteData? palette)
    {
        if (palette is null) return Ui.Text("");
        var colors = Ui.Row(palette.Colors.Take(8).Select(value =>
        {
            var rgb = RgbColor.FromPacked(value);
            return (Control)new Border
            {
                Width = 14, Height = 9, CornerRadius = new CornerRadius(2),
                Background = new SolidColorBrush(Color.FromRgb(rgb.Red, rgb.Green, rgb.Blue))
            };
        }).ToArray());
        colors.Spacing = 3;
        var item = Ui.Stack(Ui.Text(palette.Name), colors);
        item.Spacing = 3;
        ToolTip.SetTip(item, palette.Name);
        return item;
    }

    private void FillEditor(RetroPaletteData? palette, bool keepDithering = false)
    {
        if (!keepDithering) _ditherMethod = _ditherStrength = _ditherSize = null;
        PaletteName.Text = palette?.Name ?? "";
        _colors.Clear();
        _colorList.Children.Clear();
        foreach (var color in palette?.Colors ?? [0x000000u, 0xFFFFFFu])
            AddColor(RgbColor.FromPacked(color).Hex);
        RefreshControls();
    }

    private TextBox AddColor(string value)
    {
        var hex = new TextBox { Text = value, MinHeight = 40, PlaceholderText = "#RRGGBB" };
        var swatch = new Border
        {
            Width = 40, Height = 33, CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(1), BorderBrush = Ui.Brush(StudioColors.Muted)
        };
        void SetSwatch() => swatch.Background = RgbColor.TryParse(hex.Text, out var color)
            ? new SolidColorBrush(Color.FromRgb(color.Red, color.Green, color.Blue)) : null;
        hex.TextChanged += (_, _) => SetSwatch();
        SetSwatch();
        var remove = new Button { Content = "Remove", MinHeight = 40 };
        var row = new ColorRow(Ui.Columns("40,*,Auto", swatch, hex, remove), hex, remove);
        remove.Click += (_, _) =>
        {
            if (_colors.Count <= 1) return;
            _colors.Remove(row);
            _colorList.Children.Remove(row.View);
            RefreshControls();
        };
        _colors.Add(row);
        _colorList.Children.Add(row.View);
        return hex;
    }

    private void RefreshControls()
    {
        _editor.IsEnabled = _newPalette.IsEnabled = _reload.IsEnabled = ApplyButton.IsEnabled = GenerateButton.IsEnabled = !_busy;
        ImportButton.IsEnabled = SaveButton.IsEnabled = SaveAndApplyButton.IsEnabled = !_busy && _store.Loaded;
        SavedPalettes.IsEnabled = _export.IsEnabled = ImportButton.IsEnabled && !_store.Palettes.IsEmpty;
        DeleteButton.IsEnabled = _exportOne.IsEnabled = SavedPalettes.IsEnabled && Selected is not null;
        AddColorButton.IsEnabled = _colors.Count < RetroPaletteData.MaxColors;
        for (var i = 0; i < _colors.Count; i++)
        {
            var row = _colors[i];
            row.Remove.IsEnabled = _colors.Count > 1;
            AutomationProperties.SetName(row.Hex, $"Color {i + 1} hex");
            AutomationProperties.SetName(row.Remove, $"Remove color {i + 1}");
        }
    }

    private RetroPaletteData? ReadDraft()
    {
        var colors = ImmutableArray.CreateBuilder<uint>(_colors.Count);
        for (var i = 0; i < _colors.Count; i++)
        {
            if (!RgbColor.TryParse(_colors[i].Hex.Text, out var color))
            {
                _status.Text = $"Enter a hex code for color {i + 1}.";
                _colors[i].Hex.Focus();
                return null;
            }
            colors.Add(color.Packed);
        }
        try { return new(PaletteName.Text ?? "", colors.MoveToImmutable()); }
        catch (InvalidDataException error) { _status.Text = error.Message; PaletteName.Focus(); return null; }
    }

    private void Apply()
    {
        if (!_closed && !_busy && ApplyButton.IsVisible && ReadDraft() is { } palette) Close(palette);
    }

    private void Save(bool apply)
    {
        if (!SaveButton.IsEnabled || (apply && !SaveAndApplyButton.IsVisible) || ReadDraft() is not { } palette) return;
        var previous = Selected;
        _ = Run(cancellation => SaveDraft(palette, previous, apply, cancellation));
    }

    private async Task SaveDraft(RetroPaletteData palette, RetroPaletteData? previous, bool apply, CancellationToken cancellation)
    {
        if (apply && _targetMatches?.Invoke() == false)
            throw new InvalidOperationException("The effect or set changed. You can still save the palette to the library.");
        _status.Text = "Saving palette…";
        await _store.SaveAsync(palette, previous, cancellation);
        if (_closed) return;
        if (apply) Close(palette);
        else
        {
            RefreshList(palette);
            FillEditor(palette, keepDithering: true);
            _status.Text = $"Saved “{palette.Name}”.";
        }
    }

    private Task GeneratePalette() => Run(async cancellation =>
    {
        var canApply = ApplyButton.IsVisible;
        var dithering = _initialDithering with
        {
            Method = _ditherMethod ?? _initialDithering.Method,
            Strength = _ditherStrength ?? _initialDithering.Strength,
            CellSize = _ditherSize ?? _initialDithering.CellSize
        };
        var generator = new RetroPaletteGeneratorWindow(_store, canApply, _captureFrame, dithering);
        var generated = await ShowActionDialog<GeneratedRetroPalette?>(generator);
        await generator.Cleanup;
        if (_closed || generated is null) return;

        SavedPalettes.SelectedItem = null;
        FillEditor(generated.Palette);
        if (canApply)
        {
            if (generated.Dithering.Method != _initialDithering.Method) _ditherMethod = generated.Dithering.Method;
            if (generated.Dithering.Strength != _initialDithering.Strength) _ditherStrength = generated.Dithering.Strength;
            if (generated.Dithering.CellSize != _initialDithering.CellSize) _ditherSize = generated.Dithering.CellSize;
        }
        _status.Text = _ditherMethod is not null || _ditherStrength is not null || _ditherSize is not null ?
            "Dithering changes are ready to apply with the palette." : "";
        if (generated.Save) await SaveDraft(generated.Palette, previous: null, canApply, cancellation);
    });

    private Task Reload(RetroPaletteData? previous)
    {
        return Run(async cancellation =>
        {
            _status.Text = "Loading palettes…";
            await _store.LoadAsync(cancellation);
            if (_closed) return;
            RefreshList(previous is null ? null : _store.Palettes.FirstOrDefault(palette =>
                palette.Name == previous.Name && palette.Colors.AsSpan().SequenceEqual(previous.Colors.AsSpan())));
            _status.Text = "";
        });
    }

    private void RefreshList(RetroPaletteData? selection)
    {
        _updating = true;
        try
        {
            SavedPalettes.ItemsSource = _store.Palettes.OrderBy(palette => palette.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
            SavedPalettes.SelectedItem = selection;
        }
        finally { _updating = false; }
    }

    internal Task ImportPalettes(string? path = null)
    {
        if (!ImportButton.IsEnabled) return Task.CompletedTask;
        return Run(async cancellation =>
        {
            if (path is null)
            {
                var files = await StorageProvider.OpenFilePickerAsync(new()
                {
                    Title = "Import a retro palette or package",
                    FileTypeFilter = [new("Retro palettes and packages")
                    {
                        Patterns = ["*" + RetroPaletteStore.FileExtension, "*" + RetroPaletteStore.PackageExtension]
                    }]
                });
                if (_closed || files.Count == 0) return;
                path = files[0].TryGetLocalPath() ?? throw new IOException("Choose a local palette file.");
            }
            var previous = Selected;
            var imported = await _store.ImportAsync(path, cancellation);
            if (_closed) return;
            RefreshList(previous);
            _status.Text = imported.Length == 1 ? $"Imported “{imported[0].Name}”." : $"Imported {imported.Length} palettes.";
        });
    }

    internal Task ExportPalette(string? path = null)
    {
        if (!_store.Loaded || Selected is not { } selected) return Task.CompletedTask;
        return Run(cancellation => Export(path, [selected], package: false, cancellation));
    }

    internal Task ExportPackage(string? path = null)
    {
        if (!_store.Loaded || _store.Palettes.IsEmpty) return Task.CompletedTask;
        return Run(async cancellation =>
        {
            var choices = new RetroPalettePackageWindow(_store.Palettes, Selected);
            var selection = await ShowActionDialog<RetroPaletteData[]?>(choices);
            if (_closed || selection is null) return;
            await Export(path, selection, package: true, cancellation);
        });
    }

    private async Task Export(string? path, RetroPaletteData[] palettes, bool package, CancellationToken cancellation)
    {
        if (path is null)
        {
            var type = package ? PackageFileType : PaletteFileType;
            var extension = package ? RetroPaletteStore.PackageExtension : RetroPaletteStore.FileExtension;
            var file = await StorageProvider.SaveFilePickerAsync(new()
            {
                Title = package ? "Export retro palette package" : "Export selected retro palette",
                SuggestedFileName = (package ? "Retro palettes" : "Retro palette") + extension,
                DefaultExtension = extension.TrimStart('.'),
                FileTypeChoices = [type],
                ShowOverwritePrompt = true
            });
            if (_closed || file is null) return;
            path = file.TryGetLocalPath() ?? throw new IOException("Choose a local file for the export.");
        }
        if (package) await _store.ExportPackageAsync(path, palettes, cancellation);
        else await _store.ExportAsync(path, palettes[0], cancellation);
        if (!_closed)
            _status.Text = package ? $"Exported {palettes.Length} palettes in one package." : $"Exported “{palettes[0].Name}”.";
    }

    private Task DeletePalette()
    {
        if (!DeleteButton.IsEnabled || Selected is not { } palette) return Task.CompletedTask;
        return Run(async cancellation =>
        {
            var confirmed = await ShowActionDialog<bool>(new RetroPaletteDeleteWindow(palette.Name));
            if (_closed || !confirmed) return;
            await _store.DeleteAsync(palette, cancellation);
            if (_closed) return;
            RefreshList(null);
            FillEditor(null);
            _status.Text = $"Deleted “{palette.Name}” from the library.";
        });
    }

    private async Task<T> ShowActionDialog<T>(Window dialog)
    {
        ActionDialog = dialog;
        try { return await dialog.ShowToolDialog<T>(this); }
        finally { ActionDialog = null; }
    }

    private Task Run(Func<CancellationToken, Task> operation)
    {
        if (_closed || _busy) return Task.CompletedTask;
        _busy = true;
        RefreshControls();
        return _work = RunOperation(operation);
    }

    private async Task RunOperation(Func<CancellationToken, Task> operation)
    {
        await Task.Yield();
        try
        {
            var cancellation = _stop.Token;
            cancellation.ThrowIfCancellationRequested();
            await operation(cancellation);
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (Exception error) { if (!_closed) _status.Text = error.Message; }
        finally
        {
            _busy = false;
            if (!_closed) RefreshControls();
        }
    }

    private async Task Finish()
    {
        try { await _work; }
        finally { _stop.Dispose(); }
    }
}

public sealed partial class MainWindow
{
    private bool _editingRetroPalette;

    private async Task EditRetroPalette(EffectAddress address, EffectDefinition effect, RetroPaletteStore? store = null)
    {
        if (_closing || _editingRetroPalette || !CanEdit()) return;
        var project = _engine.Project;
        var previous = effect.CustomPalette;
        var revision = _engine.PerformanceLockRevision;
        bool TargetMatches() => !_closing && ReferenceEquals(project, _engine.Project) &&
            !_engine.PerformanceLocked && revision == _engine.PerformanceLockRevision &&
            ReferenceEquals(previous, effect.CustomPalette) &&
            _engine.EffectsAt(address)?.Any(stage => ReferenceEquals(effect, stage)) == true;

        async Task<ThumbnailPixels> CaptureFrame(CancellationToken cancellation)
        {
            if (!TargetMatches()) throw new InvalidOperationException("The effect or set changed. Reopen the palette editor.");
            var layer = address.LayerId is { } id ? _engine.Find(id) : null;
            var playback = layer?.PlaybackRevision;
            var frame = await _preview.CaptureEffectInputAsync(effect.Id, cancellation);
            if (!TargetMatches()) throw new InvalidOperationException("The effect or set changed. Reopen the palette editor.");
            if (layer?.PlaybackRevision != playback) throw new InvalidOperationException("The clip has changed. Capture the current frame again.");
            return frame;
        }

        var dithering = RetroPaletteDithering.FromEffect(_engine.SamplePerformance().Resolve(effect));
        var draft = await OpenRetroPalettes(previous, canApply: true, CaptureFrame, TargetMatches, store, dithering);
        if (draft is null || _closing || !CanEdit(revision)) return;
        if (!ReferenceEquals(project, _engine.Project) ||
            !_engine.SetEffectRetroPalette(address, effect, previous, draft.Palette, draft.DitherMethod, draft.DitherStrength, draft.DitherSize))
        {
            SetStatus("The selected effect changed. Open the palette editor again.");
            return;
        }
        SetStatus($"Palette applied · {draft.Palette.Name}");
    }

    private async Task<RetroPaletteApplication?> OpenRetroPalettes(RetroPaletteData? initial = null, bool canApply = false,
        Func<CancellationToken, Task<ThumbnailPixels>>? captureFrame = null, Func<bool>? targetMatches = null,
        RetroPaletteStore? store = null, RetroPaletteDithering? dithering = null)
    {
        if (_closing || _editingRetroPalette) return null;
        _editingRetroPalette = true;
        try
        {
            var editor = new RetroPaletteWindow(store ?? new(RetroPaletteStore.DefaultPath), initial, canApply, captureFrame, targetMatches, dithering);
            var palette = await editor.ShowToolDialog<RetroPaletteData?>(this);
            await editor.Cleanup;
            return palette is null ? null : editor.ApplicationFor(palette);
        }
        finally { _editingRetroPalette = false; }
    }
}
