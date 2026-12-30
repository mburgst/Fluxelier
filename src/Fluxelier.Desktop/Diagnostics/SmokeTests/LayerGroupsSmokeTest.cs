using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyLayerGroups(Dictionary<string, object> checks, string directory)
    {
        void Check(bool success, string label)
        {
            if (!success) throw new IOException("Layer groups: " + label);
            checks["Layer groups · " + label] = true;
        }

        async Task Color(int red, int green, int blue, string label)
        {
            var sample = await ProbeProgramPicture(_preview, .5);
            bool Close() => Math.Abs(sample.Red - red) < 10 && Math.Abs(sample.Green - green) < 10 && Math.Abs(sample.Blue - blue) < 10;
            for (var i = 0; i < 40 && !Close(); i++)
            {
                await Task.Delay(30);
                sample = await ProbeProgramPicture(_preview, .5);
            }
            if (!Close()) throw new IOException($"{label} expected {red}/{green}/{blue}, got {sample}. {_preview.RenderError}");
            Check(_preview.RenderError is null, label);
        }

        var locked = _engine.PerformanceLocked;
        try
        {
            _engine.SetPerformanceLocked(false);
            var fixture = new MixerEngine();
            var project = fixture.Project;
            var rows = project.Layers;
            var colors = new[] { "red", "lime", "blue" };
            for (var i = 0; i < colors.Length; i++)
            {
                rows[i].Name = new[] { "Backdrop", "Shapes", "Type" }[i];
                fixture.SetClip(rows[i].Id, 0, await SmokeStill(directory, "Group-" + colors[i], colors[i]));
            }
            _engine.Load(project);
            Select(rows[1].Id, 0, false);
            foreach (var layer in rows.Take(3)) _engine.Execute(new(ControlAction.LaunchClip, layer.Id));
            await AwaitGroupLayout(() => rows.Take(3).All(row => _media.FrameFor(row.Id)?.Version > 0), "the three layer group images");
            var live = _media.FrameFor(rows[2].Id);
            await Color(0, 0, 255, "Ungrouped top layer");
            Commands().Single(c => c.Name == "Layer groups…").Run();
            var window = _layerGroupsWindow ?? throw new IOException("Missing layer groups window.");
            T Named<T>(string text) where T : Control => window.GetVisualDescendants().OfType<T>()
                .Single(c => AutomationProperties.GetName(c) == text);
            var name = Named<TextBox>("New group name");
            name.Text = "Stage";
            SmokeClick(SmokeButton(window, "Group selected layer"));
            var parent = project.LayerGroups.Single();
            Check(rows[1].LayerGroupId == parent.Id, "One action groups the selected layer");
            name.Text = "Titles";
            SmokeClick(SmokeButton(window, "Create group"));
            var child = project.LayerGroups.Last();
            Named<ComboBox>("Group for Type").SelectedIndex = 2;
            Check(rows[2].LayerGroupId == child.Id, "A layer joins a group without launching it");
            Check(_engine.NestLayerGroup(child.Id, parent.Id), "Nest inside the first group");
            Named<ValueBar>("Stage opacity").Value = .5;
            Named<ValueBar>("Titles opacity").Value = .5;
            await Color(128, 64, 64, "Two isolated mixes apply opacity once per level");
            Check(_preview.ResidentLayerGroupTargets == 2, "Backdrops are bounded by active nesting depth");
            Check(!_engine.NestLayerGroup(parent.Id, child.Id), "Cannot create a cycle");
            var titles = new EffectAddress(EffectScope.Group, GroupId: child.Id);
            var stage = new EffectAddress(EffectScope.Group, GroupId: parent.Id);
            _engine.AddEffect(titles, EffectKind.Invert);
            await Color(191, 128, 0, "Child FX operate before child opacity");
            _engine.AddEffect(stage, EffectKind.Invert);
            await Color(191, 0, 128, "Parent FX process the result of the nested mix");
            _engine.SetChainEnabled(stage, false);
            await Color(191, 128, 0, "Bypassing a parent keeps child effects active");
            Check(ReferenceEquals(live, _media.FrameFor(rows[2].Id)), "Group FX edits keep the original frame");

            SmokeClick(Named<Button>("Effects for Titles"));
            await AwaitGroupLayout(() => _layerGroupsWindow is null && _inspector.SelectedIndex == EffectsTab &&
                _effectRack.GetVisualDescendants().OfType<ComboBox>().Any(box =>
                    AutomationProperties.GetName(box) == "Effect chain target" && box.SelectedItem?.ToString() == "Group · Titles"),
                "the layer group's FX inspector");
            var target = _effectRack.GetVisualDescendants().OfType<ComboBox>()
                .Single(box => AutomationProperties.GetName(box) == "Effect chain target");
            Check(FitsIn(target, _effectRack) && FitsIn(_effectRack.CatalogButton, _effectRack), "The group target leaves room for the catalog");
            target.SelectedIndex = 3;
            Check(target.SelectedItem?.ToString() == "Group · Stage", "The inspector can select a parent by identity");
            Commands().Single(c => c.Name == "Group FX · Titles").Run();
            Check(target.SelectedItem?.ToString() == "Group · Titles", "Command search goes directly to a named FX chain");
            OpenLayerGroups();
            window = _layerGroupsWindow!;
            name = Named<TextBox>("New group name");
            await AwaitGroupLayout(() => FitsIn(name, window) && FitsIn(SmokeButton(window, "Close"), window), "the group mixer layout");
            await SmokeCapture(window, Path.Combine(directory, "layer-groups.png"));
            checks["layer-groups.png"] = "layer-groups.png";
            _engine.SetChainEnabled(titles, false);
            await Color(128, 64, 64, "Chain bypass leaves both mixes in place");
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            await AwaitGroupLayout(() => Math.Abs(window.ClientSize.Width - window.MinWidth) < 2, "the narrow group mixer");
            Check(FitsIn(Named<ValueBar>("Stage opacity"), window) && FitsIn(SmokeButton(window, "Close"), window),
                "Group level and Close remain available on a laptop");
            _engine.SetPerformanceLocked(true);
            Check(!name.IsEnabled && !Named<ComboBox>("Group for Shapes").IsEnabled && !Named<Button>("Edit Stage").IsEnabled,
                "Edit lock protects group membership and routing");
            SmokeClick(Named<Button>("Mute Stage"));
            await Color(255, 0, 0, "Muting a parent hides its children");
            SmokeClick(Named<Button>("Mute Stage"));
            SmokeClick(Named<Button>("Solo Titles"));
            await Color(0, 0, 64, "Solo a child with both group levels still applied");
            SmokeClick(Named<Button>("Solo Titles"));
            _engine.SetPerformanceLocked(false);
            Check(_engine.DissolveLayerGroup(parent.Id), "Dissolve lifts the nested group");
            await Color(0, 128, 128, "Dissolve preserves the child level");
            Check(_engine.Undo() && ReferenceEquals(live, _media.FrameFor(rows[2].Id)), "Undo retains decoder identity");
            await Color(128, 64, 64, "Undo restores the isolated stack");
            _engine.SetLayerGroup(rows[1].Id, project.Show.A.Id);
            _engine.SetLayerGroup(rows[2].Id, project.Show.B.Id);
            _engine.SetLayerGroup(rows[0].Id, project.Show.A.Id);
            _engine.SetCrossfadeEnabled(true);
            _engine.Execute(new(ControlAction.Crossfade), 0);
            await Color(128, 128, 0, "The child on B stays out of the picture on A");
            SmokeClick(Named<Button>("Edit Stage"));
            var routeA = Named<Button>("Route Stage to A");
            var routeB = Named<Button>("Route Stage to B");
            var outside = Named<Button>("Route Stage to Outside");
            await AwaitGroupLayout(() => FitsIn(routeA, window) && FitsIn(routeB, window) && FitsIn(outside, window),
                "all group routes on a narrow screen");
            Check(Named<TextBlock>("Routing for Stage").Text?.StartsWith("Mixed") == true &&
                routeA.IsEnabled && routeB.IsEnabled && outside.IsEnabled && routeA.Focus(Avalonia.Input.NavigationMethod.Tab),
                "Mixed routing is visible and keyboard accessible");
            window.Width = 860;
            window.Height = 710;
            await AwaitGroupLayout(() => Math.Abs(window.ClientSize.Width - 860) < 2, "the route count summary");
            await SmokeCapture(window, Path.Combine(directory, "layer-group-buses.png"));
            checks["layer-group-buses.png"] = "layer-group-buses.png";
            var before = _engine.UndoCount;
            SmokeClick(routeB);
            SmokeClick(outside);
            Check(_engine.UndoCount == before + 1 && !Named<Button>("Route Stage to B").IsEnabled &&
                rows[1].GroupId == project.Show.B.Id && rows[2].GroupId == project.Show.B.Id,
                "One group edit covers nested members and a stale button cannot reroute them");
            await Color(255, 0, 0, "Sending Stage to B leaves the unrelated red layer on A");
            Check(_engine.Undo() && rows[1].GroupId == project.Show.A.Id && rows[2].GroupId == project.Show.B.Id &&
                ReferenceEquals(live, _media.FrameFor(rows[2].Id)), "Undo restores mixed routing and retains the live frame");
            await Color(128, 128, 0, "Undo also restores the mixed image");
            SmokeClick(Named<Button>("Route Stage to Outside"));
            _engine.Execute(new(ControlAction.Crossfade), 1);
            await Color(0, 64, 64, "Outside composites the entire group after the crossfader");
            _engine.Execute(new(ControlAction.Crossfade), 0);
            SmokeClick(Named<Button>("Route Stage to A"));
            await Color(128, 64, 64, "Nested groups also work on bus A");
            _engine.SetChainEnabled(titles, true);
            await Color(191, 128, 0, "Group FX remain active before the A/B crossfade");
            _engine.SetLayerGroup(rows[2].Id, project.Show.B.Id);
            _engine.SetChainEnabled(titles, false);
            _engine.RemoveEffect(stage, parent.Effects.Single().Id);
            _engine.SetChainEnabled(stage, true);
            _engine.AddEffect(stage, EffectKind.Freeze);
            await ProbeProgramPicture(_preview, .5);
            Check(_preview.ResidentTemporalTargets == 2, "One Freeze instance owns separate frames on routes A and B");
            _engine.SetChainEnabled(stage, false);
            await ProbeProgramPicture(_preview, .5);
            Check(_preview.ResidentTemporalTargets == 0, "Bypassing a group releases its histories on both routes");
            _engine.Execute(new(ControlAction.Blackout));
            await Color(0, 0, 0, "Blackout stays final");
            _engine.Execute(new(ControlAction.Blackout));
            _engine.Load(new MixerEngine().Project);
            await AwaitGroupLayout(() => _layerGroupsWindow is null && _preview.ResidentLayerGroupTargets == 0,
                "closing a previous set's group controls and releasing its targets");
            Check(_preview.ResidentLayerGroupTargets == 0, "Unused group buffers are released");
        }
        finally
        {
            _layerGroupsWindow?.Close();
            _engine.SetPerformanceLocked(locked);
        }
    }
}
