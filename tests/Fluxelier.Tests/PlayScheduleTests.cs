using Fluxelier.Core;
using Xunit;

namespace Fluxelier.Tests;

public sealed class PlayScheduleTests
{
    /// <summary>Starts on Friday, March 5, 2027, in the time zone of the computer.</summary>
    private sealed class Clock : TimeProvider
    {
        private static readonly DateTime Start = new(2027, 3, 5, 0, 0, 0, DateTimeKind.Unspecified);
        public double Seconds { get; set; }
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public override long TimestampFrequency => 1_000_000;
        public override long GetTimestamp() => (long)Math.Round(Seconds * TimestampFrequency);
        public override DateTimeOffset GetUtcNow() => new(Start.AddSeconds(Seconds), TimeSpan.Zero);
        public void Set(int day, int hour, int minute = 0, int second = 0) =>
            Seconds = (new DateTime(2027, 3, day, hour, minute, second) - Start).TotalSeconds;
    }
    private static TimeOnly At(int hour, int minute = 0) => new(hour, minute);
    private static DateTime On(int day, int hour, int minute = 0) => new(2027, 3, day, hour, minute, 0);
    private static ClipDefinition Slide(string name, PlaySchedule? schedule = null, SourceKind kind = SourceKind.Image) =>
        new() { Kind = kind, Name = name, Source = Path.GetFullPath(name + ".png"), Slide = schedule is null ? null : new(Schedule: schedule) };

    [Fact]
    public void AllPartsHaveToMatch()
    {
        var happyHour = new PlaySchedule(new(2027, 3, 1), new(2027, 3, 12), ScheduleDays.Weekdays, At(17), At(19));
        Assert.True(happyHour.IsActive(On(5, 17)));
        Assert.True(happyHour.IsActive(On(5, 18, 59)));
        Assert.False(happyHour.IsActive(On(5, 19)));
        Assert.False(happyHour.IsActive(On(5, 16, 59)));
        Assert.False(happyHour.IsActive(On(6, 18))); // Saturday.
        Assert.True(happyHour.IsActive(On(12, 18)));
        Assert.False(happyHour.IsActive(On(15, 18)));
        Assert.Equal(On(5, 17), happyHour.NextStart(On(5, 16, 59)));
        Assert.Equal(On(8, 17), happyHour.NextStart(On(5, 17)));
        Assert.Null(happyHour.NextStart(On(12, 17)));
        Assert.Equal("Mon–Fri · 17:00–19:00 · 1 Mar 2027 – 12 Mar 2027", happyHour.Summary);
    }

    [Fact]
    public void AWindowAfterMidnightBelongsToTheEveningBefore()
    {
        // Friday and Saturday night, for the last time on Saturday the 13th.
        var party = new PlaySchedule(null, new(2027, 3, 13), ScheduleDays.Friday | ScheduleDays.Saturday, At(22), At(4));
        Assert.True(party.IsActive(On(5, 23)));
        Assert.True(party.IsActive(On(6, 3, 59)));
        Assert.False(party.IsActive(On(6, 4)));
        Assert.True(party.IsActive(On(7, 1)));  // Sunday morning is still Saturday night.
        Assert.False(party.IsActive(On(7, 23)));
        Assert.False(party.IsActive(On(5, 1))); // Friday morning is Thursday night.
        Assert.True(party.IsActive(On(14, 2)));
        Assert.False(party.IsActive(On(19, 23)));
        Assert.Equal("Fri, Sat · 22:00–04:00 the next day · until 13 Mar 2027", party.Summary);
    }

    [Theory]
    [InlineData(ScheduleDays.All, "Every day")]
    [InlineData(ScheduleDays.Weekend, "Sat, Sun")]
    [InlineData(ScheduleDays.Monday | ScheduleDays.Wednesday | ScheduleDays.Friday | ScheduleDays.Saturday | ScheduleDays.Sunday, "Mon, Wed, Fri–Sun")]
    public void DaysAreSummarized(ScheduleDays days, string text) => Assert.Equal(text, new PlaySchedule(Days: days).Summary);

