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
            Assert.True(settings.Save());

            var loaded = UserSettings.Load(path);
            Assert.Equal(["SET 9", "set 11", "set 10", "set 8", "set 7", "set 6", "set 5", "set 4"],
                loaded.RecentSets.Select(set => Path.GetFileName(set).Replace(".mix.json", "")));
            Assert.Equal((720, 60, "DJ clock"), (loaded.RecordingHeight, loaded.RecordingFramesPerSecond, loaded.MidiClockDevice));
            Assert.Equal(("Mixer", "{id}", true, true, true, 1.5), (loaded.Audio.SourceName, loaded.Audio.SourceId, loaded.Audio.SourceIsOutput,
                loaded.Audio.Tempo, loaded.Audio.Record, loaded.Audio.Sensitivity));
            Assert.Equal([1, 0, 8], loaded.Audio.Macros);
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
    public void DamagedFilesStartWithTheDefaults(string content, double attack = 20, double sensitivity = 1)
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
        }
        finally { File.Delete(path); }
    }
}
