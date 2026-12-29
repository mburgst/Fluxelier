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
    private bool _favoritesLoaded, _writingFavorites, _refreshing;

    internal TextBox Search { get; } = new() { PlaceholderText = "Find an effect…", MinHeight = 40 };
    internal ListBox Results { get; } = new() { Height = 396 };
    /// <summary>The second value keeps the list open for another effect.</summary>
    internal event Action<EffectKind, bool>? Chosen;
    internal event Action<string>? Status;

    public EffectPicker()
    {
        Width = 520;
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
        SetColumnSpan(Search, 2);
        Ui.Place(this, Search, 0);
        Ui.Place(this, _categories, 0, 1);
        Ui.Place(this, Results, 1, 1);
        Ui.Place(this, _empty, 1, 1);
        var hint = Ui.Text("Click adds · Shift+click adds and stays here · ★ keeps a favorite", 11, StudioColors.Muted);
        SetColumnSpan(hint, 2);
        Ui.Place(this, hint, 0, 2);

        Search.TextChanged += (_, _) => Filter();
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
                Chosen?.Invoke(effect.Kind, args.KeyModifiers.HasFlag(KeyModifiers.Shift));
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
            or EffectKind.MotionParticles => FirstKind + 3,
        EffectKind.Mirror or EffectKind.Zoom or EffectKind.Rotate or EffectKind.Kaleidoscope or EffectKind.Twirl
            or EffectKind.WaveDistortion or EffectKind.Transform or EffectKind.PrismaticShards or EffectKind.ImageParticles
            or EffectKind.FluidWarp or EffectKind.LumaMesh or EffectKind.Displacement => FirstKind + 4,
        EffectKind.Pixelate or EffectKind.Posterize or EffectKind.Threshold or EffectKind.EdgeDetect or EffectKind.Halftone
            or EffectKind.Scanlines or EffectKind.Crt or EffectKind.Vhs or EffectKind.VhsGlitch or EffectKind.Dither1Bit or EffectKind.FilmGrain
            or EffectKind.ContourLines or EffectKind.PixelSorting or EffectKind.RetroPalette => FirstKind + 5,
        _ when ModelDepthEffects.Supports(kind) => FirstKind + 6,
        EffectKind.IsfFilter => FirstKind + 7,
        _ => FirstKind
    };

    private Grid Row(EffectDescriptor effect)
    {
        var name = Ui.Text(effect.Name, 13, bold: true);
        var description = Ui.Text(effect.Description, 11, StudioColors.Muted);
        var text = Ui.Stack(name, description);
        text.Spacing = 1;
        ToolTip.SetTip(text, effect.Description);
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

    private void OnKey(object? sender, KeyEventArgs args)
    {
        if (args.Key == Key.Enter && args.Source is not Button)
        {
            if (Results.SelectedItem is EffectDescriptor effect) Chosen?.Invoke(effect.Kind, args.KeyModifiers.HasFlag(KeyModifiers.Shift));
        }
        else if (ReferenceEquals(args.Source, Search) && args.Key is Key.Down or Key.Up && Results.ItemCount > 0)
        {
            Results.SelectedIndex = Math.Clamp(Results.SelectedIndex + (args.Key == Key.Down ? 1 : -1), 0, Results.ItemCount - 1);
            Results.ScrollIntoView(Results.SelectedIndex);
        }
        else return;
        args.Handled = true;
    }

    private void Filter()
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
        var matches = effects.Where(effect => words.All(word => effect.Name.Contains(word, StringComparison.OrdinalIgnoreCase) ||
                effect.Description.Contains(word, StringComparison.OrdinalIgnoreCase) || Categories[Category(effect.Kind)].Contains(word, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(effect => words.Length > 0 && words.All(word => effect.Name.Contains(word, StringComparison.OrdinalIgnoreCase))).ToArray();
        Results.ItemsSource = matches;
        Results.SelectedItem = (words.Length == 0 ? matches.FirstOrDefault(effect => effect.Kind == chosen) : null) ?? matches.FirstOrDefault();
        if (Results.SelectedIndex >= 0) Results.ScrollIntoView(Results.SelectedIndex);
        _empty.Text = category switch
        {
            Favorites => "The star next to an effect puts it here.",
            Recent => "The effects that you add appear here.",
            _ => "No effect has this name. Try another word."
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
            Filter();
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
            Filter();
        }
    }
}
