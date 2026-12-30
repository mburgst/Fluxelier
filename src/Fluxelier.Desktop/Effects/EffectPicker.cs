using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

/// <summary>Finds an effect by name, by category, among the favorites or among the last ones used. One click adds it.</summary>
internal sealed class EffectPicker : Grid
{
    private const int All = 0, Favorites = 1, Recent = 2, FirstKind = 3, MaximumRecent = 12;
    private static readonly string[] Categories = ["All effects", "Favorites", "Last used", "Color & grading", "Blur & light", "Key & mask",
        "Motion & timing", "Distortion", "Texture & stylize", "Model depth", "Your own filters"];

    private readonly HashSet<EffectKind> _favorites = [];
    private readonly List<EffectKind> _recent = [];
    private readonly ListBox _categories = new() { ItemsSource = Categories, SelectedIndex = All, Width = 144, Height = 396 };
    private readonly TextBlock _empty = Ui.Help("");
    private readonly TextBlock _count = Ui.Text("", 12, StudioColors.Muted);
    private readonly TextBlock _hint = Ui.Text("", 11, StudioColors.Muted);
    internal TextBlock Destination { get; } = Ui.Text("", 12, StudioColors.Text, true);
    internal Button TryFirst { get; }
    internal EffectDemo? Demo { get; private set; }
    private bool _favoritesLoaded, _writingFavorites, _refreshing;

    internal TextBox Search { get; } = new() { PlaceholderText = "Search effects, controls or categories…", MinHeight = 40 };
    internal ListBox Results { get; } = new() { Height = 396 };
    /// <summary>The second value keeps the list open for another effect.</summary>
    internal event Action<EffectKind, bool>? Chosen;
    internal event Action<string>? Status;

    public EffectPicker()
    {
        Width = 568;
        Background = Ui.Brush(StudioColors.Background);
        ColumnDefinitions = new("Auto,*");
        RowDefinitions = new("Auto,Auto,Auto");
        (ColumnSpacing, RowSpacing) = (8, 8);
        AutomationProperties.SetName(Search, "Find an effect");
        AutomationProperties.SetName(_categories, "Effect category");
        AutomationProperties.SetName(Results, "Effects");
        _categories.ItemTemplate = new FuncDataTemplate<string>((name, _) => name is null ? null : Ui.Text(name, 13));
        Results.ItemTemplate = new FuncDataTemplate<EffectDescriptor>((effect, _) => effect is null ? null : Row(effect));
        _empty.Margin = new Thickness(12);
        _empty.VerticalAlignment = VerticalAlignment.Top;
        _empty.IsHitTestVisible = false;
        TryFirst = Ui.Button("Try first", ToggleDemo);
        TryFirst.MinHeight = 40;
        ToolTip.SetTip(TryFirst, "Try effects on the Prism generator before adding them to the chain");
        var header = Ui.Columns("*,Auto,Auto", Search, _count, TryFirst);
        header.ColumnSpacing = 10;
        SetColumnSpan(header, 2);
        Ui.Place(this, header, 0);
        Ui.Place(this, _categories, 0, 1);
        Ui.Place(this, Results, 1, 1);
        Ui.Place(this, _empty, 1, 1);
        // Long clip and group names must never widen the demo column at the expense of the list.
        Destination.MaxWidth = EffectDemo.PaneWidth;
        Ui.Place(this, Destination, 0, 2);
        Ui.Place(this, _hint, 1, 2);
        UpdateMode();
        Results.SelectionChanged += (_, _) =>
        {
            if (!_refreshing) Demo?.SelectEffect(Results.SelectedItem as EffectDescriptor);
        };

        Search.PropertyChanged += (_, change) =>
        {
            if (change.Property == TextBox.TextProperty) Filter();
        };
        _categories.SelectionChanged += (_, _) =>
        {
            if (_refreshing) return;
            // A category shows everything in it, also when something was typed before.
            Search.Text = "";
            Filter();
        };
        Results.Tapped += (_, args) =>
        {
            if (args.Source is Visual visual && visual.FindAncestorOfType<Button>(includeSelf: true) is null &&
                visual.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.Content is EffectDescriptor effect)
            {
                if (Demo is null) Chosen?.Invoke(effect.Kind, args.KeyModifiers.HasFlag(KeyModifiers.Shift));
                else Results.SelectedItem = effect;
            }
        };
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        Filter();
    }

