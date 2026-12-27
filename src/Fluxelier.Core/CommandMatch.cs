namespace Fluxelier.Core;

/// <summary>Finds commands by any words of their name, in any order.</summary>
public static class CommandMatch
{
    /// <summary>Lower is better. Null if a word of the query occurs neither in the name nor in the other words for it.</summary>
    public static int? Rank(string query, string name, string? otherWords = null)
    {
        var total = 0;
        foreach (var word in query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var rank = name.StartsWith(word, StringComparison.OrdinalIgnoreCase) ? 0 : Find(word, name, 1, 3) ?? Find(word, otherWords, 2, 4);
            if (rank is null) return null;
            total += rank.Value;
        }
        return total;
    }

    /// <summary>The beginning of a word counts more than its middle.</summary>
    private static int? Find(string word, string? text, int beginning, int middle)
    {
        int? found = null;
        for (var at = text?.IndexOf(word, StringComparison.OrdinalIgnoreCase) ?? -1; at >= 0; at = text!.IndexOf(word, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            if (at == 0 || !char.IsLetterOrDigit(text![at - 1])) return beginning;
            found = middle;
        }
        return found;
    }
}
