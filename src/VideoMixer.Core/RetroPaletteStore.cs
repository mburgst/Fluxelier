using System.Collections.Immutable;
using System.Text.Json;

namespace VideoMixer.Core;

/// <summary>Local color libraries are independent of set and preset snapshots.</summary>
public sealed partial class RetroPaletteStore(string path)
{
    public const int MaxPalettes = 128;
    private const int LibraryVersion = 1;
    private const int MaxBytes = 512 * 1024;
    private static readonly StringComparer NameComparer = StringComparer.OrdinalIgnoreCase;
    private sealed record Library(int Version, ImmutableArray<RetroPaletteData> Palettes);
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, MaxDepth = 8 };
    private readonly BoundedLibraryFile _file = new(path, MaxBytes, "Palette library", "512 KiB");
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _fingerprint;
    public bool Loaded { get; private set; }
    public ImmutableArray<RetroPaletteData> Palettes { get; private set; } = [];
    public static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "VideoMixer", "retro-palettes", "library.json");

    public string SuggestName(string name)
    {
        var reserved = Palettes.Select(palette => palette.Name).ToHashSet(NameComparer);
        return reserved.Contains(name) ? FindCopyName(name, reserved) : name;
    }

    public async Task LoadAsync(CancellationToken cancellation = default)
    {
        await _gate.WaitAsync(cancellation);
        try
        {
            Loaded = false;
            var bytes = await _file.ReadAsync(cancellation);
            var library = bytes is null ? new Library(LibraryVersion, []) :
                JsonSerializer.Deserialize<Library>(bytes, Options) ?? throw new InvalidDataException("Empty palette library.");
            if (library.Version != LibraryVersion || library.Palettes.IsDefault || library.Palettes.Length > MaxPalettes)
                throw new InvalidDataException("Unsupported or oversized palette library.");
            ValidateNames(library.Palettes);
            cancellation.ThrowIfCancellationRequested();
            Palettes = library.Palettes;
            _fingerprint = BoundedLibraryFile.Fingerprint(bytes);
            Loaded = true;
        }
        finally { _gate.Release(); }
    }

    public async Task SaveAsync(RetroPaletteData palette, RetroPaletteData? previous = null,
        CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(palette);
        await _gate.WaitAsync(cancellation);
        try
        {
            EnsureLoaded();
            var index = previous is null ? -1 : SavedIndex(previous);
            if (index < 0) CheckCapacity(1);
            if (Palettes.Any(item => !ReferenceEquals(item, previous) && NameComparer.Equals(item.Name, palette.Name)))
                throw new InvalidDataException("A palette with that name already exists. Choose it to edit or use a different name.");
            var next = index < 0 ? Palettes.Add(palette) : Palettes.SetItem(index, palette);
            await WriteLibraryAsync(next, cancellation);
        }
        finally { _gate.Release(); }
    }

    public async Task DeleteAsync(RetroPaletteData palette, CancellationToken cancellation = default)
    {
        await _gate.WaitAsync(cancellation);
        try
        {
            EnsureLoaded();
            await WriteLibraryAsync(Palettes.RemoveAt(SavedIndex(palette)), cancellation);
        }
        finally { _gate.Release(); }
    }

    private int SavedIndex(RetroPaletteData palette)
    {
        for (var i = 0; i < Palettes.Length; i++)
            if (ReferenceEquals(Palettes[i], palette)) return i;
        throw new InvalidOperationException("The selected palette changed. Reload the library.");
    }

    private void EnsureLoaded()
    {
        if (!Loaded) throw new InvalidOperationException("Reload the palette library before making changes.");
    }

    private void CheckCapacity(int added)
    {
        if (added > MaxPalettes - Palettes.Length)
            throw new InvalidDataException($"The library holds up to {MaxPalettes} palettes and has room for {MaxPalettes - Palettes.Length} more.");
    }

    private static void ValidateNames(ImmutableArray<RetroPaletteData> palettes)
    {
        var names = new HashSet<string>(NameComparer);
        foreach (var palette in palettes)
            if (palette is null || !names.Add(palette.Name))
                throw new InvalidDataException("The file contains an empty palette or a repeated palette name.");
    }

    private async Task WriteLibraryAsync(ImmutableArray<RetroPaletteData> palettes, CancellationToken cancellation)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new Library(LibraryVersion, palettes), Options);
        await _file.WriteAsync(bytes, _fingerprint, cancellation);
        Palettes = palettes;
        _fingerprint = BoundedLibraryFile.Fingerprint(bytes);
    }
}
