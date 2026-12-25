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
            Assert.True(settings.Save());

            var loaded = UserSettings.Load(path);
            Assert.Equal(["SET 9", "set 11", "set 10", "set 8", "set 7", "set 6", "set 5", "set 4"],
                loaded.RecentSets.Select(set => Path.GetFileName(set).Replace(".mix.json", "")));
            Assert.Equal((720, 60, "DJ clock"), (loaded.RecordingHeight, loaded.RecordingFramesPerSecond, loaded.MidiClockDevice));
            loaded.RemoveRecentSet(loaded.RecentSets[0]);
            Assert.Equal(7, loaded.RecentSets.Count);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ broken")]
    [InlineData("null")]
    [InlineData("{\"RecentSets\":null,\"RecordingHeight\":99,\"RecordingFramesPerSecond\":-1}")]
    public void DamagedFilesStartWithTheDefaults(string content)
    {
        var path = Path.Combine(Path.GetTempPath(), "Fluxelier-settings-" + Guid.NewGuid() + ".json");
        try
        {
            File.WriteAllText(path, content);
            var settings = UserSettings.Load(path);
            Assert.Empty(settings.RecentSets);
            Assert.Equal((1080, 30), (settings.RecordingHeight, settings.RecordingFramesPerSecond));
        }
        finally { File.Delete(path); }
    }
}
