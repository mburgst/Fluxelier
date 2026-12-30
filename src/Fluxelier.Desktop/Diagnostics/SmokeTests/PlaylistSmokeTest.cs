using System.Diagnostics;
using System.Net;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Fluxelier.Core;
using Fluxelier.Desktop.Rendering;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyPresentation(Dictionary<string,object> checks, string directory)
    {
        void Check(bool passed, string label)
        {
            if (!passed) throw new IOException("Presentation: " + label);
            checks[label] = true;
        }

        async Task Wait(Func<bool> condition, string state, Action? tick = null)
        {
            for (var i = 0; i < 400; i++)
            {
                tick?.Invoke();
                if (condition()) return;
                await Task.Delay(20);
            }
            throw new IOException("Presentation wait timed out: " + state);
        }

        async Task<ClipDefinition> Still(string name, string color)
        {
            var path = Path.Combine(directory, "presentation-" + name.ToLowerInvariant() + ".png");
            var start = new ProcessStartInfo(_media.FfmpegPath!) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
            foreach (var arg in new[] { "-hide_banner", "-loglevel", "error", "-nostdin", "-f", "lavfi", "-i", $"color={color}:s=96x54",
                "-frames:v", "1", "-threads", "1", "-y", path }) start.ArgumentList.Add(arg);
            using var process = Process.Start(start)!;
            var error = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            if (process.ExitCode != 0) throw new IOException(await error);
            return MediaImport.FromFile(path) with { Name = name };
        }

        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static T Named<T>(Window window, string name) where T : Control =>
            window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
        static Button FindButton(Window window, string label) => window.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, label));
        static async Task Capture(Window window, string path)
        {
            await Task.Delay(100);
            using var bitmap = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height), new Vector(96,96));
            bitmap.Render(window);
            bitmap.Save(path, PngBitmapEncoderOptions.Default);
        }

        var red = await Still("Red", "red");
        var blue = await Still("Blue", "blue");
        var green = await Still("Green", "lime");
        var video = new ClipDefinition
        {
            Name = "Green excerpt", Kind = SourceKind.Video, Source = Path.Combine(directory,"clip-ranges.mkv"), Playback = new(1, 1.6)
        };
        var clock = new BeatTestClock();
        var engine = new MixerEngine(timeProvider:clock);
        var first = engine.Project.Layers[0];
        var second = engine.Project.Layers[7];
        engine.SetClip(first.Id, 0, red);
        engine.SetClip(first.Id, 3, blue);
        engine.SetClip(first.Id, 5, video);
        engine.SetClip(second.Id, 0, green);
        engine.SetCrossfadeEnabled(true); // Stored VJ routing has no role in selecting a presentation feed.
        engine.SetProjectMode(SetMode.Presentation);
        engine.ApplyOutputs(engine.Project, engine.Project.Outputs, new() { Enabled = true, CanvasWidth = 640, CanvasHeight = 360 });
        engine.SetPlaylistDefaults(first.Id, new(1, TransitionStyle.Wipe, 2));
        engine.SetPlaylistItem(first.Id, red.Id, new(Transition:TransitionStyle.Dissolve, TransitionSeconds:1));
        engine.SetPlaylistItem(first.Id, blue.Id, new(PlaylistAdvance.Timed, 8));
        engine.SetPlaylistItem(first.Id, video.Id, new(PlaylistAdvance.ClipEnd, Transition:TransitionStyle.Push));

        await using (var pool = new MediaPool())
        {
            engine.Changed += Synchronize;
            void Synchronize(ChangeKind change)
            {
                if (change is ChangeKind.Structure or ChangeKind.PlaybackCompleted or ChangeKind.ClipPlayback) pool.Synchronize(engine.Project);
            }

            void Tick()
            {
                engine.AdvanceShow();
                pool.CompletePlayback(engine);
            }

            TaskCompletionSource? presentationHold = null;
            var a = new MixerSurface(engine,pool,Stopwatch.StartNew())
            {
                Width = 320, Height = 180, PlaylistFeedId = first.Id, BenchmarkSamples = new([first.Id], recordFeed: true),
                PresentationBatchCompletionForTest = rendered => presentationHold?.Task ?? rendered
            };
            var b = new MixerSurface(engine,pool,Stopwatch.StartNew()) { Width = 320, Height = 180, PlaylistFeedId = second.Id };
            var outputs = new Window { Title = "Presentation test outputs", Width = 690, Height = 225, Content = Ui.Row(a,b) };
            outputs.Show(this);
            try
            {
                engine.StartPlaylist(first.Id);
                engine.StartPlaylist(second.Id);
                await Wait(() => first.ActiveClip == red && second.ActiveClip == green && pool.PreparedFrame(first.Id)?.Version > 0, "both feeds ready", Tick);
                var prepared = pool.PreparedFrame(first.Id);
                Check((await a.ProbeAsync()).Red > 240 && (await b.ProbeAsync()).Green > 240, "Presentation outputs render their chosen rows independently");
                if (OperatingSystem.IsWindows() && a.DeviceDescription.Contains("ANGLE", StringComparison.OrdinalIgnoreCase))
                {
                    // Keep one completion signal open without blocking the compositor thread.
                    var held = presentationHold = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    try
                    {
                        await a.ProbeAsync();
                        var heldFrames = a.TotalFrames;
                        var otherFrames = b.TotalFrames;
                        await Wait(() => b.TotalFrames >= otherFrames + 2, "other feed continues while one handoff waits");
                        Check(a.TotalFrames == heldFrames, "Presentation waits for the previous compositor batch per output");
                        Check((await a.ProbeAsync()).Red > 240 && a.TotalFrames == heldFrames + 1,
                            "An explicit presentation frame request completes while the regular handoff waits");
                    }
                    finally
                    {
                        presentationHold = null;
                        held.TrySetResult();
                    }
                    var beforeResume = a.TotalFrames;
                    await Wait(() => a.TotalFrames > beforeResume, "presentation resumes after the compositor batch completes");
                    Check(a.RenderError is null, "Presentation resumes regular handoffs after compositor completion");
                }
                await Wait(() => ReferenceEquals(a.WarmedPresentationFrame, prepared), "prepared frame uploads before the fade");
                var beforeTransition = a.BenchmarkSamples!.ReadFeedFrames().Length;

                clock.Seconds = 1;
                Tick();
                Check(first.ActiveClip == blue && ReferenceEquals(prepared,pool.FrameFor(first.Id)) && pool.ExtraDecoderCount == 1,
                    "Timed advance skips empty slots and transfers the prepared frame within the decoder budget");
                clock.Seconds = 2;
                var wipe = await a.CaptureOutputAsync(160,90,default);
                var fadeFrames = a.BenchmarkSamples.ReadFeedFrames().Skip(beforeTransition).ToArray();
                Check(a.WarmedPresentationFrame is null && fadeFrames.Length > 0 &&
                    fadeFrames.All(f => f.StorageChanges == 0 && f.ShaderCompileCpu == 0),
                    "Presentation start uses the warmed shader and promotes the prepared texture without changing storage");
                Check(Channel(wipe,40,2) > 240 && Channel(wipe,120,0) > 240 && (await b.ProbeAsync()).Green > 240,
                    "Soft wipe reveals the incoming slide on one feed while the other feed stays green");
                var effectAddress = new EffectAddress(EffectScope.Layer, first.Id);
                var bloom = engine.AddEffect(effectAddress, EffectKind.Bloom)!;
                bloom.Amount = 0; // Force the general path without changing the image.
                var generalWipe = await a.CaptureOutputAsync(160,90,default);
                Check(a.ResidentShowTargets == 0 && a.ShowTargetAllocationCount == 0 &&
                    wipe.Rgb.Zip(generalWipe.Rgb, (x, y) => Math.Abs(x - y)).Max() <= 2,
                    "Both presentation wipe paths preserve the image and use the existing render targets");
                engine.RemoveEffect(effectAddress, bloom.Id);

                clock.Seconds = 3;
                Tick();
                engine.StartPlaylist(first.Id,video.Id);
                await Wait(() => first.ActiveClip == video, "push transition starts", Tick);
                clock.Seconds = 3.5;
                var push = await a.CaptureOutputAsync(160,90,default);
                Check(Channel(push,40,2) > 240 && Channel(push,138,1) > 240 && a.ShowTargetAllocationCount == 0,
                    "Push slides the incoming image in from the right using the existing render targets");
                clock.Seconds = 5;
                await Wait(() => first.ActiveClip == red, "trimmed video EOF wraps to first slide", Tick);
                Check(first.Transition?.Style == TransitionStyle.Dissolve && pool.OutgoingFrameFor(first.Id)?.Version > 0,
                    "Natural end of the trimmed video wraps and retains its final frame for the dissolve");
                clock.Seconds = 5.5;
                var dissolve = await a.ProbeAsync();
                Check(dissolve.Red is > 114 and < 140 && dissolve.Green is > 114 and < 140 && dissolve.Blue < 10,
                    "Presentation dissolve mixes both slides at midpoint");
                engine.Execute(new(ControlAction.Blackout));
                Check((await a.ProbeAsync()).Brightness < 1 && (await b.ProbeAsync()).Brightness < 1, "Blackout covers both independent feeds");
                engine.StopAll();
                Tick();
                Check(pool.ActiveDecoderCount == 0 && pool.ExtraDecoderCount == 0, "Stopping presentation releases incoming and outgoing media slots");
                await a.ProbeAsync();
                Check(a.WarmedPresentationFrame is null && a.ResidentMediaTextures == 0,
                    "Stopping presentation releases the prepared and active GPU textures");

                // Optical treatments require their own shader, even for two plain stills.
                engine.Execute(new(ControlAction.Blackout));
                engine.SetPlaylistItem(first.Id, blue.Id, new(PlaylistAdvance.Timed, 8, TransitionStyle.Negative, 2));
                engine.StartPlaylist(first.Id, red.Id);
                await Wait(() => first.ActiveClip == red && pool.PreparedFrame(first.Id) is { } next &&
                    ReferenceEquals(a.WarmedPresentationFrame, next), "negative transition warm-up", Tick);
                var beforeNegative = a.BenchmarkSamples.ReadFeedFrames().Length;
                clock.Seconds += 1;
                Tick();
                clock.Seconds += 1;
                var negative = await a.ProbeAsync();
                var negativeFrames = a.BenchmarkSamples.ReadFeedFrames().Skip(beforeNegative).ToArray();
                if (first.Transition?.Style != TransitionStyle.Negative || negative.Red is <= 114 or >= 140 ||
                    negative.Blue is <= 114 or >= 140 || negative.Green <= 240 || negativeFrames.Length == 0 ||
                    negativeFrames.Any(frame => frame.ShaderCompileCpu != 0))
                    throw new IOException($"Negative midpoint: {first.Transition?.Style}, {negative}, frames={negativeFrames.Length}, compile={negativeFrames.Sum(f => f.ShaderCompileCpu)}, {a.RenderError}");
                checks["Negative warms its own shader and inverts both slides at the midpoint"] = true;
                var directNegative = await a.CaptureOutputAsync(160, 90, default);
                bloom = engine.AddEffect(effectAddress, EffectKind.Bloom)!;
                bloom.Amount = 0;
                var referenceNegative = await a.CaptureOutputAsync(160, 90, default);
                Check(directNegative.Rgb.Zip(referenceNegative.Rgb, (x, y) => Math.Abs(x - y)).Max() <= 2,
                    "Prepared Negative agrees with the general layer blend");
                engine.RemoveEffect(effectAddress, bloom.Id);
                engine.StopAll();
                Tick();

                // Compare the one-pass Push with the general path at a fractional pixel offset.
                var opaque = MediaImport.FromFile(Path.Combine(directory, "demo-video.mp4"));
                var transparent = MediaImport.FromFile(Path.Combine(directory, "media-composite-alpha.mkv"));
                engine.Execute(new(ControlAction.LayerOpacity, first.Id), .64);
                engine.SetClip(first.Id, 6, opaque);
                engine.SetClip(first.Id, 7, transparent);
                engine.SetPlaylistItem(first.Id, opaque.Id, new(PlaylistAdvance.Timed, 8));
                engine.SetPlaylistItem(first.Id, transparent.Id, new(PlaylistAdvance.Timed, 8, TransitionStyle.Push, 2));
                engine.StartPlaylist(first.Id, opaque.Id);
                await Wait(() => first.ActiveClip == opaque && pool.PreparedFrame(first.Id)?.Version > 0, "opaque and alpha videos ready", Tick);
                engine.Execute(new(ControlAction.PauseLayer, first.Id));
                engine.StartPlaylist(first.Id, transparent.Id);
                await Wait(() => first.ActiveClip == transparent, "alpha video starts the Push", Tick);
                engine.Execute(new(ControlAction.PauseLayer, first.Id));
                clock.Seconds += .743;
                var singlePassPush = await a.CaptureOutputAsync(160,90,default);
                bloom = engine.AddEffect(effectAddress, EffectKind.Bloom)!;
                bloom.Amount = 0;
                var referencePush = await a.CaptureOutputAsync(160,90,default);
                Check(a.RenderError is null && singlePassPush.Rgb.Zip(referencePush.Rgb, (x,y) => Math.Abs(x-y)).Max() <= 2,
                    "Single-pass Push matches the general path for packed video, half alpha, opacity and fractional coordinates");
                engine.StopAll();
                Tick();
                if (a.DirectPresentationUploads > 0)
                {
                    engine.RemoveEffect(effectAddress, bloom.Id);
                    var previousUploads = a.DirectPresentationUploads;
                    engine.StartPlaylist(first.Id, opaque.Id);
                    await Wait(() => a.DirectPresentationUploads >= previousUploads + 2, "native video texture updated", Tick);
                    engine.Execute(new(ControlAction.PauseLayer, first.Id));
                    Tick();
                    await Task.Delay(80);
                    var glReference = new MixerSurface(engine, pool, Stopwatch.StartNew())
                    {
                        Width = 320, Height = 180, PlaylistFeedId = first.Id, ForceGlPresentationUploads = true
                    };
                    var referenceWindow = new Window { Width = 320, Height = 180, Content = glReference, ShowActivated = false };
                    referenceWindow.Show(this);
                    try
                    {
                        // Let the new window draw once before the bounded monitor readback.
                        await glReference.ProbeAsync();
                        var nativeFrame = await a.CaptureOutputAsync(160, 90, default);
                        var glFrame = await glReference.CaptureOutputAsync(160, 90, default);
                        Check(glReference.DirectPresentationUploads == 0 && nativeFrame.Rgb.SequenceEqual(glFrame.Rgb),
                            "Direct Presentation texture updates preserve the paused video pixels of the OpenGL upload path");
                    }
                    finally { referenceWindow.Close(); }
                    engine.StopAll();
                    Tick();
                    await a.ProbeAsync();

                    // Three placements with the same texture layout and independent decoder identities.
                    var repeats = new[] { new ClipPlayback(.1, .7), new ClipPlayback(1.1, 1.7), new ClipPlayback(2.1, 2.7) }
                        .Select(range => video with { Id = Guid.NewGuid(), Playback = range }).ToArray();
                    for (var slot = 0; slot < repeats.Length; slot++)
                    {
                        engine.SetClip(first.Id, slot, repeats[slot]);
                        engine.SetPlaylistItem(first.Id, repeats[slot].Id, new(PlaylistAdvance.Timed, 30));
                    }
                    engine.Execute(new(ControlAction.LayerOpacity, first.Id), 1);
                    var allocationStart = a.DirectPresentationTextureAllocations;
                    engine.StartPlaylist(first.Id, repeats[0].Id);
                    bool WarmedNext() => a.WarmedPresentationFrame is { } warmed && ReferenceEquals(warmed, pool.PreparedFrame(first.Id));
                    await Wait(WarmedNext, "two compatible video textures prepared", Tick);
                    engine.StartPlaylist(first.Id, repeats[1].Id);
                    await Wait(() => first.ActiveClip?.Id == repeats[1].Id && first.Transition is not null, "native reuse fade started", Tick);
                    await a.ProbeAsync();
                    clock.Seconds += 2.1;
                    await Wait(WarmedNext, "next video prepared after releasing the outgoing branch", Tick);
                    var current = await a.ProbeAsync();
                    Check(a.DirectPresentationTextureAllocations == allocationStart + 2 && a.ResidentMediaTextures == 2 &&
                        current.Green > 110 && current.Red < 12 && current.Blue < 12,
                        "Presentation reuses the outgoing D3D11 texture for a compatible following clip");

                    engine.StartPlaylist(second.Id);
                    await Wait(() => second.ActiveClip == green, "second feed ready for selection", Tick);
                    a.PlaylistFeedId = second.Id;
                    var switched = await a.ProbeAsync();
                    Check(first.ActiveClip?.Id == repeats[1].Id && a.WarmedPresentationFrame is null &&
                        a.ResidentMediaTextures == 1 && switched.Green > 240,
                        "Presentation releases the previous feed textures when the output changes rows");
                    engine.StopAll();
                    Tick();
                    await a.ProbeAsync();
                    Check(a.ResidentMediaTextures == 0, "Presentation releases media textures after the feed stops");
                }
            }
            finally { outputs.Close(); engine.Changed -= Synchronize; }
        }

        var fixture = new MixerEngine();
        var menu = fixture.Project.Layers[0];
        var schedule = fixture.Project.Layers[1];
        menu.Name = "Menu";
        schedule.Name = "Schedule";
        fixture.SetClip(menu.Id, 0, red with { Id = Guid.NewGuid(), Slide = null });
        fixture.SetClip(menu.Id, 3, green with { Id = Guid.NewGuid() });
        fixture.SetClip(schedule.Id, 0, blue with { Id = Guid.NewGuid(), Slide = null });
        fixture.SetClip(schedule.Id, 2, green with { Id = Guid.NewGuid() });
        _engine.Load(fixture.Project);
        _inspector.SelectedIndex = SetTab;
        _setMode.SelectedIndex = 1;
        Check(IsPresentationSet && Equals(_showOrPlaylists.Content,"Playlists"), "Set inspector switches the matrix to Presentation");
        Select(menu.Id, 0, false);
        Click(_showOrPlaylists);
        var playlists = _playlistsWindow!;
        await Task.Delay(100);
        playlists.Pages.SelectedIndex = 1;
        await Task.Delay(100);
        _engine.ClearHistory();
        var still = Named<NumericUpDown>(playlists,"FeedStillSeconds");
        still.Value = 1m;
        still.Value = 2.5m;
        Check(menu.Playlist.StillSeconds == PlaylistSettings.Default.StillSeconds, "A typed number waits until it is complete");
        await Wait(() => menu.Playlist.StillSeconds == 2.5, "the number of the feed");
        Check(_engine.UndoCount == 1, "It becomes one step");
        async Task ChooseTransition(string control, string query)
        {
            var picker = Named<TransitionPicker>(playlists, control);
            var flyout = (Flyout)picker.Flyout!;
            flyout.ShowAt(picker);
            await Wait(() => flyout.IsOpen && picker.Results.ItemCount > 0, "transition choices");
            picker.Query.Text = query;
            SmokeKey(picker.Query, Key.Enter);
            await Wait(() => !flyout.IsOpen, "transition chosen");
        }
        await ChooseTransition("FeedTransition", "push");
        Check(menu.Playlist.Transition == TransitionStyle.Push, "A choice counts at once");
        playlists.Pages.SelectedIndex = 0;
        await Task.Delay(100);
        await ChooseTransition("SlideTransition", "halftone");
        Check(menu.Clips[0]!.Slide?.Transition == TransitionStyle.Halftone, "The slide picker sets a new pattern independently of its feed");
        await ChooseTransition("SlideTransition", "use feed");
        Check(menu.Clips[0]!.Slide?.Transition is null && menu.Playlist.Transition == TransitionStyle.Push,
            "The slide can follow its feed again without pinning a specific style");
        await ChooseTransition("SlideTransition", "soft wipe");
        Named<ComboBox>(playlists,"SlideAdvance").SelectedIndex = (int)PlaylistAdvance.Timed;
        Named<NumericUpDown>(playlists,"SlideSeconds").Value = 4m;
        playlists.Flush();
        Check(menu.Playlist.StillSeconds == 2.5 && menu.Playlist.Transition == TransitionStyle.Push &&
            menu.Clips[0]!.Slide == new PlaylistItemSettings(PlaylistAdvance.Timed, 4, TransitionStyle.Wipe),
            "Playlist editor applies feed defaults and overrides to the selected slide");
        var order = menu.Clips.OfType<ClipDefinition>().Select(clip => clip.Name).ToArray();
        Click(FindButton(playlists,"↓"));
        Check(menu.Clips.OfType<ClipDefinition>().Select(clip => clip.Name).SequenceEqual(order.Reverse()) && menu.Clips[0] is not null && menu.Clips[1] is not null, "A slide moves down in the list and in the matrix");
        playlists.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Z, KeyModifiers = KeyModifiers.Control });
        Check(menu.Clips.OfType<ClipDefinition>().Select(clip => clip.Name).SequenceEqual(order), "Ctrl+Z works in the playlist window, too");
        _engine.SetPlaylistDefaults(schedule.Id, schedule.Playlist with { Schedule = new(Start: new(12, 0), End: new(14, 0)) });
        var edits = _engine.UndoCount;
        Click(FindButton(playlists, "Check time…"));
        var preview = playlists.SchedulePreview!;
        try
        {
            (preview.Width, preview.Height) = (440, 380);
            await Wait(() => preview.GetVisualDescendants().OfType<ListBox>().Any(), "schedule preview layout");
            var results = Named<ListBox>(preview, "ScheduleResults");
            var hour = Named<TextBox>(preview, "ScheduleTime");
            Named<TextBox>(preview, "ScheduleDate").Text = "2027-03-05";
            hour.Text = "11:00";
            bool Shows(string text) => results.Items.Cast<object>().Any(row => row.ToString()!.Contains(text, StringComparison.Ordinal));
            await Wait(() => Shows("Schedule · No eligible slides") && Shows("Fri 5 Mar 2027, 12:00"), "the next joint opening");
            hour.Text = "25:00";
            await Wait(() => results.ItemCount == 0, "an invalid time clears stale results");
            hour.Text = "12:00";
            await Wait(() => Shows("Schedule · 2 of 2 eligible"), "both slides are eligible");
            await Capture(preview, Path.Combine(directory, "schedule-preview.png"));
            Check(_engine.UndoCount == edits && menu.ActiveClip is null && schedule.ActiveClip is null &&
                FitsIn(FindButton(preview, "Now"), preview) && FitsIn(FindButton(preview, "Close"), preview),
                "The compact schedule preview checks a local time without edits or playback");
        }
        finally { preview.Close(); }
        await Wait(() => playlists.VisiblePosters.All(clip => _thumbnails.Get(clip.Id) is not null), "pictures of the slides");
        Click(FindButton(playlists,"Play"));
        await Wait(() => menu.ActiveClip is not null, "local playlist start");
        Click(FindButton(playlists,"Open its screen"));
        Check(_outputSurface!.ActivePlaylistFeed == menu.Id && (await _outputSurface.ProbeAsync()).Red > 240,
            "Playlists opens the selected feed in the real output window");
        const string screen = "presentation-playlists.png";
        await Capture(playlists, Path.Combine(directory,screen));
        checks[screen] = screen;
        playlists.Close();

        _engine.SetPlaylistDefaults(schedule.Id, new(1.5, TransitionStyle.Cut));
        var oldCache = NodeDeploymentCache;
        NodeDeploymentCache = Path.Combine(directory,"presentation-deployment");
        StartNodeHost("Presentation loopback",0,IPAddress.Loopback,false);
        AllowNodeDeployment = true;
        OpenNodes();
        var nodes = _nodesWindow!;
        try
        {
            var card = await PairNode(nodes);
            nodes.Open(NodesPage.SendSet);
            await Task.Delay(50);
            await nodes.SendSet();
            var activate = FindButton(nodes,"Open on this node");
            Check(nodes.ReadySets == 1 && !activate.IsEnabled, "Presentation deployment requires an explicit feed choice");
            Named<ComboBox>(nodes,"DeploymentFeed").SelectedIndex = 1;
            Click(activate);
            await Wait(() => nodes.ReadySets == 0 && _engine.AssignedPlaylistFeed == schedule.Id, "schedule feed activated");
            Check(_engine.Project.Layers.All(l => l.ActiveClip is null) && _outputSurface.ActivePlaylistFeed == schedule.Id,
                "Node activation pins the assigned feed and opens the staged set stopped");
            nodes.Open(NodesPage.Play);
            await Task.Delay(50);
            Click(SmokeButton(card,"Play"));
            await Wait(() => _engine.Find(schedule.Id)?.ActiveClip?.Name == "Blue", "remote feed playing");
            Check((await _outputSurface.ProbeAsync()).Blue > 240 && _engine.Find(menu.Id)?.ActiveClip is null,
                "Remote Play renders the assigned slide without starting another feed");
            SmokeClick(SmokeCommand(card.Commands(),"Disconnect"));
            await Wait(() => _engine.Find(schedule.Id)?.ActiveClip?.Name == "Green", "autonomous advance after disconnect");
            Check(!_nodeServer!.ControllerConnected && (await _outputSurface.ProbeAsync()).Green > 240,
                "Assigned feed advances locally after the controller disconnects");
        }
        finally
        {
            nodes.Close();
            await StopNodeHost();
            NodeDeploymentCache = oldCache;
            _engine.StopAll();
        }
    }

    private static byte Channel(OutputMonitorPixels image, int x, int channel) => image.Rgb[((image.Height / 2) * image.Width + x) * 3 + channel];
}
