using System.Net;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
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
    /// <summary>Pairs the Nodes window with the host that runs in the same process.</summary>
    private async Task<NodeCard> PairNode(NodesWindow nodes)
    {
        nodes.GetVisualDescendants().OfType<TextBox>().Single(box => box.Name == "NodeInvitation").Text = _nodeServer!.Invitation("127.0.0.1").ToString();
        SmokeClick(SmokeButton(nodes, "Connect"));
        for (var tries = 0; tries < 200 && nodes.Cards.Count == 0; tries++) await Task.Delay(25);
        return nodes.Cards.Count == 1 ? nodes.Cards[0] : throw new IOException("The node did not connect.");
    }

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
            name.Text = "Middle renamed";
            name.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            Check(NodeHostName == "Middle renamed","Running node can be renamed from its host panel");
            tabs.SelectedIndex = 0; await Task.Delay(50);
            var card = await PairNode(nodes);
            TextBox Input() => nodes.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "NodeInvitation");
            Check(_nodeServer.ControllerConnected && Input().Text == "" && !Input().IsEffectivelyVisible,"Actual node UI pairs over TLS, clears its invitation and closes the form");
            var layer = _engine.Project.Layers[0]; var active = layer.ActiveClip; var revision = layer.PlaybackRevision;
            ValueBar Bar(string label) => nodes.GetVisualDescendants().OfType<ValueBar>().Single(bar => bar.Label == label);
            Bar("Master").Value = .42; await Wait(() => _engine.Project.MasterOpacity == .42); await Task.Delay(80);
            Check(ReferenceEquals(active,layer.ActiveClip) && revision == layer.PlaybackRevision && _master.Value == .42,
                "Remote master updates local fader without restarting playback");
            for (var step = 0; step <= 20; step++) Bar("Opacity").Value = step / 40d;
            await Wait(() => layer.Opacity == .5); await Task.Delay(150);
            Check(layer.Opacity == .5 && Bar("Opacity").Value == .5,"A remote bar works at once, and its last position arrives");
            Bar("Opacity").Value = 1; await Wait(() => layer.Opacity == 1);
            Check(_master.MinHeight >= 36 && _rowViews.Values.All(r => r.Container.GetVisualDescendants().OfType<Slider>().All(s => s.MinHeight >= 24)),
                "Master and layer faders retain touch-sized interaction areas");
            Click(nodes,"Blackout"); await Wait(() => _engine.Project.Blackout); await Task.Delay(80);
            Check(await _preview.ProbeBrightnessAsync() < 1 && await _outputSurface!.ProbeBrightnessAsync() < 1,"Network blackout reaches both GPU outputs");
            var blackout = SmokeButton(nodes,"Blackout"); await Wait(() => blackout.Classes.Contains("active"));
            Click(nodes,"Blackout"); await Wait(() => !_engine.Project.Blackout); await Task.Delay(80);
            Check(!blackout.Classes.Contains("active"),"The same button shows the picture again");
            Click(nodes,"▶ 02"); await Wait(() => layer.ActiveSlot == 1);
            Check(_engine.Project.Layers.Take(4).All(l => l.ActiveSlot == 1),"Network column launch reaches all populated local layers");
            await Task.Delay(300);
            Check(await _preview.ProbeBrightnessAsync() > 1 && await _outputSurface!.ProbeBrightnessAsync() > 1,"Network-launched sources render on preview and output");
            await Capture(nodes,"nodes-control.png");
            tabs.SelectedIndex = 1; await Task.Delay(100);
            var key = _nodeServer.Invitation("127.0.0.1").Key;
            Check(nodes.GetVisualDescendants().All(v => v is TextBlock text ? text.Text?.Contains(key) != true : v is not TextBox box || box.Text?.Contains(key) != true),"The window never shows the key of the invitation");
            await Capture(nodes,"nodes-host.png");
            tabs.SelectedIndex = 0; await Task.Delay(50); var running = layer.ActiveClip; revision = layer.PlaybackRevision;
            card.Client.Dispose(); await card.Poll(); await Wait(() => !_nodeServer.ControllerConnected);
            await card.Send(NodeAction.Status);
            Check(ReferenceEquals(running,layer.ActiveClip) && SmokeButton(card,"Connect again").IsEffectivelyVisible && !SmokeButton(card,"Play").IsEffectivelyVisible,
                "A lost connection leaves the node playing and says so on its card");
            Click(nodes,"Connect again"); await Wait(() => _nodeServer.ControllerConnected && nodes.Cards.Count == 1 && nodes.Cards[0].Client.Connected);
            Check(!ReferenceEquals(card,nodes.Cards[0]) && ReferenceEquals(running,layer.ActiveClip) && revision == layer.PlaybackRevision,"One click connects it again without a new invitation");
            SmokeClick(SmokeCommand(nodes.Cards[0].Commands(),"Disconnect")); await Wait(() => !_nodeServer.ControllerConnected);
            Check(ReferenceEquals(running,layer.ActiveClip) && revision == layer.PlaybackRevision && nodes.Cards.Count == 0,"Controller disconnect leaves node playback running");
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
            await Task.Delay(80);
            await using (var discovery = new NodeDiscoveryHost(new(_nodeSession!.Id,NodeHostName!,_nodeServer.Port),0,IPAddress.Loopback))
            {
                await nodes.Scan(new IPEndPoint(IPAddress.Loopback,discovery.Port)); await Task.Delay(80);
                var found = nodes.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == "FoundNodes");
                found.SelectedIndex = 0;
                await Task.Delay(100);
                Check(Input().IsEffectivelyVisible && found.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("Middle renamed") == true),
                    "Discovered node selector visibly shows its instance name and address");
                Check(nodes.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "NodeAddress").Text == "127.0.0.1",
                    "Selecting a discovered node fills the manual address without connecting");
                Check(!_nodeServer.ControllerConnected,"Discovery does not authenticate or change playback");
                Input().Text = _nodeServer.Invitation("127.0.0.1").PairingCode;
                await Capture(nodes,"nodes-discovery.png");
                nodes.Width = 820; nodes.Height = 600; await Task.Delay(120);
                Check(FitsIn(SmokeButton(nodes,"Connect"),nodes),"Pairing action remains visible and contained at 820 by 600");
                await Capture(nodes,"nodes-discovery-compact.png");
                nodes.Width = 1100; nodes.Height = 780; await Task.Delay(80);
                var manualAddress = nodes.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "NodeAddress");
                var enteredCode = Input().Text;
                manualAddress.Text = "127.0.0.2";
                await nodes.Scan(new IPEndPoint(IPAddress.Loopback,discovery.Port));
                Check(manualAddress.Text == "127.0.0.2" && Input().Text == enteredCode && found.SelectedItem is null,
                    "Discovery refresh preserves manually edited endpoint and pairing code");
                manualAddress.Text = "127.0.0.1";
                Click(nodes,"Connect"); await Wait(() => _nodeServer.ControllerConnected && Input().Text == "");
                Check(true,"Manual address plus pairing code connects through the actual UI");
                SmokeClick(SmokeCommand(nodes.Cards[0].Commands(),"Disconnect")); await Wait(() => !_nodeServer.ControllerConnected);
            }
            await StopNodeHost(); Check(NodeHost is null,"Stop hosting closes the listener");
            checks["Node controller screenshot"] = "nodes-control.png"; checks["Node host screenshot"] = "nodes-host.png";
            await Capture(this,"faders-matrix.png"); checks["Updated fader screenshot"] = "faders-matrix.png";
        }
        finally { nodes.Close(); await StopNodeHost(); }
    }
}
