using System.Collections.Immutable;
using Fluxelier.Core;

namespace Fluxelier.Media;

internal enum CopyAction { Encode, UseExisting, AlreadyHap }

internal sealed record VideoCopyItem(MediaResource Source, (long Size, long Ticks) Stamp, CopyAction Action,
    string Description, MediaMetadata? Metadata = null, long? EstimatedBytes = null)
{
    internal void RequireCurrent()
    {
        if (VideoProxyInspector.Snapshot(Source.Source) != Stamp ||
            Action == CopyAction.UseExisting && !VideoProxyInspector.IsCurrent(Source, Source.Proxy!))
            throw new IOException($"{Source.Name} changed. Check the batch again.");
    }
}

/// <summary>One read-only decision per selected video. Only new encodes consume the storage budget.</summary>
internal sealed class VideoCopyPlan
{
    internal const long Reserve = 2L * 1024 * 1024 * 1024;
    internal string Directory { get; }
    internal VideoCopyKind Kind { get; }
    internal ImmutableArray<VideoCopyItem> Items { get; }
    internal long? FreeBytes { get; }
    internal long? Estimate { get; }
    internal int NewCount { get; }
    internal int Existing { get; }
    internal int AlreadyHap => Items.Length - NewCount - Existing;
    internal double Seconds { get; }
    internal double InputBytes { get; }
    internal bool ShortOnSpace => NeedsSpace(FreeBytes, Estimate);

    internal VideoCopyPlan(string directory, VideoCopyKind kind, ImmutableArray<VideoCopyItem> items, long? freeBytes)
    {
        (Directory, Kind, Items, FreeBytes) = (directory, kind, items, freeBytes);
        var work = items.Where(item => item.Action == CopyAction.Encode).ToArray();
        NewCount = work.Length;
        Existing = items.Count(item => item.Action == CopyAction.UseExisting);
        Seconds = work.Sum(item => item.Metadata!.DurationSeconds!.Value);
        InputBytes = work.Sum(item => (double)item.Stamp.Size);
        Estimate = work.Any(item => item.EstimatedBytes is null) ? null :
            (long)Math.Min(long.MaxValue, work.Sum(item => (decimal)item.EstimatedBytes!.Value));
    }

    // Small copies use variable-rate codecs. Their output size is unknown, but a batch still needs breathing room.
    internal bool NeedsSpace(long? available, long? required) =>
        NewCount > 0 && (Items.Length > 1 || Kind != VideoCopyKind.Small) &&
        available is { } free && (free <= Reserve || required.GetValueOrDefault() > free - Reserve);
}
