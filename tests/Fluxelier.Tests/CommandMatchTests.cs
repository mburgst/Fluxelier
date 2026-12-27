using Fluxelier.Core;
using Xunit;

namespace Fluxelier.Tests;

public sealed class CommandMatchTests
{
    [Theory]
    [InlineData("", "Open output", null, 0)]
    [InlineData("out", "Open output", null, 0)]
    [InlineData("OUTPUT open", "Open output", null, 0)]
    [InlineData("put", "Open output", null, 2)]
    [InlineData("beamer", "Open output", "screen beamer", 1)]
    [InlineData("eam", "Open output", "screen beamer", 3)]
    [InlineData("open beamer", "Open output", "screen beamer", 1)]
    [InlineData("camera", "Open output", "screen beamer", null)]
    [InlineData("open camera", "Open output", null, null)]
    public void BeginningsOfWordsCountMoreThanMiddlesAndNamesMoreThanOtherWords(string query, string name, string? other, int? rank) =>
        Assert.Equal(rank, CommandMatch.Rank(query, name, other));
}
