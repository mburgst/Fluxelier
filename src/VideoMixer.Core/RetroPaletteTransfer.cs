using System.Collections.Immutable;
using System.Text.Json;

namespace VideoMixer.Core;

public sealed partial class RetroPaletteStore
{
    public const string FileExtension = ".palette.json";
    public const string PackageExtension = ".palettepack.json";
    private const string PaletteFormat = "Fluxelier.RetroPalette";
    private const string PackageFormat = "Fluxelier.RetroPalettePackage";
    private const int TransferVersion = 1;
    private const string SizeError = "Palette transfer file exceeds 512 KiB.";
    private sealed record TransferFile(string Format, int Version, ImmutableArray<RetroPaletteData> Palettes);

    public Task ExportAsync(string path, RetroPaletteData palette, CancellationToken cancellation = default) =>
        WriteTransferAsync(path, new(PaletteFormat, TransferVersion, [palette]), cancellation);

    public Task ExportPackageAsync(string path, IReadOnlyList<RetroPaletteData> palettes, CancellationToken cancellation = default)
    {
        if (palettes.Count is < 1 or > MaxPalettes)
            throw new InvalidDataException($"Choose between 1 and {MaxPalettes} saved palettes to export.");
        return WriteTransferAsync(path, new(PackageFormat, TransferVersion, palettes.ToImmutableArray()), cancellation);
    }

    public async Task<ImmutableArray<RetroPaletteData>> ImportAsync(string path, CancellationToken cancellation = default)
    {
        var bytes = await AtomicFile.ReadBoundedAsync(path, MaxBytes, SizeError, cancellation);
        var transfer = JsonSerializer.Deserialize<TransferFile>(bytes, Options) ??
            throw new InvalidDataException("Empty palette transfer file.");
        ValidateTransfer(transfer);
        await _gate.WaitAsync(cancellation);
        try
        {
            EnsureLoaded();
            CheckCapacity(transfer.Palettes.Length);
            var localNames = Palettes.Select(palette => palette.Name).ToHashSet(NameComparer);
            var reserved = localNames.Concat(transfer.Palettes.Select(palette => palette.Name)).ToHashSet(NameComparer);
            var additions = ImmutableArray.CreateBuilder<RetroPaletteData>(transfer.Palettes.Length);
            foreach (var palette in transfer.Palettes)
            {
                if (!localNames.Contains(palette.Name))
                {
                    additions.Add(palette);
                    continue;
                }
                var name = FindCopyName(palette.Name, reserved);
                reserved.Add(name);
                additions.Add(new(name, palette.Colors));
            }
            var imported = additions.MoveToImmutable();
            await WriteLibraryAsync(Palettes.AddRange(imported), cancellation);
            return imported;
        }
        finally { _gate.Release(); }
    }

    private Task WriteTransferAsync(string path, TransferFile transfer, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        ValidateTransfer(transfer);
        var destination = Path.GetFullPath(path);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (string.Equals(destination, _file.FilePath, comparison) ||
            string.Equals(destination, _file.FilePath + ".lock", comparison))
            throw new InvalidOperationException("Choose a separate file for the export.");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(transfer, Options);
        if (bytes.Length > MaxBytes) throw new InvalidDataException(SizeError);
        return AtomicFile.ReplaceAsync(destination, bytes, cancellation);
    }

    private static void ValidateTransfer(TransferFile transfer)
    {
        if (transfer.Version != TransferVersion || transfer.Format is not (PaletteFormat or PackageFormat))
            throw new InvalidDataException("Unsupported retro palette file or package.");
        if (transfer.Palettes.IsDefaultOrEmpty || transfer.Palettes.Length > MaxPalettes ||
            transfer.Format == PaletteFormat && transfer.Palettes.Length != 1)
            throw new InvalidDataException("The file contains an invalid number of palettes.");
        ValidateNames(transfer.Palettes);
    }

    private static string FindCopyName(string name, HashSet<string> reserved)
    {
        for (var number = 2; ; number++)
        {
            var suffix = FormattableString.Invariant($" ({number})");
            var length = Math.Min(name.Length, RetroPaletteData.MaxNameLength - suffix.Length);
            if (char.IsHighSurrogate(name[length - 1])) length--;
            var candidate = name[..length].TrimEnd() + suffix;
            if (!reserved.Contains(candidate)) return candidate;
        }
    }
}
