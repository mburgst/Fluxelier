using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Fluxelier.Core;
using Fluxelier.Media;
using Fluxelier.Desktop.Rendering;
using Microsoft.Win32;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyUnattended(Dictionary<string, object> checks, string directory)
    {
        void Check(bool passed, string label, object? detail = null)
        {
            if (!passed) throw new IOException($"Unattended: {label} {detail}");
            checks[label] = true;
        }
        async Task Wait(Func<bool> condition, string state, int milliseconds = 20000)
        {
            for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < milliseconds; await Task.Delay(20)) if (condition()) return;
            throw new IOException("Unattended timed out: " + state);
        }
        static async Task<bool> Becomes(MixerSurface surface, Func<FrameProbe, bool> color)
        {
            for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < 10000; await Task.Delay(50)) if (color(await surface.ProbeAsync())) return true;
            return false;
        }

        var path = Path.Combine(directory, "bar.mix.json");
        var red = await SmokeStill(directory, "Menu", "red");
        var blue = await SmokeStill(directory, "Events", "blue");
        var green = await SmokeStill(directory, "Night", "lime");
        var fixture = new MixerEngine();
        var (counter, entrance) = (fixture.Project.Layers[0], fixture.Project.Layers[1]);
        counter.Name = "Counter";
        entrance.Name = "Entrance";
        fixture.SetClip(counter.Id, 0, red);
        fixture.SetClip(counter.Id, 1, green);
        fixture.SetClip(entrance.Id, 0, blue);
        fixture.SetProjectMode(SetMode.Presentation);
        _engine.Load(fixture.Project);
        await ProjectStorage.SaveAsync(path, _engine.Project);
        _dirty = false; // Opening asks about unsaved changes otherwise.
        await OpenSessionPath(path, PackageCacheDirectory);
        counter = _engine.Find(counter.Id)!;
        entrance = _engine.Find(entrance.Id)!;

        // Schedule fields: the second slide is for a weekday that is not today, so it is left out.
        OpenPlaylists(green.Id);
        var playlists = _playlistsWindow!;
        await Task.Delay(300);
        var schedule = playlists.GetVisualDescendants().OfType<ScheduleFields>().Single(fields => fields.Name == "SlideSchedule");
        schedule.IsExpanded = true;
        await Task.Delay(300);
        var other = PlaySchedule.Flag(DateTime.Today.AddDays(3).DayOfWeek);
        for (var day = 0; day < 7; day++) schedule.Days[day].IsChecked = other == (ScheduleDays)(1 << day);
        schedule.Start.Text = "17:00";
        schedule.End.Text = "27:00";
        schedule.End.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        Check(counter.Clips[1]!.Slide?.Schedule == new PlaySchedule(Days: other), "A time that does not exist is not applied");
        schedule.End.Text = "19.30";
        schedule.End.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        Check(counter.Clips[1]!.Slide?.Schedule == new PlaySchedule(Days: other, Start: new(17, 0), End: new(19, 30)), "Weekday and time apply to a slide",
            counter.Clips[1]!.Slide?.Schedule);
        schedule = playlists.GetVisualDescendants().OfType<ScheduleFields>().Single(fields => fields.Name == "SlideSchedule");
        schedule.IsExpanded = true;
        await SmokeCapture(playlists, Path.Combine(directory, "schedule.png"));
        checks["Schedule screenshot"] = "schedule.png";
        playlists.Close();
        _engine.SetPlaylistDefaults(counter.Id, new(StillSeconds: .4, TransitionStyle.Cut));
        await ProjectStorage.SaveAsync(path, _engine.Project);
        _dirty = false;

        // Every feed has its own window.
        ShowPlaylistOutput(counter.Id);
        ShowPlaylistOutput(entrance.Id);
        ShowPlaylistOutput(counter.Id);
        Check(OpenOutputs().Count() == 2 && _additionalOutputs.ContainsKey(entrance.Id), "Each feed opens its own output once", OpenOutputs().Count());
        _outputWindow!.WindowState = WindowState.FullScreen;
        await Task.Delay(500);

        // The start is set up from what is open, then everything is closed and replaced.
        var entry = new StartupEntry(@"Software\Fluxelier smoke test " + Guid.NewGuid().ToString("N"));
        var window = new UnattendedWindow(this, entry);
        window.ShowTool(this);
        SmokeClick(SmokeButton(window, "Use the open set"));
        SmokeClick(SmokeButton(window, "Remember open outputs"));
        var plan = _settings.Unattended;
        Check(plan.SetPath == path && plan.Playback == UnattendedPlayback.Feeds && plan.Outputs.Count == 2 && plan.Outputs[0].Feed == counter.Id &&
            plan.Outputs[0].FullScreen && !plan.Outputs[1].FullScreen, "The setup remembers set, feeds, screens and full screen", JsonSerializer.Serialize(plan));
        window.EnabledBox.IsChecked = true;
        plan.DelaySeconds = UnattendedSettings.MinimumDelay;
        await SmokeCapture(window, Path.Combine(directory, "unattended.png"));
        checks["Unattended screenshot"] = "unattended.png";
        window.Close();
        CloseOutputs();
        _dirty = false;
        await OpenNewSet(demo: false);
        Check(!IsPresentationSet && !OpenOutputs().Any(), "Another set replaces it");

        var cancelled = BeginUnattendedStart();
        await Task.Delay(200);
        SmokeClick(SmokeButton(OwnedWindows.OfType<UnattendedCountdown>().Single(), "Cancel"));
        await cancelled;
        Check(!IsPresentationSet, "The countdown can be cancelled");
        plan.Outputs = [.. plan.Outputs, new() { Feed = entrance.Id, Screen = new("Television", 9000, 0, 1024, 600), Index = 7 }];
        await BeginUnattendedStart();
        Check(IsPresentationSet && _engine.PerformanceLocked && OpenOutputs().Count() == 2 && _outputWindow!.WindowState == WindowState.FullScreen &&
            _missingOutputs.Count == 1, "After the countdown the set, its outputs and the edit lock are back", _status.Text);
        Check(ReadOutputReadiness().Any(item => item.State == ReadinessState.Attention && item.Detail.Contains("Television")),
            "Readiness reports a waiting screen for the unattended set");
        await Wait(() => _engine.Find(counter.Id)!.ActiveClip is not null && _engine.Find(entrance.Id)!.ActiveClip is not null, "both feeds");
        Check(await Becomes(_outputSurface!, probe => probe.Red > 230 && probe.Green < 25) &&
            await Becomes(_additionalOutputs[entrance.Id].Surface, probe => probe.Blue > 230 && probe.Red < 25), "Both screens show their own feed");
        await Task.Delay(1500);
        Check(_engine.Find(counter.Id)!.ActiveSlot == 0, "The slide for another weekday stays out");
        Heartbeat();
        Check(DisplayAwake.Active, "Windows keeps the screens on while an output is open");
        CloseOutputs();
        Heartbeat();
        Check(!DisplayAwake.Active, "Windows may turn the screens off again afterwards");
        _engine.SetPerformanceLocked(false);

        if (OperatingSystem.IsWindows())
        {
            var key = @"Software\Fluxelier smoke test " + Guid.NewGuid().ToString("N");
            try
            {
                var startup = new StartupEntry(key);
                var off = startup.Enabled;
                startup.Set(true);
                var on = startup.Enabled;
                startup.Set(false);
                Check(!off && on && !startup.Enabled, "The entry for the Windows sign-in can be added and removed");
            }
            finally { Registry.CurrentUser.DeleteSubKeyTree(key, throwOnMissingSubKey: false); }
        }
        var marker = Path.Combine(directory, "ended-once.txt");
        File.Delete(marker);
        var pauses = new List<TimeSpan>();
        var program = new ProcessStartInfo("cmd.exe", $"/c if exist \"{marker}\" (exit 0) else (type nul > \"{marker}\" & exit 5)") { UseShellExecute = false, CreateNoWindow = true };
        var code = await Task.Run(() => UnattendedSupervisor.Run(program, pauses.Add));
        Check(code == 0 && pauses is [{ TotalSeconds: 3 }], "A program that failed is started again, one that was closed is not", pauses.Count);

        _dirty = false;
        await OpenNewSet(demo: false);
        Check(_missingOutputs.Count == 0 && !OpenOutputs().Any() && ReadOutputReadiness() is [{ State: ReadinessState.Unused }] &&
            plan.Outputs.Count == 3, "A new set drops late screen requests without changing the saved start plan");

        await VerifyPosterRecovery();
        await VerifyRemoteControl(Check, Wait, directory);

        async Task VerifyPosterRecovery()
        {
            long frames = 0;
            var attempts = 0;
            var clip = new ClipDefinition { Name = "Poster", Source = "Aurora", Kind = SourceKind.Generator };
            using var cache = new ThumbnailCache(() => frames, (_, _) =>
                Task.FromException<ThumbnailPixels>(new TimeoutException($"Attempt {++attempts}")), null);
            cache.SetVisible([clip]);
            await Wait(() => cache.ErrorFor(clip.Id) == "Attempt 1", "first simulated poster deadline");
            cache.SetVisible([clip]);
            Check(attempts == 1, "A poster timeout does not retry on a stalled renderer");
            frames++;
            cache.SetVisible([clip]);
            await Wait(() => cache.ErrorFor(clip.Id) == "Attempt 2", "one poster retry after rendering resumes");
            frames++;
            cache.SetVisible([clip]);
            Check(attempts == 2 && cache.CachedCount == 1, "A second poster timeout stays bounded");
        }
        checks["Remote control screenshot"] = "remote-control.png";
    }

    /// <summary>A phone in the shape of a WebSocket client, only on this computer.</summary>
    private async Task VerifyRemoteControl(Action<bool, string, object?> check, Func<Func<bool>, string, int, Task> wait, string directory)
    {
        _engine.SetClip(_engine.Project.Layers[0].Id, 0, new() { Name = "Aurora", Source = "Aurora", Kind = SourceKind.Generator });
        var layer = _engine.Project.Layers[0];
        OpenRemoteControl();
        var window = _remoteWindow!;
        using (var probe = new TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            window.GetVisualDescendants().OfType<NumericUpDown>().Single().Value = ((IPEndPoint)probe.LocalEndpoint).Port;
        }
        SmokeClick(window.Toggle);
        await wait(() => RemoteRunning, "remote control start", 5000);
        var link = RemoteLink!;
        check(window.Qr.Code is not null && window.Status == "Waiting for a phone" && _settings.Remote.Key is null, "The window shows a code for the phone", window.Status);

        var address = new Uri(link);
        var key = Convert.FromBase64String(address.Fragment[1..].Replace('-', '+').Replace('_', '/') + "==");
        static string Sign(byte[] secret, string text) => Convert.ToHexStringLower(HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes(text)));
        using var http = new HttpClient();
        var page = await http.GetStringAsync(new Uri(address.GetLeftPart(UriPartial.Authority)));
        check(page.Contains("Fluxelier") && !page.Contains(address.Fragment[1..]), "The page comes without the code", null);
        using var phone = new ClientWebSocket();
        await phone.ConnectAsync(new Uri($"ws://{address.Authority}/phone"), CancellationToken.None);
        async Task<JsonElement> Receive()
        {
            var buffer = new byte[256 * 1024];
            var length = 0;
            using var limit = new CancellationTokenSource(8000);
            while (true)
            {
                var part = await phone.ReceiveAsync(buffer.AsMemory(length), limit.Token);
                length += part.Count;
                if (part.EndOfMessage) return JsonDocument.Parse(buffer.AsMemory(0, length)).RootElement.Clone();
            }
        }
        Task Send(string text) => phone.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, CancellationToken.None);
        var ours = (await Receive()).GetProperty("nonce").GetString();
        const string theirs = "0123456789abcdefABCDEF";
        await Send(JsonSerializer.Serialize(new { nonce = theirs, proof = Sign(key, $"phone:{ours}:{theirs}") }));
        var ticket = (await Receive()).GetProperty("ticket").GetString();
        var session = Convert.FromHexString(Sign(key, $"session:{ours}:{theirs}"));
        var set = await Receive();
        while (!set.TryGetProperty("set", out _)) set = await Receive();
        check(set.GetProperty("set").GetProperty("layers")[0].GetProperty("clips")[0].GetProperty("name").GetString() == "Aurora", "A phone with the code sees the set", null);
        await wait(() => window.Status == "1 phone connected", "phone count", 5000);
        await SmokeCapture(window, Path.Combine(directory, "remote-control.png"));
        var number = 0;
        Task Command(string body) => Send($"{++number}.{Sign(session, number + "." + body)}.{body}");
        await Command($"{{\"action\":\"clip\",\"id\":\"{layer.Id}\",\"slot\":0,\"value\":1}}");
        await wait(() => layer.ActiveSlot == 0, "clip started by the phone", 5000);
        await Command("{\"action\":\"master\",\"value\":0.25}");
        await wait(() => _engine.Project.MasterOpacity == .25, "master fader of the phone", 5000);
        byte[] picture = [];
        for (var attempt = 0; attempt < 60 && picture.Length == 0; attempt++)
        {
            using var answer = await http.GetAsync(new Uri($"http://{address.Authority}/picture/{ticket}/{layer.Clips[0]!.Id}"));
            if (answer.IsSuccessStatusCode) picture = await answer.Content.ReadAsByteArrayAsync();
            else await Task.Delay(100);
        }
        check(picture.AsSpan().StartsWith("\u0089PNG"u8[1..]), "The phone starts clips, moves faders and shows posters", picture.Length);
        SmokeClick(window.Toggle);
        await wait(() => !RemoteRunning && window.Qr.Code is null, "remote control stop", 8000);
        var refused = false;
        try { await http.GetStringAsync(new Uri(address.GetLeftPart(UriPartial.Authority))); }
        catch (HttpRequestException) { refused = true; }
        check(refused, "After Stop nothing listens any more", null);
        window.Close();
        _engine.Execute(new(ControlAction.MasterOpacity), 1);
        _engine.StopAll();
    }
}
