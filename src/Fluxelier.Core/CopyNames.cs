namespace Fluxelier.Core;

internal static class CopyNames
{
    /// <summary>Appends " (2)", " (3)" … within the length limit, without splitting a surrogate pair.</summary>
    public static string FindFree(string name, HashSet<string> reserved, int maximumLength)
    {
        for (var number = 2; ; number++)
        {
            var suffix = FormattableString.Invariant($" ({number})");
            var length = Math.Min(name.Length, maximumLength - suffix.Length);
            if (char.IsHighSurrogate(name[length - 1])) length--;
            var candidate = name[..length].TrimEnd() + suffix;
            if (!reserved.Contains(candidate)) return candidate;
        }
    }
}