    internal static int Category(EffectKind kind) => kind switch
    {
        EffectKind.Blur or EffectKind.Bloom or EffectKind.LightRays or EffectKind.ReliefLight or EffectKind.Halation
            or EffectKind.VintageGlass or EffectKind.AnamorphicStreaks or EffectKind.TiltShift or EffectKind.Vignette
            or EffectKind.LightLeak or EffectKind.DirectionalBlur or EffectKind.RadialBlur => FirstKind + 1,
        EffectKind.AlphaContour or EffectKind.LumaKey or EffectKind.ChromaKey or EffectKind.ShapeMask or EffectKind.ImageMask
            or EffectKind.HandCutout or EffectKind.FrameDifference => FirstKind + 2,
        EffectKind.BeatPulse or EffectKind.BeatMotion or EffectKind.Strobe or EffectKind.Trails or EffectKind.Echo
            or EffectKind.Feedback or EffectKind.BeatMultiEcho or EffectKind.SlitScan or EffectKind.Freeze or EffectKind.BeatStutter
            or EffectKind.MotionParticles or EffectKind.AutoScroll or EffectKind.CameraShake => FirstKind + 3,
        EffectKind.Mirror or EffectKind.Zoom or EffectKind.Rotate or EffectKind.Kaleidoscope or EffectKind.Twirl
            or EffectKind.WaveDistortion or EffectKind.Transform or EffectKind.PrismaticShards or EffectKind.ImageParticles
            or EffectKind.FluidWarp or EffectKind.LumaMesh or EffectKind.Displacement or EffectKind.PolarWarp => FirstKind + 4,
        EffectKind.Pixelate or EffectKind.Posterize or EffectKind.Threshold or EffectKind.EdgeDetect or EffectKind.Halftone
            or EffectKind.Scanlines or EffectKind.Crt or EffectKind.Vhs or EffectKind.VhsGlitch or EffectKind.Dither1Bit or EffectKind.FilmGrain
            or EffectKind.ContourLines or EffectKind.PixelSorting or EffectKind.RetroPalette or EffectKind.Stipple or EffectKind.BlockShuffle => FirstKind + 5,
        _ when ModelDepthEffects.Supports(kind) => FirstKind + 6,
        EffectKind.IsfFilter => FirstKind + 7,
        _ => FirstKind
    };

    private Grid Row(EffectDescriptor effect)
    {
        var name = Ui.Text(effect.Name, 13, bold: true);
        var description = Ui.Text(effect.Description, 12, StudioColors.Muted);
        description.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
        description.MaxLines = 2;
        var text = Ui.Stack(name, description);
        text.Spacing = 1;
        ToolTip.SetTip(text, effect.Description + "\n" + ControlsOf(effect));
        var favorite = _favorites.Contains(effect.Kind);
        var star = Ui.WithIcon(Ui.Button("Favorite", () => _ = ToggleFavorite(effect.Kind), "quiet"), favorite ? IconKind.StarFilled : IconKind.Star, IconRoom.IconOnly, 14);
        star.IsEnabled = _favoritesLoaded && !_writingFavorites;
        star.MinWidth = star.MinHeight = 32;
        star.Padding = new Thickness(0);
        if (favorite) star.Foreground = Ui.Brush(StudioColors.Accent);
        AutomationProperties.SetName(star, (favorite ? "Remove from favorites: " : "Add to favorites: ") + effect.Name);
        ToolTip.SetTip(star, favorite ? "Remove from the favorites" : "Add to the favorites");
        return Ui.Columns("*,Auto", text, star);
    }

    private void ToggleDemo()
    {
        if (Demo is not null) EndDemo();
        else BeginDemo();
        Search.Focus();
    }

    internal void BeginDemo()
    {
        if (Demo is not null) return;
        Demo = new EffectDemo(kind => Chosen?.Invoke(kind, false));
        Ui.Place(this, Demo, 0, 1);
        Demo.SelectEffect(Results.SelectedItem as EffectDescriptor);
        UpdateMode();
    }

    internal void EndDemo()
    {
        if (Demo is null) return;
        Children.Remove(Demo);
        Demo.Dispose();
        Demo = null;
        UpdateMode();
    }

    private void UpdateMode()
    {
        _categories.IsVisible = Demo is null;
        Destination.IsVisible = Demo is not null;
        SetColumn(_hint, Demo is null ? 0 : 1);
        SetColumnSpan(_hint, Demo is null ? 2 : 1);
        TryFirst.Content = Demo is null ? "Try first" : "Exit demo";
        _hint.Text = Demo is null
            ? "Click or Enter adds · Shift keeps this list open · ★ saves a favorite · Ctrl+F searches"
            : "Ctrl+Enter adds with defaults · Esc closes";
    }

    private void OnKey(object? sender, KeyEventArgs args)
    {
        if (args.Key == Key.F && args.KeyModifiers == KeyModifiers.Control)
        {
            Search.Focus();
            Search.SelectAll();
        }
        else if (args.Key == Key.Enter && args.Source is not Button)
        {
            if (Results.SelectedItem is EffectDescriptor effect && (Demo is null || args.KeyModifiers == KeyModifiers.Control))
                Chosen?.Invoke(effect.Kind, args.KeyModifiers.HasFlag(KeyModifiers.Shift));
        }
        else if (ReferenceEquals(args.Source, Search) && args.Key is Key.Down or Key.Up && Results.ItemCount > 0)
        {
            Results.SelectedIndex = Math.Clamp(Results.SelectedIndex + (args.Key == Key.Down ? 1 : -1), 0, Results.ItemCount - 1);
            Results.ScrollIntoView(Results.SelectedIndex);
        }
        else return;
        args.Handled = true;
    }

