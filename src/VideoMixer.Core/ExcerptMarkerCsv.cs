using System.Text;
using Microsoft.VisualBasic.FileIO;

namespace VideoMixer.Core;

public static class ExcerptMarkerCsv
{
    private const int MaximumBytes = 256 * 1024;

    public static async Task<IReadOnlyList<ClipExcerpt>> ReadAsync(string path, double duration, CancellationToken cancellation = default)
    {
        if (!double.IsFinite(duration) || duration is <= 0 or > ClipPlayback.MaximumSeconds)
            throw new InvalidDataException("Importing CSV markers needs a known source duration.");

        var bytes = await AtomicFile.ReadBoundedAsync(path, MaximumBytes, "Choose a CSV file up to 256 KiB.", cancellation)
            .ConfigureAwait(false);
        string csv;
        try { csv = new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF'); }
        catch (DecoderFallbackException error) { throw new InvalidDataException("Save the marker file as UTF-8 CSV.", error); }

        return ReadRows(csv, duration, cancellation);
    }

    private static IReadOnlyList<ClipExcerpt> ReadRows(string csv, double duration, CancellationToken cancellation)
    {
        var header = csv.AsSpan().TrimStart();
        var lineEnd = header.IndexOfAny('\r', '\n');
        if (lineEnd >= 0) header = header[..lineEnd];
        using var parser = new TextFieldParser(new StringReader(csv)) { Delimiters = [header.Contains(';') ? ";" : ","] };
        try
        {
            cancellation.ThrowIfCancellationRequested();
            var columns = parser.ReadFields() ?? [];
            var nameColumn = Array.FindIndex(columns, column => column.Equals("name", StringComparison.OrdinalIgnoreCase));
            var inColumn = Array.FindIndex(columns, column => column.Equals("in", StringComparison.OrdinalIgnoreCase));
            var outColumn = Array.FindIndex(columns, column => column.Equals("out", StringComparison.OrdinalIgnoreCase));
            if (inColumn < 0 || outColumn < 0 || columns.Length != (nameColumn >= 0 ? 3 : 2))
                throw new InvalidDataException("The CSV needs In and Out columns and may include a Name column.");

            var excerpts = new List<ClipExcerpt>();
            while (!parser.EndOfData)
            {
                cancellation.ThrowIfCancellationRequested();
                if (excerpts.Count == ClipExcerptDraft.MaximumEntries)
                    throw new InvalidDataException($"A CSV can contain at most {ClipExcerptDraft.MaximumEntries} marker ranges.");

                var row = excerpts.Count + 2;
                var fields = parser.ReadFields()!;
                if (fields.Length != columns.Length)
                    throw new InvalidDataException($"CSV row {row} has the wrong number of columns.");
                if (!ClipTime.TryParse(fields[inColumn], out var start) || !ClipTime.TryParse(fields[outColumn], out var end))
                    throw new InvalidDataException($"CSV row {row} needs valid In and Out times in seconds or hh:mm:ss.mmm.");

                end = Math.Round(end, 3);
                var range = new ClipPlayback(Math.Round(start, 3), end);
                if (!range.IsValid || end > Math.Round(duration, 3) || range.InSeconds >= duration)
                    throw new InvalidDataException($"CSV row {row} needs Out after In, within the source duration ({ClipTime.Format(duration)}).");

                var name = nameColumn < 0 ? "" : fields[nameColumn];
                if (name.Length > 128 || name.Any(char.IsControl))
                    throw new InvalidDataException($"CSV row {row} has an invalid name. Use up to 128 characters on one line.");
                excerpts.Add(new ClipExcerpt(name.Length == 0 ? $"Marker {excerpts.Count + 1:00}" : name, range));
            }
            if (excerpts.Count == 0) throw new InvalidDataException("The CSV contains no marker ranges.");
            return excerpts;
        }
        catch (MalformedLineException error)
        {
            throw new InvalidDataException($"Invalid CSV quoting at line {error.LineNumber}.", error);
        }
    }
}
