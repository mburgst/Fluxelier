using Fluxelier.Core;
using Xunit;

namespace Fluxelier.Tests;

public sealed class UserSettingsTests
{
    [Fact]
    public void RecentSetsKeepTheLatestOrderAndSurviveARestart()
    {
        var folder = Directory.CreateTempSubdirectory("Fluxelier-settings-").FullName;
        try
        {
            var path = Path.Combine(folder, "new", "settings.json");
            var settings = UserSettings.Load(path);
            for (var i = 0; i < 12; i++) settings.AddRecentSet(Path.Combine(folder, $"set {i}.mix.json"));
            settings.AddRecentSet(Path.Combine(folder, "SET 9.mix.json"));
            settings.RecordingHeight = 720;
            settings.RecordingFramesPerSecond = 60;
            settings.MidiClockDevice = "DJ clock";
            settings.Audio = new() { SourceName = "Mixer", SourceId = "{id}", SourceIsOutput = true, Tempo = true, Record = true, Macros = [1, 0, 8], Sensitivity = 1.5 };
            settings.Remote = new() { Port = 9100, Key = new string('a', 32) };
            var output = new OutputPlacement { Feed = Guid.NewGuid(), Screen = new("Beamer", 1920, 0, 1280, 800), Index = 1, FullScreen = true };
            settings.Unattended = new() { Enabled = true, SetPath = path, Playback = UnattendedPlayback.Feeds, DelaySeconds = 5, LockEdits = false, Outputs = [output] };
            Assert.True(settings.Save());

            var loaded = UserSettings.Load(path);
            Assert.Equal(["SET 9", "set 11", "set 10", "set 8", "set 7", "set 6", "set 5", "set 4"],
                loaded.RecentSets.Select(set => Path.GetFileName(set).Replace(".mix.json", "")));
            Assert.Equal((720, 60, "DJ clock"), (loaded.RecordingHeight, loaded.RecordingFramesPerSecond, loaded.MidiClockDevice));
            Assert.Equal(("Mixer", "{id}", true, true, true, 1.5), (loaded.Audio.SourceName, loaded.Audio.SourceId, loaded.Audio.SourceIsOutput,
                loaded.Audio.Tempo, loaded.Audio.Record, loaded.Audio.Sensitivity));
            Assert.Equal([1, 0, 8], loaded.Audio.Macros);
            Assert.Equal((9100, new string('a', 32)), (loaded.Remote.Port, loaded.Remote.Key));
            Assert.Equal((true, path, UnattendedPlayback.Feeds, 5, false),
                (loaded.Unattended.Enabled, loaded.Unattended.SetPath, loaded.Unattended.Playback, loaded.Unattended.DelaySeconds, loaded.Unattended.LockEdits));
            Assert.Equal([output], loaded.Unattended.Outputs);
            loaded.RemoveRecentSet(loaded.RecentSets[0]);
            Assert.Equal(7, loaded.RecentSets.Count);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ broken")]
    [InlineData("null")]
    [InlineData("{\"RecentSets\":null,\"RecordingHeight\":99,\"RecordingFramesPerSecond\":-1,\"Audio\":null}")]
    [InlineData("{\"Audio\":{\"SourceName\":\" \",\"SourceId\":\"lost\",\"Macros\":[-1,9],\"AttackMilliseconds\":0,\"Sensitivity\":0}}", 5, .25)]
    [InlineData("{\"Audio\":{\"Macros\":null}}")]
    [InlineData("{\"Remote\":null,\"Unattended\":null}")]
    [InlineData("{\"Remote\":{\"Port\":80,\"Key\":\"short\"},\"Unattended\":{\"Enabled\":true,\"SetPath\":\" \",\"Playback\":9,\"DelaySeconds\":0,\"Outputs\":[null]}}", 20, 1, 3)]
    public void DamagedFilesStartWithTheDefaults(string content, double attack = 20, double sensitivity = 1, int delay = 10)
    {
        var path = Path.Combine(Path.GetTempPath(), "Fluxelier-settings-" + Guid.NewGuid() + ".json");
        try
        {
            File.WriteAllText(path, content);
            var settings = UserSettings.Load(path);
            Assert.Empty(settings.RecentSets);
            Assert.Equal((1080, 30), (settings.RecordingHeight, settings.RecordingFramesPerSecond));
            Assert.Equal((null, null, attack, sensitivity),
                (settings.Audio.SourceName, settings.Audio.SourceId, settings.Audio.AttackMilliseconds, settings.Audio.Sensitivity));
            Assert.Equal([0, 0, 0], settings.Audio.Macros);
            Assert.Equal((8765, null), (settings.Remote.Port, settings.Remote.Key));
            Assert.Equal((false, null, UnattendedPlayback.None, delay),
                (settings.Unattended.Enabled, settings.Unattended.SetPath, settings.Unattended.Playback, settings.Unattended.DelaySeconds));
            Assert.Empty(settings.Unattended.Outputs);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void OutputsFindTheirScreenAfterWindowsRenumbersThem()
    {
        ScreenPlace desk = new("Desk", 0, 0, 1920, 1080), left = new("TV", 1920, 0, 1920, 1080), right = new("TV", 3840, 0, 1920, 1080);
        var output = new OutputPlacement { Screen = right, Index = 2 };
        Assert.Equal(2, output.FindScreen([desk, left, right]));
        Assert.Equal(0, output.FindScreen([right, desk, left]));
        // Both screens moved: the same model and size counts, and the number decides between two equal ones.
        Assert.Equal(2, output.FindScreen([desk, left with { X = -1920 }, right with { X = -3840 }]));
        Assert.Equal(1, output.FindScreen([desk, left]));
        // Some drivers report no name.
        Assert.Equal(1, output.FindScreen([desk, new(null, 3840, 0, 1280, 720)]));
        Assert.Equal(2, output.FindScreen([desk, desk, new(null, 0, 1080, 1920, 1080)]));
        Assert.Null(output.FindScreen([desk]));
        Assert.Null(output.FindScreen([]));
    }
}
