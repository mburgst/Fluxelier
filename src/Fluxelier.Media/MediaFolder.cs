using System.Globalization;
using Fluxelier.Core;

namespace Fluxelier.Media;

/// <param name="Kind">What the file becomes as a clip, or null for a folder.</param>
public sealed record MediaFolderEntry(string Path, string Name, SourceKind? Kind);

/// <param name="Complete">False if there was more than the browser shows.</param>
public sealed record MediaFolderPage(string Path, string? Parent, IReadOnlyList<MediaFolderEntry> Entries, bool Complete);

/// <summary>Lists the folders and usable files of a place. A slow or lost drive can block for seconds, so this never belongs on the interface thread.</summary>
public static class MediaFolder
{
    public const int MaximumEntries = 4000, MaximumSearchedFolders = 4000;
    private static readonly EnumerationOptions Visible = new() { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };

    public static MediaFolderPage Read(string path, CancellationToken cancellation = default)
    {
        path = Path.GetFullPath(path);
        var (folders, files) = (new List<MediaFolderEntry>(), new List<MediaFolderEntry>());
        var complete = Collect(new DirectoryInfo(path), folders, files, _ => true, cancellation);
        folders.Sort(ByName);
        files.Sort(ByName);
        return new(path, Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(path)), [.. folders, .. files], complete);
    }

    /// <summary>Finds files whose name has all words, in this folder first and then in the folders below it.</summary>
    public static MediaFolderPage Search(string path, string words, CancellationToken cancellation = default)
    {
        path = Path.GetFullPath(path);
        var wanted = words.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        bool Matches(string name) => wanted.All(word => name.Contains(word, StringComparison.CurrentCultureIgnoreCase));
        var found = new List<MediaFolderEntry>();
        var waiting = new Queue<string>([path]);
        var complete = true;
        for (var searched = 0; waiting.Count > 0; searched++)
        {
            if (searched >= MaximumSearchedFolders || found.Count >= MaximumEntries) { complete = false; break; }
            var (folders, files) = (new List<MediaFolderEntry>(), new List<MediaFolderEntry>());
            try { complete &= Collect(new DirectoryInfo(waiting.Dequeue()), folders, files, Matches, cancellation); }
            catch (Exception error) when (searched > 0 && error is IOException or UnauthorizedAccessException) { continue; }
            folders.Sort(ByName);
            files.Sort(ByName);
            found.AddRange(folders.Where(folder => Matches(folder.Name)));
            found.AddRange(files);
            foreach (var folder in folders) waiting.Enqueue(folder.Path);
        }
        return new(path, Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(path)), found.Count > MaximumEntries ? found[..MaximumEntries] : found, complete);
    }

    private static bool Collect(DirectoryInfo place, List<MediaFolderEntry> folders, List<MediaFolderEntry> files, Func<string, bool> fits, CancellationToken cancellation)
    {
        foreach (var item in place.EnumerateFileSystemInfos("*", Visible))
        {
            cancellation.ThrowIfCancellationRequested();
            if (item is DirectoryInfo folder)
            {
                // A link can lead back to its own parent.
                if (folder.LinkTarget is null) folders.Add(new(folder.FullName, folder.Name, null));
            }
            else if (MediaImport.KindOf(item.Name) is { } kind && fits(item.Name)) files.Add(new(item.FullName, Path.GetFileNameWithoutExtension(item.Name), kind));
            if (folders.Count + files.Count >= MaximumEntries) return false;
        }
        return true;
    }

    private static int ByName(MediaFolderEntry left, MediaFolderEntry right) => CompareNames(left.Name, right.Name);

    /// <summary>Compares names the way people number them, so that Loop 2 comes before Loop 10.</summary>
    public static int CompareNames(string left, string right)
    {
        var (a, b) = (0, 0);
        while (a < left.Length && b < right.Length)
        {
            var (numberA, numberB) = (RunLength(left, a), RunLength(right, b));
            int order;
            if (numberA > 0 && numberB > 0)
            {
                var first = left.AsSpan(a, numberA).TrimStart('0');
                var second = right.AsSpan(b, numberB).TrimStart('0');
                order = first.Length != second.Length ? first.Length - second.Length : first.SequenceCompareTo(second);
                (a, b) = (a + numberA, b + numberB);
            }
            else order = string.Compare(left, a++, right, b++, 1, CultureInfo.CurrentCulture, CompareOptions.IgnoreCase);
            if (order != 0) return order;
        }
        var rest = left.Length - a - (right.Length - b);
        return rest != 0 ? rest : string.CompareOrdinal(left, right);
    }

    private static int RunLength(string text, int start)
    {
        var end = start;
        while (end < text.Length && char.IsAsciiDigit(text[end])) end++;
        return end - start;
    }
}
