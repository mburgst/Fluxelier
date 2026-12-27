using System.Net;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Fluxelier.Core;
using Fluxelier.Media;
using Fluxelier.Midi;
using Fluxelier.Network;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyNodes(Dictionary<string,object> checks,string directory,bool useSecondDisplay = false)
    {
        void Check(bool ok,string name) { if (!ok) throw new IOException("Node UI test failed: "+name); checks[name] = true; }
        static void Click(Window window,string label) => window.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == label)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static async Task Wait(Func<bool> condition, string? action = null)
        {
            for (var i = 0; i < 150 && !condition(); i++) await Task.Delay(30);
            if (!condition()) throw new IOException("Node UI condition timed out" + (action is null ? "." : " · " + action));
        }
        async Task Capture(Window window,string name)
        {
            using var image = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width,(int)window.Bounds.Height),new Vector(96,96));
            image.Render(window); image.Save(Path.Combine(directory,name),PngBitmapEncoderOptions.Default); await Task.CompletedTask;
        }
        _engine.Load(DemoLibrary.CreateStarterProject(DemoLibrary.FindDirectory()!));
        StartNodeInstance(new("Middle · test node",0,false),IPAddress.Loopback); var nodes = _nodesWindow!;
        try
        {
            if (useSecondDisplay)
            {
                var displays = Screens.All;
                var secondary = displays.FirstOrDefault(display => !display.IsPrimary);
                if (secondary is not null)
                {
                    ShowOutputOn(Array.IndexOf(displays.ToArray(), secondary), fullscreen: false);
                    await Wait(() => _outputWindow is { } output && secondary.Bounds.Contains(output.Position));
                    checks["Node Program window on secondary Windows display"] = $"{secondary.Bounds.Width} × {secondary.Bounds.Height}";
                }
                else checks["Node Program rehearsal display"] = "One Windows display available";
            }
            await Wait(() => nodes.GetVisualDescendants().OfType<TabControl>().Any(), "Node tabs");
            var tabs = nodes.GetVisualDescendants().OfType<TabControl>().Single();
            Check(tabs.SelectedIndex == 1 && NodeHostName == "Middle · test node" && !NodeDiscoverable,
                "Named node startup opens host panel and output without LAN traffic in tests");
            var portLabel = $":{_nodeServer!.Port}";
            await Wait(() => nodes.GetVisualDescendants().OfType<TextBlock>().Any(t =>
                t.IsEffectivelyVisible && t.Text?.EndsWith(portLabel, StringComparison.Ordinal) == true), "Node host endpoint");
            Check(true, "Node host displays a visible IP and TCP port");
            var name = nodes.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "NodeInstanceName");
            name.Text = "Middle renamed"; Click(nodes,"Apply name");
            Check(NodeHostName == "Middle renamed","Running node can be renamed from its host panel");
            tabs.SelectedIndex = 0;
            TextBox? PairingField() => nodes.GetVisualDescendants().OfType<TextBox>().SingleOrDefault(t =>
                t.IsEffectivelyVisible && t.PlaceholderText?.StartsWith("Paste a vmix://") == true);
            await Wait(() => PairingField() is not null, "Node pairing input");
            var input = PairingField()!;
            input.Text = _nodeServer!.Invitation("127.0.0.1").ToString(); Click(nodes,"Connect");
            await Wait(() => nodes.GetVisualDescendants().OfType<Button>().Any(b => b.Content as string == "Disconnect"));
            Check(_nodeServer.ControllerConnected && input.Text == "","Actual node UI pairs over TLS and clears its invitation");
            var layer = _engine.Project.Layers[0]; var active = layer.ActiveClip; var revision = layer.PlaybackRevision;
            var master = nodes.GetVisualDescendants().OfType<Slider>().Single(s => Avalonia.Automation.AutomationProperties.GetName(s) == "Selected nodes master");
            master.Value = .42; Click(nodes,"Apply master"); await Wait(() => _engine.Project.MasterOpacity == .42); await Task.Delay(80);
            Check(ReferenceEquals(active,layer.ActiveClip) && revision == layer.PlaybackRevision && _master.Value == .42,
                "Remote master updates local fader without restarting playback");
            Check(_master.MinHeight >= 36 && _rowViews.Values.All(r => r.Container.GetVisualDescendants().OfType<Slider>().All(s => s.MinHeight >= 24)),
                "Master and layer faders retain touch-sized interaction areas");
            Click(nodes,"Blackout"); await Wait(() => _engine.Project.Blackout); await Task.Delay(80);
            Check(await _preview.ProbeBrightnessAsync() < 1 && await _outputSurface!.ProbeBrightnessAsync() < 1,"Network blackout reaches both GPU outputs");
            Click(nodes,"Show"); await Wait(() => !_engine.Project.Blackout); await Task.Delay(80);
            Click(nodes,"▶ 02"); await Wait(() => layer.ActiveSlot == 1);
            Check(_engine.Project.Layers.Take(4).All(l => l.ActiveSlot == 1),"Network column launch reaches all populated local layers");
            await Task.Delay(300);
            Check(await _preview.ProbeBrightnessAsync() > 1 && await _outputSurface!.ProbeBrightnessAsync() > 1,"Network-launched sources render on preview and output");
            await Capture(nodes,"nodes-control.png");
            tabs.SelectedIndex = 1; await Task.Delay(100);
            Check(nodes.GetVisualDescendants().OfType<TextBox>().Where(t => t.IsReadOnly).All(t => t.PasswordChar != '\0'),"Hosting invitation is masked in the UI");
            await Capture(nodes,"nodes-host.png");
            tabs.SelectedIndex = 0; await Task.Delay(50); var running = layer.ActiveClip; revision = layer.PlaybackRevision;
            Click(nodes,"Disconnect"); await Wait(() => !_nodeServer.ControllerConnected);
            Check(ReferenceEquals(running,layer.ActiveClip) && revision == layer.PlaybackRevision,"Controller disconnect leaves node playback running");
            if (useSecondDisplay)
            {
                const string profile = "APC mini mk2";
                HandleMidi(new(profile, MidiMessageKind.Note, 0, ApcMiniProfile.NoteFor(0, 0), 127));
                Check(layer.ActiveSlot == 0, "Injected APC mini mk2 pad launches the intended clip");
                HandleMidi(new(profile, MidiMessageKind.ControlChange, 0, 48, 64));
                HandleMidi(new(profile, MidiMessageKind.ControlChange, 0, 56, 95));
                Check(Math.Abs(layer.Opacity - 64d / 127) < .001 && Math.Abs(_engine.Project.MasterOpacity - 95d / 127) < .001,
                    "Injected APC mini mk2 faders 1 and 9 reach layer and master");
                var activeLed = ControllerProfile.ApcMini.Leds(_engine.Project).Single(led => led.Note == ApcMiniProfile.NoteFor(0, 0));
                HandleMidi(new(profile, MidiMessageKind.Note, 0, 100, 127));
                Check(layer.ActiveSlot is null && activeLed.Channel == 6 &&
                    ControllerProfile.ApcMini.Leds(_engine.Project).Single(led => led.Note == activeLed.Note).Channel == 0,
                    "Injected APC stop button also updates the computed pad LED");
            }
            nodes.GetVisualDescendants().OfType<Expander>().Single(e => e.Header as string == "Find & pair a node").IsExpanded = true;
            await using (var discovery = new NodeDiscoveryHost(new(_nodeSession!.Id,NodeHostName!,_nodeServer.Port),0,IPAddress.Loopback))
            {
                await nodes.Scan(new IPEndPoint(IPAddress.Loopback,discovery.Port)); await Task.Delay(80);
                var found = nodes.GetVisualDescendants().OfType<ComboBox>().Single(c => c.ItemsSource is DiscoveredNode[]);
                found.SelectedIndex = 0;
                await Task.Delay(100);
                Check(found.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("Middle renamed") == true),
                    "Discovered node selector visibly shows its instance name and address");
                Check(nodes.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "NodeAddress").Text == "127.0.0.1",
                    "Selecting a discovered node fills the manual address without connecting");
                Check(!_nodeServer.ControllerConnected,"Discovery does not authenticate or change playback");
                input.Text = _nodeServer.Invitation("127.0.0.1").PairingCode;
                await Capture(nodes,"nodes-discovery.png");
                nodes.Width = 820; nodes.Height = 600; await Task.Delay(120);
                var connect = nodes.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Connect");
                var position = connect.TranslatePoint(default,nodes)!.Value;
                Check(position.X >= 0 && position.X + connect.Bounds.Width <= nodes.Bounds.Width && position.Y + connect.Bounds.Height < nodes.Bounds.Height,
                    "Pairing action remains visible and contained at 820 by 600");
                await Capture(nodes,"nodes-discovery-compact.png");
                nodes.Width = 980; nodes.Height = 780; await Task.Delay(80);
                var manualAddress = nodes.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "NodeAddress");
                var enteredCode = input.Text;
                manualAddress.Text = "127.0.0.2";
                await nodes.Scan(new IPEndPoint(IPAddress.Loopback,discovery.Port));
                Check(manualAddress.Text == "127.0.0.2" && input.Text == enteredCode && found.SelectedItem is null,
                    "Discovery refresh preserves manually edited endpoint and pairing code");
                manualAddress.Text = "127.0.0.1";
                Click(nodes,"Connect"); await Wait(() => _nodeServer.ControllerConnected && input.Text == "");
                Check(true,"Manual address plus pairing code connects through the actual UI");
                Click(nodes,"Disconnect"); await Wait(() => !_nodeServer.ControllerConnected);
            }
            await StopNodeHost(); Check(NodeHost is null,"Stop hosting closes the listener");
            checks["Node controller screenshot"] = "nodes-control.png"; checks["Node host screenshot"] = "nodes-host.png";
            await Capture(this,"faders-matrix.png"); checks["Updated fader screenshot"] = "faders-matrix.png";
        }
        finally { nodes.Close(); await StopNodeHost(); }
    }
}
