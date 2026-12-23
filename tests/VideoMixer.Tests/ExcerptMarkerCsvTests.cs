using System.Text;
using VideoMixer.Core;
using Xunit;

namespace VideoMixer.Tests;

public class ExcerptMarkerCsvTests
{
    [Theory]
    [InlineData("\uFEFF\r\nName,In,Out\r\n\"Intro, \"\"A\"\"\",0.1,00:00:00.900\r\n,1.25,2\r\n")]
    [InlineData("Out;IN;name\n00:00:00,900;0,1;\"Intro, \"\"A\"\"\"\n\n2;1,25;\n")]
    public async Task ReadsBothSeparatorsWithTitlesAndSourceTimes(string csv)
    {
        var excerpts = await Read(csv);
        Assert.Equal(new ClipExcerpt("Intro, \"A\"", new(.1, .9)), excerpts[0]);
        Assert.Equal(new ClipExcerpt("Marker 02", new(1.25, 2)), excerpts[1]);
    }

    [Fact]
    public async Task UnnamedRangesKeepFileOrderAndMayRepeat()
    {
        var excerpts = await Read("in,out\n1,2\n0,1\n1,2\n");
        Assert.Equal(new[] { new ClipPlayback(1, 2), new(0, 1), new(1, 2) }, excerpts.Select(e => e.Playback));
        Assert.Equal("Marker 01", excerpts[0].Name);
    }

    [Theory]
    [InlineData("", "needs In and Out")]
    [InlineData("in,out,out\n0,1,2\n", "needs In and Out")]
    [InlineData("name,time\nPoint,0.5\n", "needs In and Out")]
    [InlineData("in,out\n", "contains no marker ranges")]
    [InlineData("in,out\n0,1\n1,2,extra\n", "row 3 has the wrong number")]
    [InlineData("in,out\n0,1\nNaN,2\n", "row 3 needs valid In and Out")]
    [InlineData("in,out\n0,1\n2,1\n", "row 3 needs Out after In")]
    [InlineData("in,out\n0,1\n2,3.01\n", "row 3 needs Out after In")]
    [InlineData("in,out\n0,0.0001\n", "row 2 needs Out after In")]
    [InlineData("name,in,out\n\"broken,0,1\n", "Invalid CSV quoting at line 2")]
    [InlineData("name,in,out\n\"first\nsecond\",0,1\n", "row 2 has an invalid name")]
    public async Task RejectsInvalidFilesAsAWhole(string csv, string error)
    {
        Assert.Contains(error, (await Assert.ThrowsAsync<InvalidDataException>(() => Read(csv))).Message);
    }

    [Fact]
    public async Task EnforcesSizeRangeCountAndCancellation()
    {
        var rows = string.Concat(Enumerable.Repeat("0,1\n", ClipExcerptDraft.MaximumEntries));
        Assert.Equal(ClipExcerptDraft.MaximumEntries, (await Read("in,out\n" + rows)).Count);
        Assert.Contains("at most", (await Assert.ThrowsAsync<InvalidDataException>(() => Read("in,out\n" + rows + "0,1\n"))).Message);
        Assert.Contains("256 KiB", (await Assert.ThrowsAsync<InvalidDataException>(() => Read(new string(' ', 256 * 1024 + 1)))).Message);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Read("in,out\n0,1", new CancellationToken(canceled: true)));
    }

    private static async Task<IReadOnlyList<ClipExcerpt>> Read(string csv, CancellationToken cancellation = default)
    {
        var path = Path.Combine(Path.GetTempPath(), $"fluxelier-markers-{Guid.NewGuid():N}.csv");
        try
        {
            await File.WriteAllTextAsync(path, csv, Encoding.UTF8);
            return await ExcerptMarkerCsv.ReadAsync(path, 3, cancellation);
        }
        finally { File.Delete(path); }
    }
}