    [Fact]
    public void OpenEndsAndImpossiblePlans()
    {
        Assert.True(new PlaySchedule().IsAlways);
        Assert.Equal("Every day · from 18:00", new PlaySchedule(Start: At(18)).Summary);
        Assert.True(new PlaySchedule(Start: At(18)).IsActive(On(5, 23, 59)));
        Assert.False(new PlaySchedule(Start: At(18)).IsActive(On(5, 0)));
        Assert.True(new PlaySchedule(End: At(11)).IsActive(On(5, 0)));
        Assert.False(new PlaySchedule(End: At(11)).IsActive(On(5, 11)));
        Assert.False(new PlaySchedule(Days: ScheduleDays.None).IsValid);
        Assert.False(new PlaySchedule(Days: (ScheduleDays)128).IsValid);
        Assert.False(new PlaySchedule(new(2027, 3, 2), new(2027, 3, 1)).IsValid);
        Assert.True(new PlaySchedule(new(2027, 3, 1), new(2027, 3, 1)).IsValid);
        // A window that ends when it starts lasts a whole day.
        Assert.True(new PlaySchedule(Days: ScheduleDays.Friday, Start: At(18), End: At(18)).IsActive(On(6, 17, 59)));
    }

    private static void Tick(MixerEngine engine, Func<PreparedClipTarget, PlaylistPreparation>? readiness = null, Func<Guid, string?>? error = null)
    {
        engine.AdvanceShow();
        var targets = engine.PlaylistPreparations();
        engine.AdvancePlaylists(target => targets.Contains(target) ? readiness?.Invoke(target) ?? new(true) : default, _ => false, error ?? (_ => null));
    }
    private static (MixerEngine Engine, Clock Time, LayerState Feed) Fixture(params ClipDefinition[] slides)
    {
        var time = new Clock();
        var engine = new MixerEngine(timeProvider: time);
        var feed = engine.Project.Layers[0];
        for (var slot = 0; slot < slides.Length; slot++) engine.SetClip(feed.Id, slot, slides[slot]);
        engine.SetProjectMode(SetMode.Presentation);
        engine.SetPlaylistDefaults(feed.Id, new(10, TransitionStyle.Cut, 0));
        return (engine, time, feed);
    }

    [Fact]
    public void NextStartStopsAtTheLastRepresentableDate()
    {
        var lastDay = new PlaySchedule(From: DateOnly.MaxValue, Start: At(17));
        Assert.Equal(DateOnly.MaxValue.ToDateTime(At(17)), lastDay.NextStart(DateTime.MinValue));
        Assert.Null(lastDay.NextStart(DateTime.MaxValue));
        Assert.Null(new PlaySchedule(Days: ScheduleDays.Weekend).NextStart(DateTime.MaxValue));
    }

    [Fact]
    public void ScheduleCheckCombinesBothRulesWithoutChangingPlaybackOrHistory()
    {
        var allNight = Slide("Menu");
        var late = Slide("Last call", new(Days: ScheduleDays.Saturday, Start: At(1), End: At(2)));
        var (engine, time, feed) = Fixture(allNight, late);
        engine.SetPlaylistDefaults(feed.Id, feed.Playlist with { Schedule = new(Days: ScheduleDays.Friday, Start: At(22), End: At(2)) });
        time.Set(5, 23);
        Assert.True(engine.StartPlaylist(feed.Id));
        Tick(engine);
        var before = (engine.UndoCount, feed.PlaybackRevision, engine.ReadPlaylist(feed.Id));
        var changes = 0;
        engine.Changed += _ => changes++;

        var midnight = engine.CheckPlaylistSchedules(On(6, 0));
        Assert.Equal(engine.Project.Layers.Count, midnight.Count);
        Assert.True(midnight[0].Open);
        Assert.Equal([("Menu", true), ("Last call", false)], midnight[0].Slides.Select(slide => (slide.Name, slide.Eligible)));
        Assert.Empty(midnight[1].Slides);
        Assert.Null(midnight[1].Resumes);
        Assert.All(engine.CheckPlaylistSchedules(On(6, 1))[0].Slides, slide => Assert.True(slide.Eligible));
        var closed = engine.CheckPlaylistSchedules(On(6, 2))[0];
        Assert.False(closed.Open);
        Assert.All(closed.Slides, slide => Assert.False(slide.Eligible));
        Assert.Equal(On(12, 22), closed.Resumes);
        Assert.Null(engine.CheckPlaylistSchedules(DateTime.MaxValue)[0].Resumes);
        Assert.Equal(before, (engine.UndoCount, feed.PlaybackRevision, engine.ReadPlaylist(feed.Id)));
        Assert.Same(allNight, feed.ActiveClip);
        Assert.Equal(0, changes);
    }

    [Fact]
    public void ScheduleCheckReportsGapsAndTheNextEligibleSlide()
    {
        var (engine, _, feed) = Fixture(Slide("Lunch", new(Start: At(12), End: At(14))));
        engine.SetPlaylistDefaults(feed.Id, feed.Playlist with { Schedule = new(Start: At(10), End: At(18)) });
        var gap = engine.CheckPlaylistSchedules(On(5, 11))[0];
        Assert.True(gap.Open);
        Assert.False(Assert.Single(gap.Slides).Eligible);
        Assert.Equal(On(5, 12), gap.Resumes);
        Assert.Equal(PlaylistPhase.Stopped, engine.ReadPlaylist(feed.Id).Phase);
        engine.Load(ProjectStorage.CreateSnapshot(engine.Project), feed.Id);
        Assert.Equal(feed.Id, Assert.Single(engine.CheckPlaylistSchedules(On(5, 12))).FeedId);
    }

