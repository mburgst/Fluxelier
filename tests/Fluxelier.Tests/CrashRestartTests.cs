using Fluxelier.Core;
using Xunit;

namespace Fluxelier.Tests;

public sealed class CrashRestartTests
{
    [Fact]
    public void ThePauseGrowsUntilTheProgramRunsForAWhile()
    {
        var restart = new CrashRestart();
        var soon = TimeSpan.FromSeconds(20);
        Assert.Equal([3, 6, 12, 24, 48, 96, 192, 300, 300], Enumerable.Range(0, 9).Select(_ => restart.Next(-1, soon)!.Value.TotalSeconds));
        Assert.Equal(3, restart.Next(1, TimeSpan.FromHours(2))!.Value.TotalSeconds);
        Assert.Null(restart.Next(0, soon));
    }
}