    internal static string ControlsOf(EffectDescriptor effect) => string.Join(" · ",
        EffectParameters.For(effect.Kind).Select(parameter => parameter.Label).Prepend(effect.Parameter));

    private static readonly Dictionary<EffectKind, string> SearchTerms = EffectCatalog.All.ToDictionary(
        effect => effect.Kind, effect => string.Join(" ", effect.Description, Categories[Category(effect.Kind)], ControlsOf(effect),
            string.Join(" ", EffectParameters.For(effect.Kind).SelectMany(parameter => parameter.Choices ?? []))));

    private void Filter(bool preserveSelection = false)
    {
        var words = (Search.Text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        // The search looks everywhere, so nobody has to know the category of an effect.
        if (words.Length > 0 && _categories.SelectedIndex != All)
        {
            _refreshing = true;
            _categories.SelectedIndex = All;
            _refreshing = false;
        }
        var category = _categories.SelectedIndex;
        IEnumerable<EffectDescriptor> effects = category switch
        {
            Favorites => EffectCatalog.All.Where(effect => _favorites.Contains(effect.Kind)),
            Recent => _recent.Select(EffectCatalog.Get),
            >= FirstKind => EffectCatalog.All.Where(effect => Category(effect.Kind) == category),
            _ => EffectCatalog.All
        };
        var chosen = (Results.SelectedItem as EffectDescriptor)?.Kind;
        bool InName(EffectDescriptor effect, string word) => effect.Name.Contains(word, StringComparison.OrdinalIgnoreCase);
        var matches = effects.Where(effect => words.All(word => InName(effect, word) ||
                SearchTerms[effect.Kind].Contains(word, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(effect => effect.Name.Equals(Search.Text?.Trim(), StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(effect => words.Count(word => InName(effect, word))).ToArray();
        _count.Text = matches.Length == 1 ? "1 effect" : $"{matches.Length} effects";
        _refreshing = true;
        Results.ItemsSource = matches;
        Results.SelectedItem = (words.Length == 0 || preserveSelection ? matches.FirstOrDefault(effect => effect.Kind == chosen) : null) ?? matches.FirstOrDefault();
        _refreshing = false;
        Demo?.SelectEffect(Results.SelectedItem as EffectDescriptor);
        if (Results.SelectedIndex >= 0) Results.ScrollIntoView(Results.SelectedIndex);
        _empty.Text = category switch
        {
            Favorites => "The star next to an effect puts it here.",
            Recent => "The effects that you add appear here.",
            _ => "No effects found. Try fewer words or search for a control."
        };
        _empty.IsVisible = matches.Length == 0;
    }

    /// <summary>Called when the list opens.</summary>
    internal void Open()
    {
        Search.Text = "";
        Filter();
        Dispatcher.UIThread.Post(() => Search.Focus(), DispatcherPriority.Input);
        _ = LoadFavorites();
    }

    internal void Remember(EffectKind kind)
    {
        _recent.Remove(kind);
        _recent.Insert(0, kind);
        if (_recent.Count > MaximumRecent) _recent.RemoveAt(MaximumRecent);
        if (_categories.SelectedIndex == Recent) Filter();
    }

    private static string FavoritesPath => Path.Combine(Path.GetDirectoryName(AppLog.FilePath)!, "effect-favorites.json");

    private async Task LoadFavorites()
    {
        if (_favoritesLoaded || _writingFavorites) return;
        try
        {
            var kinds = await EffectCatalogPreferences.ReadFavoritesAsync(FavoritesPath);
            _favorites.UnionWith(kinds);
            _favoritesLoaded = true;
            Filter(preserveSelection: true);
        }
        catch (Exception error) { Status?.Invoke("Effect favorites · " + error.Message); }
    }

    private async Task ToggleFavorite(EffectKind kind)
    {
        if (!_favoritesLoaded || _writingFavorites) return;
        var next = _favorites.ToHashSet();
        if (!next.Add(kind)) next.Remove(kind);
        _writingFavorites = true;
        try
        {
            await EffectCatalogPreferences.SaveFavoritesAsync(FavoritesPath, next);
            _favorites.Clear();
            _favorites.UnionWith(next);
        }
        catch (Exception error) { Status?.Invoke("Effect favorites · " + error.Message); }
        finally
        {
            _writingFavorites = false;
            Filter(preserveSelection: true);
        }
    }
}
