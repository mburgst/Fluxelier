using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyWorkspaces(Dictionary<string, object> checks, string directory)
    {
        void Check(bool ok, string name)
        {
            if (!ok) throw new IOException($"Workspaces: {name}. Current layout: {CurrentWorkspace()}, width: {_inspectorWidth}.");
            checks[name] = true;
        }

        async Task WaitForLayout(Func<bool> ready)
        {
            for (var i = 0; i < 250 && !ready(); i++) await Task.Delay(30);
            if (!ready()) throw new IOException($"Workspace layout did not settle. Client {ClientSize}, workspace {_workspace.Bounds}, inspector {_inspector.Bounds}, matrix {_matrixScroll.Bounds}.");
        }

        var state = (WindowState, Width, Height);
        var saved = (_settings.PrepareWorkspace, _settings.LiveWorkspace, _settings.InspectorWidth);
        var view = (_workspaceWidthOverride, _inspectorWidth, _inspector.SelectedIndex, _collapseInspector.IsChecked, _compactMatrix.IsChecked);
        var locked = _engine.PerformanceLocked;
        var flyout = (Flyout)_workspaceButton.Flyout!;
        try
        {
            _settings.PrepareWorkspace = WorkspaceLayout.Prepare;
            _settings.LiveWorkspace = WorkspaceLayout.Live;
            _engine.SetPerformanceLocked(false);
            ShowInspector(ClipTab);
            var fixture = new MixerEngine();
            fixture.SetClip(fixture.Project.Layers[0].Id, 0, await SmokeStill(directory, "Workspace", "green"));
            // In a standalone run the Opened handler returns before Windows applies the initial maximize.
            WindowState = WindowState.Normal;
            (Width, Height) = (1600, 900);
            await WaitForLayout(() => WindowState == WindowState.Normal && Math.Abs(ClientSize.Width - 1600) < 1);
            _engine.Load(fixture.Project);
            var project = _engine.Project;
            var layer = project.Layers[0];
            Select(layer.Id, 0, false);
            _engine.Execute(new(ControlAction.LaunchClip, layer.Id, 0));
            _engine.SetPerformanceLocked(true);
            _browser.ShowPlace(MediaPanel.Place.Set);
            for (var tries = 0; tries < 200 && (_media.FrameFor(layer.Id)?.Version ?? 0) == 0; tries++) await Task.Delay(30);
            var frame = _media.FrameFor(layer.Id);
            var active = layer.ActiveClip;
            Check(frame?.Version > 0 && active is not null, "A live picture is ready before changing workspaces");
            var before = (_engine.UndoCount, _dirty, _revision, _engine.PerformanceLockRevision, project.Blackout);
            var commands = Commands().Where(command => command.Group == "Workspace").ToDictionary(command => command.Name);
            Check(commands.Count == 6 && BuildWorkspaceMenu().Items.OfType<MenuItem>().Select(item => item.Header).SequenceEqual(commands.Keys),
                "The menu and command search offer the same six workspace actions while locked");
            commands["Use Prepare workspace"].Run();
            await WaitForLayout(() => _inspector.IsVisible && _inspectorWidth == 520 && Math.Abs(_inspector.Bounds.Width - 520) < 1);
            Check(CurrentWorkspace() == WorkspaceLayout.Prepare && _inspector.IsVisible && _inspectorWidth == 520 && FitsIn(_workspaceButton, this),
                "Prepare opens a wide Media tab with normal tiles");

            flyout.ShowAt(_workspaceButton);
            await Task.Delay(180);
            var root = OpenedPopups.Last().Child ?? throw new IOException("Missing workspace presenter");
            // The presenter also owns scroll buttons. Measure the six workspace commands against the popup.
            var panel = (Control)flyout.Content!;
            var actions = panel.GetVisualDescendants().OfType<Button>().ToArray();
            for (var i = 0; i < 80 && actions.Any(button => button.Bounds.Height == 0); i++) await Task.Delay(25);
            using (var picture = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(root.Bounds.Width), (int)Math.Ceiling(root.Bounds.Height)), new Vector(96, 96)))
            {
                picture.Render(root);
                picture.Save(Path.Combine(directory, "workspaces.png"), PngBitmapEncoderOptions.Default);
                checks["workspaces.png"] = "workspaces.png";
            }
            if (actions.Length != 6 || actions.Any(button => button.Bounds.Height < 40 || !FitsIn(button, root)))
                throw new IOException($"Workspace popup {root.Bounds} · " + string.Join(", ", actions.Select(button =>
                    $"{AutomationProperties.GetName(button)} {button.TranslatePoint(default, root)} {button.Bounds.Size}")));
            checks["Workspace actions fit the popup and have touch-sized buttons"] = true;
            SmokeClick(actions.Single(button => AutomationProperties.GetName(button) == "Use Live workspace"));
            await Task.Delay(150);
            Check(!flyout.IsOpen && CurrentWorkspace() == WorkspaceLayout.Live && !_inspector.IsVisible && FitsIn(_workspaceButton, this),
                "Live hides the inspector, shows compact tiles and keeps the workspace switch accessible");

            ShowInspector(EffectsTab);
            SetInspectorWidth(560);
            SaveInspectorWidth();
            commands["Save current layout as Prepare"].Run();
            var custom = new WorkspaceLayout(WorkspaceTab.Effects, 560, CompactTiles: true);
            Check(_settings.PrepareWorkspace == custom && _settings.LiveWorkspace == WorkspaceLayout.Live, "Saving Prepare leaves Live alone");
            _compactMatrix.IsChecked = false;
            _inspector.SelectedIndex = MacrosTab;
            _collapseInspector.IsChecked = true;
            commands["Save current layout as Live"].Run();
            Width = 1100;
            await WaitForLayout(() => Math.Abs(ClientSize.Width - 1100) < 1 && _workspace.Bounds.Width <= 1100);
            commands["Use Prepare workspace"].Run();
            await WaitForLayout(() => _inspector.IsVisible && _inspectorWidth < 560 &&
                Math.Abs(_inspector.Bounds.Width - _inspectorWidth) < 1 && _matrixScroll.Bounds.Width >= SmallestMatrix - 40);
            Check(CurrentWorkspace() == custom && _inspectorWidth < 560 && _matrixScroll.Bounds.Width >= SmallestMatrix - 40,
                "Recalling a wide layout on a small laptop protects the matrix");
            Width = 1600;
            await WaitForLayout(() => _inspectorWidth == 560 && Math.Abs(_inspector.Bounds.Width - 560) < 1);
            Check(_inspectorWidth == 560 && Math.Abs(_inspector.Bounds.Width - 560) < 1, "Growing the window restores the saved width");
            commands["Use Live workspace"].Run();
            commands["Reset Prepare workspace"].Run();
            commands["Reset Live workspace"].Run();
            Check(CurrentWorkspace() == new WorkspaceLayout(WorkspaceTab.Macros, 560, InspectorHidden: true) &&
                _settings.PrepareWorkspace == WorkspaceLayout.Prepare && _settings.LiveWorkspace == WorkspaceLayout.Live && _settings.InspectorWidth == 560,
                "Reset restores both defaults without switching the view or overwriting the regular width");
            Check(_engine.PerformanceLocked && ReferenceEquals(project, _engine.Project) && ReferenceEquals(active, layer.ActiveClip) &&
                ReferenceEquals(frame, _media.FrameFor(layer.Id)) && before == (_engine.UndoCount, _dirty, _revision, _engine.PerformanceLockRevision, project.Blackout),
                "Workspace changes preserve playback, edit lock, blackout, history and the saved state of the set");

            commands["Use Live workspace"].Run();
            var stop = Commands().Single(command => command.Name == "Stop all layers");
            var confirm = SmokeButton(_stopConfirmation, "Stop all now");
            SmokeClick(_stopAllButton);
            SmokeClick(_stopAllButton);
            await WaitForLayout(() => _stopConfirmation.IsVisible && confirm.Bounds.Height >= 44);
            Check(ReferenceEquals(active, layer.ActiveClip) && ReferenceEquals(frame, _media.FrameFor(layer.Id)) &&
                _stopTimer.IsEnabled && FitsIn(_stopConfirmation, this) && FitsIn(_keepPlaying, _stopConfirmation) &&
                FitsIn(confirm, _stopConfirmation) && FitsIn(_blackout, this),
                "A locked double-click leaves playback running and presents separate stop and cancel actions");
            using (var picture = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(_stopConfirmation.Bounds.Width),
                (int)Math.Ceiling(_stopConfirmation.Bounds.Height)), new Vector(96, 96)))
            {
                picture.Render(_stopConfirmation);
                picture.Save(Path.Combine(directory, "stop-confirmation.png"), PngBitmapEncoderOptions.Default);
                checks["stop-confirmation.png"] = "stop-confirmation.png";
            }
            SmokeClick(_blackout);
            Check(project.Blackout && _stopConfirmation.IsVisible, "Blackout still acts immediately while stop is pending");
            SmokeClick(_blackout);
            SmokeClick(_keepPlaying);
            Check(!_stopConfirmation.IsVisible && !_stopTimer.IsEnabled && ReferenceEquals(active, layer.ActiveClip),
                "Keeping playback cancels the stop and its timer");
            stop.Run();
            Check(_stopConfirmation.IsVisible && ReferenceEquals(active, layer.ActiveClip),
                "Command search uses the same locked stop confirmation");
            _stopDeadline = Environment.TickCount64 - 1;
            SmokeClick(confirm);
            Check(!_stopConfirmation.IsVisible && ReferenceEquals(active, layer.ActiveClip),
                "An expired confirmation is harmless even before the next timer tick");
            stop.Run();
            _stopDeadline = Environment.TickCount64 - 1;
            RefreshStopCountdown();
            Check(!_stopConfirmation.IsVisible && !_stopTimer.IsEnabled && ReferenceEquals(active, layer.ActiveClip),
                "The countdown dismisses itself without changing playback");
            stop.Run();
            _engine.SetPerformanceLocked(false);
            SmokeClick(confirm);
            Check(!_stopConfirmation.IsVisible && ReferenceEquals(active, layer.ActiveClip),
                "Unlocking invalidates an outstanding stop confirmation");
            SmokeClick(_stopAllButton);
            Check(!_stopConfirmation.IsVisible && layer.ActiveClip is null, "Stop all remains immediate while unlocked");
            _engine.Execute(new(ControlAction.LaunchClip, layer.Id, 0));
            _engine.SetPerformanceLocked(true);
            stop.Run();
            SmokeClick(confirm);
            Check(!_stopConfirmation.IsVisible && layer.ActiveClip is null, "Confirming the command stops playback under edit lock");
            _engine.Execute(new(ControlAction.LaunchClip, layer.Id, 0));
            SmokeClick(_stopAllButton);
            _engine.Execute(new(ControlAction.StopAll));
            Check(!_stopConfirmation.IsVisible && layer.ActiveClip is null, "A controller stop bypasses and closes the UI confirmation");
        }
        finally
        {
            CancelStopConfirmation();
            flyout.Hide();
            _engine.SetPerformanceLocked(locked);
            (_settings.PrepareWorkspace, _settings.LiveWorkspace, _settings.InspectorWidth) = saved;
            (_workspaceWidthOverride, _inspectorWidth, _inspector.SelectedIndex, _collapseInspector.IsChecked, _compactMatrix.IsChecked) = view;
            SetInspectorWidth(_inspectorWidth);
            (WindowState, Width, Height) = state;
        }
    }
}