    [Fact]
    public void SlidesComeAndGoWithTheirSchedule()
    {
        var menu = Slide("Menu");
        var offer = Slide("Happy hour", new(Days: ScheduleDays.Weekdays, Start: At(17), End: At(19)));
        var (engine, time, feed) = Fixture(menu, offer);
        time.Set(5, 16, 59);
        Assert.True(engine.StartPlaylist(feed.Id));
        Tick(engine);
        Assert.Same(menu, feed.ActiveClip);
        time.Set(5, 16, 59, 59);
        Tick(engine);
        // The only planned slide stays without restarting.
        Assert.Equal((menu, PlaylistPhase.Playing), (feed.ActiveClip, engine.ReadPlaylist(feed.Id).Phase));
        Assert.Null(engine.ReadPlaylist(feed.Id).Next);

        time.Set(5, 17);
        Tick(engine);
        Assert.Same(offer, feed.ActiveClip);
        time.Set(5, 17, 0, 10);
        Tick(engine);
        Assert.Same(menu, feed.ActiveClip);
        // The offer ends with its hour, not only after its ten seconds.
        time.Set(5, 18, 59, 55);
        Tick(engine);
        Assert.Same(offer, feed.ActiveClip);
        time.Set(5, 19);
        Tick(engine);
        Assert.Same(menu, feed.ActiveClip);
    }

    [Fact]
    public void AFeedOutsideItsHoursIsEmptyAndContinuesByItself()
    {
        var (engine, time, feed) = Fixture(Slide("Menu"), Slide("Late", new(Start: At(23))));
        engine.SetPlaylistDefaults(feed.Id, new(10, TransitionStyle.Cut, 0, new(Days: ScheduleDays.Friday | ScheduleDays.Saturday, Start: At(18), End: At(2))));
        time.Set(5, 12);
        Assert.True(engine.StartPlaylist(feed.Id));
        Tick(engine);
        var status = engine.ReadPlaylist(feed.Id);
        Assert.Equal((PlaylistPhase.Scheduled, On(5, 18)), (status.Phase, status.Resumes));
        Assert.Null(feed.ActiveClip);
        Assert.Empty(engine.PlaylistPreparations());

        time.Set(5, 18);
        Tick(engine);
        Assert.Equal("Menu", feed.ActiveClip?.Name);
        time.Set(5, 23);
        Tick(engine);
        Assert.Equal("Late", feed.ActiveClip?.Name);
        time.Set(6, 0, 0, 5);
        Tick(engine);
        Assert.Equal("Menu", feed.ActiveClip?.Name);
        var changes = 0;
        engine.Changed += kind => changes += kind == ChangeKind.PlaybackCompleted ? 1 : 0;
        time.Set(6, 2);
        Tick(engine);
        Assert.Null(feed.ActiveClip);
        Assert.Equal(1, changes);
        Tick(engine);
        Assert.Equal(1, changes);
        Assert.Equal(On(6, 18), engine.ReadPlaylist(feed.Id).Resumes);
        time.Set(6, 18, 0, 1);
        Tick(engine);
        Assert.Equal("Menu", feed.ActiveClip?.Name);
        engine.Execute(new(ControlAction.StopLayer, feed.Id));
        Assert.Equal(PlaylistPhase.Stopped, engine.ReadPlaylist(feed.Id).Phase);
    }

    [Fact]
    public void ASlideChosenByHandAppearsOnceOutsideItsSchedule()
    {
        var menu = Slide("Menu");
        var offer = Slide("Happy hour", new(Start: At(17), End: At(19)));
        var (engine, time, feed) = Fixture(menu, offer);
        time.Set(5, 12);
        Assert.True(engine.StartPlaylist(feed.Id, offer.Id));
        Tick(engine);
        time.Seconds += 9;
        Tick(engine);
        Assert.Same(offer, feed.ActiveClip);
        time.Seconds += 1;
        Tick(engine);
        Assert.Same(menu, feed.ActiveClip);
        time.Seconds += 60;
        Tick(engine);
        Assert.Same(menu, feed.ActiveClip);
        // A feed that never has a planned slide says so instead of failing.
        engine.SetPlaylistItem(feed.Id, menu.Id, new(Schedule: new(new(2020, 1, 1), new(2020, 1, 2))));
        engine.SetPlaylistItem(feed.Id, offer.Id, new(Schedule: new(new(2020, 1, 1), new(2020, 1, 2))));
        Tick(engine);
        Assert.Equal((PlaylistPhase.Scheduled, null), (engine.ReadPlaylist(feed.Id).Phase, engine.ReadPlaylist(feed.Id).Resumes));
    }

