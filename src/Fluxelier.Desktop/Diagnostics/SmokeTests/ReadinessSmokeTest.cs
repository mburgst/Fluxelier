using System.Net;
using Avalonia.Controls;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyShowReadiness(Dictionary<string, object> checks, string directory)
    {
        void Check(bool valid, string name)
        {
            if (!valid) throw new IOException("Show readiness: " + name);
            checks[name] = true;
        }

        CloseOutputs();
        _engine.SetPerformanceLocked(false);
        var fixture = new MixerEngine();
        fixture.Project.Name = "Evening show";
        fixture.SetClip(fixture.Project.Layers[0].Id, 0, await SmokeStill(directory, "Curtain", "blue"));
        _engine.Load(fixture.Project);
        var layer = _engine.Project.Layers[0];
        _engine.Execute(new(ControlAction.LaunchClip, layer.Id, 0));
        for (var i = 0; i < 250 && !(_media.FrameFor(layer.Id)?.Version > 0); i++) await Task.Delay(25);
        var frame = _media.FrameFor(layer.Id);
        var before = (_revision, _dirty, _engine.UndoCount, layer.PlaybackRevision, _engine.Project.Blackout);
        Check(frame?.Version > 0 && FitsIn(_readinessButton, this), "Readiness is reachable beside the live controls");
        SmokeClick(_readinessButton);
        var window = _showCheck ?? throw new IOException("Readiness did not open.");
        try
        {
            await Task.Delay(120);
            Check(window.CurrentPage == 0 && window.Overview is { Media: [{ State: ReadinessState.Unknown }],
                Outputs: [{ State: ReadinessState.Unused }], Nodes: [{ State: ReadinessState.Unused }] } &&
                window.Report is null && window.Work.IsCompleted && !_mediaChecks.Busy && !OpenOutputs().Any() && _nodesWindow is null,
                "Opening the overview does not run a scan, create outputs or connect nodes");
            Check(ReadinessSnapshot.Aggregate([new("Output", ReadinessState.Observed, ""), new("Node", ReadinessState.Unknown, "")])
                == ReadinessState.Unknown, "An observed output never clears an unverified node");
            SmokeClick(window.CheckButton);
            var firstCheck = window.Work;
            window.StartCheck();
            Check(ReferenceEquals(firstCheck, window.Work), "A second request cannot overlap a running scan");
            SmokeClick(SmokeButton(window, "Cancel check"));
            await firstCheck;
            Check(!_mediaChecks.Busy && window.Report is null && window.CheckButton.IsEnabled,
                "Cancelling a media check releases the slot without publishing a result");
            SmokeClick(window.CheckButton);
            await window.Work;
            Check(window.Overview?.Media[0].State == ReadinessState.Observed && window.Report is { Errors: 0 },
                "An explicit check reports the local fixture on the overview");
            Check(ReferenceEquals(frame, _media.FrameFor(layer.Id)) &&
                before == (_revision, _dirty, _engine.UndoCount, layer.PlaybackRevision, _engine.Project.Blackout),
                "Opening and checking preserve live playback, history and blackout");
            window.Close();
            Commands().Single(command => command.Name == "Show readiness…").Run();
            window = _showCheck!;
            await Task.Delay(100);
            Check(window.Report is { Errors: 0 } && window.Work.IsCompleted && !_mediaChecks.Busy,
                "The command reopens the existing report without another scan");

            OpenOutput();
            await _outputSurface!.ProbeAsync();
            StartNodeHost("Stage", 0, IPAddress.Loopback, false);
            OpenNodes();
            await PairNode(_nodesWindow!);
            window.ShowPage(0);
            Check(window.Overview is { Outputs.Count: > 0, Nodes.Count: >= 2 } &&
                window.Overview.Nodes.Any(item => item.Name == "Stage") && _nodeServer!.ControllerConnected,
                "Local output and loopback node share a single overview");
            await SmokeCapture(window, Path.Combine(directory, "readiness.png"));
            checks["readiness.png"] = "readiness.png";

            _engine.Execute(new(ControlAction.Blackout));
            window.ShowPage(0);
            Check(window.Overview!.Outputs.Any(item => item.Detail.Contains("Blackout")) && _engine.Project.Blackout,
                "Blackout is visible without being cleared");
            _engine.Execute(new(ControlAction.Blackout));
            _engine.SetClip(layer.Id, 1, new() { Name = "Missing slide", Kind = SourceKind.Image,
                Source = Path.Combine(directory, "readiness-missing.png") });
            window.ShowPage(0);
            Check(window.Overview!.Media[0] is { Name: "Out of date", State: ReadinessState.Unknown },
                "A modified set invalidates the media result");
            OpenShowCheck();
            await window.Work;
            Check(ReferenceEquals(window, _showCheck) && window.CurrentPage == 1 && window.Report is { Errors: > 0 },
                "The existing show check command opens the report and finds missing files");
            window.ShowPage(0);
            Check(window.Overview!.State == ReadinessState.Error && ReferenceEquals(frame, _media.FrameFor(layer.Id)),
                "An unavailable source takes priority over healthy reports");
            window.Width = 620;
            window.Height = 500;
            await Task.Delay(160);
            Check(FitsIn(window.CheckButton, window), "The compact overview keeps the media check in reach");
            _engine.Load(new MixerEngine().Project);
            window.ShowPage(0);
            Check(window.Overview!.Media[0].State == ReadinessState.Unknown && _mediaChecks.Last is null && window.Report is null,
                "Replacing a project discards its report from the overview");
        }
        finally
        {
            window.Close();
            _nodesWindow?.Close();
            await StopNodeHost();
            CloseOutputs();
        }
    }
}