    [Fact]
    public void ABrokenSlideIsLeftOutAndTriedAgain()
    {
        var (engine, time, feed) = Fixture(Slide("Broken"), Slide("Good"), Slide("Also good"));
        PlaylistPreparation Ready(PreparedClipTarget target) => target.Clip.Name == "Broken" ? new(false, "File missing") : new(true);
        engine.StartPlaylist(feed.Id);
        Tick(engine, Ready);
        Tick(engine, Ready);
        Assert.Equal("Good", feed.ActiveClip?.Name);
        Assert.Contains("Broken", engine.ReadPlaylist(feed.Id).Error);
        Assert.Equal(PlaylistPhase.Playing, engine.ReadPlaylist(feed.Id).Phase);
        var shown = new List<string>();
        for (var second = 1; second <= 60; second++)
        {
            time.Seconds += 1;
            Tick(engine, second > 45 ? null : Ready);
            if (shown.LastOrDefault() != feed.ActiveClip!.Name) shown.Add(feed.ActiveClip.Name);
        }
        Assert.Equal(["Good", "Also good", "Good", "Also good", "Good", "Also good"], shown.Take(6));
        time.Seconds += 30;
        for (var second = 0; second < 40 && feed.ActiveClip!.Name != "Broken"; second++) { time.Seconds += 1; Tick(engine); }
        Assert.Equal("Broken", feed.ActiveClip?.Name);
        Assert.Null(engine.ReadPlaylist(feed.Id).Error);
    }

    [Fact]
    public void ASingleVideoStartsAgainWhenItsDriveIsBack()
    {
        var (engine, time, feed) = Fixture(Slide("Trailer", kind: SourceKind.Video));
        engine.StartPlaylist(feed.Id);
        Tick(engine);
        var revision = feed.PlaybackRevision;
        var offline = true;
        string? Error(Guid _) => feed.PlaybackRevision == revision ? "Input/output error" : null;
        PlaylistPreparation Ready(PreparedClipTarget _) => offline ? new(false, "File missing") : new(true);
        for (var second = 0; second < 100; second++)
        {
            time.Seconds += 1;
            Tick(engine, Ready, Error);
            Assert.True(feed.HoldsFrame);
        }
        Assert.Equal(PlaylistPhase.Blocked, engine.ReadPlaylist(feed.Id).Phase);
        offline = false;
        for (var second = 0; second < 40; second++) { time.Seconds += 1; Tick(engine, Ready, Error); }
        Assert.Equal(revision + 1, feed.PlaybackRevision);
        Assert.False(feed.HoldsFrame);
        Assert.Equal((PlaylistPhase.Playing, null), (engine.ReadPlaylist(feed.Id).Phase, engine.ReadPlaylist(feed.Id).Error));
    }

    [Fact]
    public void SchedulesAreStoredWithTheSet()
    {
        var plan = new PlaySchedule(new(2027, 12, 1), null, ScheduleDays.Weekend | ScheduleDays.Friday, At(17, 30), At(1));
        var (engine, _, feed) = Fixture(Slide("Menu"));
        Assert.True(engine.SetPlaylistItem(feed.Id, feed.Clips[0]!.Id, new(Schedule: plan)));
        Assert.True(engine.SetPlaylistDefaults(feed.Id, feed.Playlist with { Schedule = new(Start: At(8)) }));
        Assert.False(engine.SetPlaylistDefaults(feed.Id, feed.Playlist with { Schedule = new(Days: ScheduleDays.None) }));
        var copy = ProjectStorage.Deserialize(ProjectStorage.Serialize(engine.Project));
        ProjectStorage.Validate(copy, new());
        Assert.Equal(plan, copy.Layers[0].Clips[0]!.Slide!.Schedule);
        Assert.Equal(new(Start: At(8)), copy.Layers[0].Playlist.Schedule);
        engine.Undo();
        Assert.Null(feed.Playlist.Schedule);

        // The field does not exist in older versions. Whatever a file contains there must not hide slides.
        copy.Version = 45;
        ProjectStorage.Validate(copy, new());
        Assert.Null(copy.Layers[0].Playlist.Schedule);
        Assert.Null(copy.Layers[0].Clips[0]!.Slide!.Schedule);
    }
}
