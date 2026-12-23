using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.VisualTree;
using VideoMixer.Core;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyCameraMoveEditor(Dictionary<string, object> checks, string directory)
    {
        void Check(bool success, string label)
        {
            if (!success) throw new IOException("Camera editor: " + label);
            checks[label] = true;
        }
        static async Task Wait(Func<bool> ready)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while (!ready()) await Task.Delay(20, timeout.Token);
        }
        static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static Button ButtonIn(Window w, string text) => w.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, text));
        static CheckBox EaseIn(Window w) => w.GetVisualDescendants().OfType<CheckBox>().Single(c => Equals(c.Content, "Ease in/out"));
        static CheckBox GripLink(Window w) => w.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Name == "LinkGripAngles");
        static ComboBox LengthMode(Window w) => PathField(w, "GripLengthMode");
        static NumericUpDown TimeField(Window w, string name) => w.GetVisualDescendants().OfType<NumericUpDown>().Single(n => n.Name == name);
        static ComboBox PathField(Window w, string name) => w.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == name);
        static (byte R, byte G) ReadCropCenter(CameraMoveWindow window, CameraMoveView preview)
        {
            var size = new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height);
            var dpi = new Vector(96, 96);
            var center = preview.TranslatePoint(new Point(preview.Bounds.Width / 2, preview.Bounds.Height / 2), window)!.Value;
            using var snapshot = new RenderTargetBitmap(size, dpi);
            snapshot.Render(window);
            using var pixels = new WriteableBitmap(size, dpi, PixelFormat.Rgba8888, AlphaFormat.Premul);
            using var buffer = pixels.Lock();
            snapshot.CopyPixels(buffer);
            var address = buffer.Address + (int)center.Y * buffer.RowBytes + (int)center.X * 4;
            return (System.Runtime.InteropServices.Marshal.ReadByte(address), System.Runtime.InteropServices.Marshal.ReadByte(address, 1));
        }
        static void CheckPreviewPixel((byte R, byte G) actual, CameraMoveView preview, CameraView crop)
        {
            var source = (WriteableBitmap)preview.Frame!;
            var x = (int)((crop.X + crop.Width / 2) * source.PixelSize.Width);
            var y = (int)((crop.Y + crop.Height / 2) * source.PixelSize.Height);
            using var buffer = source.Lock();
            var address = buffer.Address + y * buffer.RowBytes + x * 4;
            var red = System.Runtime.InteropServices.Marshal.ReadByte(address);
            var green = System.Runtime.InteropServices.Marshal.ReadByte(address, 1);
            if (Math.Abs(actual.R - red) > 3 || Math.Abs(actual.G - green) > 3)
                throw new IOException($"Expected source pixel ({x}, {y}) at {preview.Seconds:F3}s: RG ({red}, {green}), preview {actual}.");
        }
        var image = Path.Combine(directory, "camera-editor-chart.png");
        var video = Path.Combine(directory, "camera-editor-motion.mkv");
        var ffmpeg = _media.FfmpegPath!;
        await ExternalProcess.RunAsync(ffmpeg, ["-loglevel","error","-y","-f","lavfi","-i",
            "nullsrc=s=1600x900,format=gbrp,geq=r='255*X/W':g='255*Y/H':b='128+90*sin(15*X/W+8*Y/H)'", "-frames:v","1",image],
            null, TimeSpan.FromSeconds(30));
        await ExternalProcess.RunAsync(ffmpeg, ["-loglevel","error","-y","-f","lavfi","-i","testsrc2=s=480x270:r=24","-t","2","-c:v","ffv1",video],
            null, TimeSpan.FromSeconds(30));
        var fixture = new MixerEngine();
        var layer = fixture.Project.Layers[0];
        fixture.SetClip(layer.Id, 0, MediaImport.FromFile(image) with { Framing = new ClipFraming(2) });
        fixture.SetClip(layer.Id, 1, MediaImport.FromFile(video));
        _engine.Load(fixture.Project);
        Select(layer.Id, 0, true);
        await Wait(() => _media.FrameFor(layer.Id) is { Version: > 0 });
        var live = _media.FrameFor(layer.Id);
        var clip = layer.ActiveClip!;
        async Task<CameraMoveWindow> Open()
        {
            Click(_cameraMove);
            await Wait(() => OwnedWindows.OfType<CameraMoveWindow>().Any(w => ButtonIn(w, "Apply").IsEnabled));
            return OwnedWindows.OfType<CameraMoveWindow>().Single();
        }
        var editor = await Open();
        var views = editor.GetVisualDescendants().OfType<CameraMoveView>().ToArray();
        var board = views.First(v => v.Focusable);
        editor.UpdateLayout();
        static void Drag(CameraMoveWindow editor, CameraMoveView board, double x0, double y0, double x1, double y1)
        {
            var area = board.Area;
            Point At(double x, double y) => new(area.X + x*area.Width, area.Y + y*area.Height);
            DragInView(editor, board, At(x0,y0), At(x1,y1));
        }
        static void DragInView(CameraMoveWindow editor, CameraMoveView board, Point start, Point end, Action? whileHeld = null)
        {
            var press = board.TranslatePoint(start, editor)!.Value;
            var release = board.TranslatePoint(end, editor)!.Value;
            using var mouse = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
            board.RaiseEvent(new PointerPressedEventArgs(board, mouse, editor, press, 0,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None));
            if (mouse.Captured != board) throw new IOException("Camera crop did not capture the drag.");
            board.RaiseEvent(new PointerEventArgs(PointerMovedEvent, board, mouse, editor, release, 1,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), KeyModifiers.None));
            whileHeld?.Invoke();
            board.RaiseEvent(new PointerReleasedEventArgs(board, mouse, editor, release, 2,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
        }
        static void DragGrip(CameraMoveWindow editor, CameraMoveView board, bool before, double strength, Action? whileHeld = null)
        {
            var grips = board.StrengthGrips() ?? throw new IOException("Missing smoothing grips.");
            var grip = before ? grips.Before : grips.After;
            DragInView(editor, board, grip.Position, grip.At(strength), whileHeld);
        }
        static void AimGrip(CameraMoveWindow editor, CameraMoveView board, bool before, double degrees,
            double? strength = null, Action? whileHeld = null)
        {
            var grips = board.StrengthGrips()!.Value;
            var grip = before ? grips.Before : grips.After;
            var (sin, cos) = Math.SinCos(degrees * (Math.PI / 180));
            var target = grip.Center + new Vector(cos, sin) * (grip.Inner + grip.Travel * (strength ?? grip.Strength)) + grip.Offset;
            DragInView(editor, board, grip.Position, target, whileHeld);
        }
        editor.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>()
            .Single(button => Equals(button.Content, "Draw frame")).IsChecked = true;
        Drag(editor, board, .08, .27, .38, .57);
        var choices = editor.GetVisualDescendants().OfType<ComboBox>().ToArray();
        choices.Single(c => c.Items.Contains("End · orange")).SelectedIndex = 1;
        Drag(editor, board, .83, .20, .58, .45);
        PathField(editor, "OutwardPath").SelectedIndex = 1;
        var duration = TimeField(editor, "DurationSeconds");
        duration.Value = 1.6m;
        var move = board.Move!;
        Check(Math.Abs(move.Start.Size - .30) < .01 && Math.Abs(move.End.Size - .25) < .01 && move.Start.X < move.End.X,
            "Pointer drags author two distinct crop sizes and positions");
        Click(ButtonIn(editor, "Play preview"));
        await Wait(() => board.Seconds is > .25 and < .75);
        Click(ButtonIn(editor, "Pause"));
        var held = board.Seconds;
        await Task.Delay(90);
        Check(held == board.Seconds && clip.Framing!.Travel is null && ReferenceEquals(live, _media.FrameFor(layer.Id)),
            "Sine preview pauses independently without editing the live clip");
        using (var snapshot = new RenderTargetBitmap(new PixelSize((int)editor.Bounds.Width, (int)editor.Bounds.Height), new Vector(96, 96)))
        {
            snapshot.Render(editor);
            snapshot.Save(Path.Combine(directory, "camera-move-editor.png"), PngBitmapEncoderOptions.Default);
        }
        Click(ButtonIn(editor, "Resume"));
        await Wait(() => board.Seconds == move.Seconds);
        Check(Equals(ButtonIn(editor, "Play preview").Content, "Play preview"), "The preview holds exactly the authored end frame after the move");
        Click(ButtonIn(editor, "Apply"));
        await Wait(() => !_cameraEditorOpen);
        Check(clip.Framing?.Travel == move && ReferenceEquals(live, _media.FrameFor(layer.Id)), "Apply commits the draft on the current native decoder");
        _engine.Execute(new(ControlAction.LaunchClip, layer.Id, 0));
        await Wait(() => _media.FrameFor(layer.Id) is { Version: > 0 } && layer.TimeSeconds >= .35);
        _engine.Execute(new(ControlAction.PauseLayer, layer.Id));
        var expected = board.Geometry.At(move, layer.TimeSeconds);
        var actual = await _preview.ProbeAsync();
        Check(Math.Abs(actual.Red - 255*(expected.X + expected.Width/2)) < 5 &&
            Math.Abs(actual.Green - 255*(expected.Y + expected.Height/2)) < 5, "GPU output follows the editor's sinusoidal crop on the source chart");
        _engine.Undo();
        Check(clip.Framing!.Travel is null && layer.Paused, "Undo removes only the camera edit from a paused clip");
        _engine.Redo();
        foreach (var loop in new[] { CameraLoop.Restart, CameraLoop.PingPong })
        {
            var looping = await Open();
            var loopBoard = looping.GetVisualDescendants().OfType<CameraMoveView>().First(v => v.Focusable);
            var fields = looping.GetVisualDescendants().OfType<ComboBox>().ToList();
            fields.Single(c => c.Items.Contains("Ping-pong")).SelectedIndex = (int)loop;
            fields.Single(c => c.Items.Contains("End · orange")).SelectedIndex = 1;
            TimeField(looping, "DurationSeconds").Value = 1;
            Check(loopBoard.Seconds == 1, $"{loop} leaves the end crop selectable in the editor");
            Click(ButtonIn(looping, "Play preview"));
            await Wait(() => loopBoard.Seconds > .85);
            await Wait(() => loopBoard.Seconds < .75);
            var position = loopBoard.Seconds;
            Check(loop == CameraLoop.Restart ? position < .25 : position > .45,
                $"{loop} preview crosses the end with the selected behavior");
            if (loop == CameraLoop.PingPong)
                await Wait(() => loopBoard.Returning && loopBoard.Seconds is > .73 and < .8);
            Click(ButtonIn(looping, "Pause"));
            var paused = loopBoard.Seconds;
            await Task.Delay(130);
            Check(loopBoard.Seconds == paused, $"{loop} preview holds its loop position when paused");
            if (loop == CameraLoop.PingPong)
            {
                var preview = looping.GetVisualDescendants().OfType<CameraMoveView>().Single(v => !v.Focusable);
                var linear = ReadCropCenter(looping, preview);
                EaseIn(looping).IsChecked = true;
                var smooth = ReadCropCenter(looping, preview);
                var sample = loopBoard.Geometry.ViewAtProgress(loopBoard.Move!, paused * paused * (3 - 2 * paused));
                CheckPreviewPixel(linear, preview, loopBoard.Geometry.ViewAtProgress(loopBoard.Move!, paused));
                CheckPreviewPixel(smooth, preview, sample);
                Check(loopBoard.Seconds == paused && smooth != linear,
                    "Toggling easing on the paused return leg changes the preview pixels at the same time");
                var accelerate = TimeField(looping, "AccelerateSeconds");
                var brake = TimeField(looping, "BrakeSeconds");
                Check(accelerate.Value == .5m && brake.Value == .5m, "Default ramps follow half of the one-way duration");
                accelerate.Value = .9m;
                Check(!ButtonIn(looping, "Apply").IsEnabled, "Overlapping ramps cannot be applied");
                accelerate.Value = .12m;
                brake.Value = .48m;
                var custom = ReadCropCenter(looping, preview);
                var customSample = loopBoard.Geometry.ViewAtProgress(loopBoard.Move!, 1 - ((1 - paused) - .04) / .8);
                CheckPreviewPixel(custom, preview, customSample);
                Check(loopBoard.Seconds == paused && custom != smooth,
                    "Custom acceleration and braking change the paused return crop without moving the playhead");
            }
            var pausedFrame = _media.FrameFor(layer.Id);
            Click(ButtonIn(looping, "Apply"));
            await Wait(() => !_cameraEditorOpen);
            Check(clip.Framing!.Travel!.Loop == loop && layer.Paused && ReferenceEquals(pausedFrame, _media.FrameFor(layer.Id)),
                $"{loop} applies without restarting the current native decoder");
            _engine.Execute(new(ControlAction.LaunchClip, layer.Id, 0));
            await Wait(() => layer.TimeSeconds >= 1.25 && _media.FrameFor(layer.Id) is { Version: > 0 });
            _engine.Execute(new(ControlAction.PauseLayer, layer.Id));
            var legTime = layer.TimeSeconds - 1;
            var progress = loop == CameraLoop.Restart ? legTime : 1 - legTime;
            if (loop == CameraLoop.PingPong) progress = 1 - (legTime - .04) / .8;
            var crop = board.Geometry.ViewAtProgress(clip.Framing.Travel, progress);
            var pixel = await _preview.ProbeAsync();
            Check(legTime is > 0 and < 1 && Math.Abs(pixel.Red - 255 * (crop.X + crop.Width / 2)) < 5 &&
                Math.Abs(pixel.Green - 255 * (crop.Y + crop.Height / 2)) < 5, $"{loop} GPU output samples the correct second leg of the sine path");
        }
        var reopened = await Open();
        Check(EaseIn(reopened).IsChecked == true, "The editor restores easing on the saved move");
        Check(TimeField(reopened, "AccelerateSeconds").Value == .12m && TimeField(reopened, "BrakeSeconds").Value == .48m,
            "The editor restores independent ramp times");
        Check(reopened.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Items.Contains("Ping-pong")).SelectedIndex == (int)CameraLoop.PingPong,
            "The editor restores the saved camera loop mode");
        var outwardTime = TimeField(reopened, "DurationSeconds");
        var returnTime = TimeField(reopened, "ReturnDurationSeconds");
        outwardTime.Value = 2;
        Check(returnTime.Value is null && returnTime.PlaceholderText == "2",
            "An unset return time follows the outward duration");
        returnTime.Value = 1;
        var outwardBoard = reopened.GetVisualDescendants().OfType<CameraMoveView>().First(v => v.Focusable);
        var returnPreview = reopened.GetVisualDescendants().OfType<CameraMoveView>().Single(v => !v.Focusable);
        var legDisplay = reopened.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "CameraMoveTime");
        Click(ButtonIn(reopened, "Play preview"));
        await Wait(() => outwardBoard.Returning && outwardBoard.Seconds is > .55 and < .68);
        Click(ButtonIn(reopened, "Pause"));
        var returnPixel = ReadCropCenter(reopened, returnPreview);
        var previewCrop = board.Geometry.ViewAtProgress(outwardBoard.Move!, 1 - ((1 - outwardBoard.Seconds) - .04) / .8);
        CheckPreviewPixel(returnPixel, returnPreview, previewCrop);
        Check(legDisplay.Text!.StartsWith("Return"),
            "The preview uses the one-second return and its easing after a two-second outward leg");
        var returnAccelerate = TimeField(reopened, "ReturnAccelerateSeconds");
        var returnBrake = TimeField(reopened, "ReturnBrakeSeconds");
        Check(returnAccelerate.Value is null && returnBrake.Value is null, "Existing moves inherit both return ramps");
        var heldTime = outwardBoard.Seconds;
        returnAccelerate.Value = .95m;
        returnBrake.Value = .3m;
        Check(!ButtonIn(reopened, "Apply").IsEnabled, "Explicit return ramps must fit within the return duration");
        returnAccelerate.Value = .03m;
        returnBrake.Value = .06m;
        TimeField(reopened, "AccelerateSeconds").Value = .6m;
        var customReturnPixel = ReadCropCenter(reopened, returnPreview);
        var customReturnCrop = board.Geometry.ViewAtProgress(outwardBoard.Move!, 1 - ((1 - heldTime) - .01) / .97);
        CheckPreviewPixel(customReturnPixel, returnPreview, customReturnCrop);
        Check(heldTime == outwardBoard.Seconds && returnPixel != customReturnPixel && ButtonIn(reopened, "Apply").IsEnabled,
            "The paused return crop changes at the same time with separate return acceleration and braking");
        var returnPath = PathField(reopened, "ReturnPath");
        Check(returnPath.SelectedIndex == 0 && !TimeField(reopened, "ReturnWaveHeight").IsEnabled,
            "An existing move follows the outward path on return");
        PathField(reopened, "OutwardPath").SelectedIndex = 0;
        var straightReference = outwardBoard.Move!;
        var progressOnReturn = 1 - ((1 - heldTime) - .01) / .97;
        var straightPixel = ReadCropCenter(reopened, returnPreview);
        CheckPreviewPixel(straightPixel, returnPreview, board.Geometry.ViewAtProgress(straightReference, progressOnReturn));
        returnPath.SelectedIndex = 2;
        TimeField(reopened, "ReturnWaveHeight").Value = -20;
        TimeField(reopened, "ReturnWaveCycles").Value = 2;
        var sineReference = straightReference with { Path = CameraPath.Sine, Amplitude = -.2, Cycles = 2 };
        var sinePixel = ReadCropCenter(reopened, returnPreview);
        CheckPreviewPixel(sinePixel, returnPreview, board.Geometry.ViewAtProgress(sineReference, progressOnReturn));
        Check(outwardBoard.Seconds == heldTime && straightPixel != sinePixel && outwardBoard.Move!.Path == CameraPath.Straight,
            "Choosing a separate return sine changes the paused crop at the same playhead");
        reopened.UpdateLayout();
        using (var snapshot = new RenderTargetBitmap(new PixelSize((int)reopened.Bounds.Width, (int)reopened.Bounds.Height), new Vector(96, 96)))
        {
            snapshot.Render(reopened);
            snapshot.Save(Path.Combine(directory, "camera-return-path.png"), PngBitmapEncoderOptions.Default);
        }
        TimeField(reopened, "StartHoldSeconds").Value = 1;
        TimeField(reopened, "EndHoldSeconds").Value = .75m;
        Click(ButtonIn(reopened, "Apply"));
        await Wait(() => !_cameraEditorOpen);
        _engine.Execute(new(ControlAction.LaunchClip, layer.Id, 0));
        await Wait(() => layer.TimeSeconds >= .2 && _media.FrameFor(layer.Id) is { Version: > 0 });
        var startPixel = await _preview.ProbeAsync();
        await Wait(() => layer.TimeSeconds >= 1.65);
        _engine.Execute(new(ControlAction.PauseLayer, layer.Id));
        var outwardCrop = board.Geometry.ViewAtPosition(straightReference, layer.TimeSeconds - 1);
        var outwardPixel = await _preview.ProbeAsync();
        Check(Math.Abs(outwardPixel.Red - 255 * (outwardCrop.X + outwardCrop.Width / 2)) < 5 &&
            Math.Abs(outwardPixel.Green - 255 * (outwardCrop.Y + outwardCrop.Height / 2)) < 5,
            "The GPU output travels straight on the outward leg with a separate sine return");
        _engine.Execute(new(ControlAction.PauseLayer, layer.Id));
        await Wait(() => layer.TimeSeconds >= 3.15);
        var endPixel = await _preview.ProbeAsync();
        await Wait(() => layer.TimeSeconds >= 4.07);
        _engine.Execute(new(ControlAction.PauseLayer, layer.Id));
        var returnElapsed = layer.TimeSeconds - 3.75;
        var outputCrop = board.Geometry.ViewAtProgress(sineReference, 1 - (returnElapsed - .01) / .97);
        var returnOutput = await _preview.ProbeAsync();
        Check(returnElapsed is > .12 and < .52 && Math.Abs(returnOutput.Red - 255 * (outputCrop.X + outputCrop.Width / 2)) < 5 &&
            Math.Abs(returnOutput.Green - 255 * (outputCrop.Y + outputCrop.Height / 2)) < 5,
            "The GPU output follows the independent sine return with its own duration and ramps after both holds");
        var travel = clip.Framing!.Travel!;
        var startCrop = board.Geometry.Constrain(travel.Start);
        var endCrop = board.Geometry.Constrain(travel.End);
        Check(Math.Abs(startPixel.Red - 255 * startCrop.X) < 5 && Math.Abs(startPixel.Green - 255 * startCrop.Y) < 5 &&
            Math.Abs(endPixel.Red - 255 * endCrop.X) < 5 && Math.Abs(endPixel.Green - 255 * endCrop.Y) < 5,
            "The output holds both authored crops at their independent times");
        var holds = await Open();
        var loopChoice = holds.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Items.Contains("Ping-pong"));
        loopChoice.SelectedIndex = (int)CameraLoop.Restart;
        Check(!PathField(holds, "ReturnJoins").IsEnabled, "Return join controls are available only in ping-pong");
        Check(!TimeField(holds, "ReturnSmoothingStrength").IsEnabled, "Return strength is inactive outside ping-pong");
        Check(!PathField(holds, "ReturnPath").IsEnabled && !TimeField(holds, "ReturnWaveCycles").IsEnabled,
            "Return path editing is enabled only in ping-pong mode");
        Check(!TimeField(holds, "ReturnAccelerateSeconds").IsEnabled && !TimeField(holds, "ReturnBrakeSeconds").IsEnabled,
            "Independent return ramps are available only in ping-pong mode");
        Check(!TimeField(holds, "ReturnDurationSeconds").IsEnabled, "The return duration is active only in ping-pong mode");
        Check(!TimeField(holds, "StartHoldSeconds").IsEnabled && !TimeField(holds, "EndHoldSeconds").IsEnabled,
            "Endpoint holds are available only in ping-pong mode");
        loopChoice.SelectedIndex = (int)CameraLoop.PingPong;
        Check(PathField(holds, "OutwardPath").SelectedIndex == 0 && PathField(holds, "ReturnPath").SelectedIndex == 2 &&
            TimeField(holds, "ReturnWaveHeight").Value == -20 && TimeField(holds, "ReturnWaveCycles").Value == 2,
            "Reopening and switching modes restores both paths and the separate return wave settings");
        PathField(holds, "ReturnPath").SelectedIndex = 0;
        Check(holds.GetVisualDescendants().OfType<CameraMoveView>().First().Move?.ReturnPath is null,
            "Selecting Use outward path clears the explicit return shape");
        Check(TimeField(holds, "AccelerateSeconds").Value == .6m && TimeField(holds, "BrakeSeconds").Value == .48m &&
            TimeField(holds, "ReturnAccelerateSeconds").Value == .03m && TimeField(holds, "ReturnBrakeSeconds").Value == .06m,
            "The editor restores all four independently authored ramp times");
        TimeField(holds, "ReturnAccelerateSeconds").Value = null;
        Check(holds.GetVisualDescendants().OfType<CameraMoveView>().First().Move is { ReturnAccelerateSeconds: null, ReturnBrakeSeconds: .06 },
            "Clearing one return ramp keeps the other override");
        var savedReturnTime = TimeField(holds, "ReturnDurationSeconds");
        Check(savedReturnTime.Value == 1 && TimeField(holds, "DurationSeconds").Value == 2,
            "The editor restores separate outward and return durations");
        savedReturnTime.Value = null;
        Check(holds.GetVisualDescendants().OfType<CameraMoveView>().First().Move?.ReturnSeconds is null && savedReturnTime.PlaceholderText == "2",
            "Clearing the return duration restores matching leg times");
        Check(TimeField(holds, "StartHoldSeconds").Value == 1 && TimeField(holds, "EndHoldSeconds").Value == .75m,
            "The editor restores both saved hold times after changing modes");
        var pointsBoard = holds.GetVisualDescendants().OfType<CameraMoveView>().Single(v => v.Focusable);
        var pointsPreview = holds.GetVisualDescendants().OfType<CameraMoveView>().Single(v => !v.Focusable);
        var target = PathField(holds, "EditTarget");
        EaseIn(holds).IsChecked = false;
        TimeField(holds, "StartHoldSeconds").Value = 0;
        TimeField(holds, "EndHoldSeconds").Value = 0;
        TimeField(holds, "DurationSeconds").Value = 1.6m;
        TimeField(holds, "ReturnDurationSeconds").Value = 1.4m;
        target.SelectedIndex = 2;
        holds.UpdateLayout();
        var pointStrength = TimeField(holds, "WaypointSmoothingStrength");
        var beforeStrength = TimeField(holds, "WaypointBeforeStrength");
        var afterStrength = TimeField(holds, "WaypointAfterStrength");
        Check(!pointStrength.IsEnabled && pointStrength.Value is null, "Point strength waits for a selected waypoint");
        Drag(holds, pointsBoard, .43, .67, .45, .68);
        Drag(holds, pointsBoard, .58, .20, .58, .20);
        Check(pointsBoard.Move!.Waypoints!.Points.Length == 2, "Two pointer gestures add outward waypoints");
        var outwardJoins = PathField(holds, "OutwardJoins");
        var returnJoins = PathField(holds, "ReturnJoins");
        var outwardStrength = TimeField(holds, "OutwardSmoothingStrength");
        var returnStrength = TimeField(holds, "ReturnSmoothingStrength");
        Check(pointsBoard.StrengthGrips() is null, "Direct joins leave the source free of smoothing grips");
        Check(!GripLink(holds).IsEnabled, "Grip linking waits for a smooth waypoint");
        var lengthMode = LengthMode(holds);
        Check(!lengthMode.IsEnabled, "Grip length linking waits for a smooth waypoint");
        Check(!outwardStrength.IsEnabled && !returnStrength.IsEnabled && outwardStrength.Value == 50 && returnStrength.Value is null,
            "Legacy curves show the 50 percent default and an inherited return strength");
        Check(outwardJoins.SelectedIndex == 0 && returnJoins.SelectedIndex == 0, "Existing waypoint joins default to direct and match outward");
        outwardJoins.SelectedIndex = 1;
        Check(pointsBoard.Move.LegSmoothWaypoints(true), "Match outward follows an edit to the outward smoothing");
        returnJoins.SelectedIndex = 1;
        Check(pointsBoard.Move.SmoothWaypoints && !pointsBoard.Move.LegSmoothWaypoints(true) && pointsBoard.Move.ReturnPath is null,
            "The same waypoint list can draw smooth outward joins and direct return joins");
        returnJoins.SelectedIndex = 0;
        outwardStrength.Value = 90;
        Check(outwardStrength.IsEnabled && returnStrength.IsEnabled && returnStrength.PlaceholderText == "90" &&
            pointsBoard.Move.LegSmoothingStrength(true) == .9, "An empty return strength follows outward edits on a shared path");
        returnStrength.Value = 20;
        Check(pointsBoard.Move.LegSmoothingStrength(false) == .9 && pointsBoard.Move.LegSmoothingStrength(true) == .2 &&
            pointsBoard.Move.ReturnPath is null && pointsBoard.Move.ReturnSmoothWaypoints is null,
            "Two strengths shape shared waypoints while the return joins still match outward");
        Check(pointStrength.IsEnabled && pointStrength.Value is null && pointStrength.PlaceholderText == "90",
            "The selected outward point initially inherits the outward strength");
        pointStrength.Value = 10;
        Check(beforeStrength.IsEnabled && afterStrength.IsEnabled && beforeStrength.PlaceholderText == "10" &&
            afterStrength.PlaceholderText == "10", "Both sides initially inherit the selected point strength");
        lengthMode.SelectedIndex = (int)CameraGripLengthMode.Equal;
        pointStrength.Value = 40;
        Check(pointsBoard.StrengthGrips() is { Before.Strength: .4, After.Strength: .4 } && beforeStrength.Value is null &&
            afterStrength.Value is null, "Linked inherited lengths follow changes to the common point strength");
        afterStrength.Value = 70;
        Check(beforeStrength.Value == 70 && pointsBoard.StrengthGrips() is { Before.Strength: .7, After.Strength: .7 },
            "Editing the departure percentage also updates the linked approach");
        beforeStrength.Value = null;
        Check(afterStrength.Value is null && pointsBoard.StrengthGrips() is { Before.Strength: .4, After.Strength: .4 },
            "Clearing either linked percentage restores inheritance to both sides");
        lengthMode.SelectedIndex = (int)CameraGripLengthMode.Independent;
        pointStrength.Value = 10;
        var untouched = pointsBoard.Move;
        DragGrip(holds, pointsBoard, true, .1);
        Check(pointsBoard.Move == untouched && beforeStrength.Value is null, "Clicking an inherited grip preserves inheritance");
        AimGrip(holds, pointsBoard, true, 180);
        Check(pointsBoard.Move!.Waypoints!.Points[1].OutwardAngles == new CameraGripAngles(180, null) &&
            beforeStrength.Value is null, "Rotating just the approach keeps its inherited strength");
        DragGrip(holds, pointsBoard, true, -.2);
        DragGrip(holds, pointsBoard, false, 1.2);
        Check(beforeStrength.Value == 0 && afterStrength.Value == 100, "Dragging beyond the grip range clamps both fields");
        DragGrip(holds, pointsBoard, false, .90, () =>
        {
            Check(afterStrength.Value == 90 && beforeStrength.Value == 0 && pointsPreview.InspectedProgress > 2d / 3,
                "The outward departure grip previews the section after the point before pointer release");
            CheckPreviewPixel(ReadCropCenter(holds, pointsPreview), pointsPreview,
                pointsBoard.Geometry.ViewAtProgress(pointsBoard.Move!, pointsPreview.InspectedProgress!.Value));
        });
        Check(pointsPreview.InspectedProgress == 2d / 3, "Releasing the grip restores the selected point preview");
        lengthMode.SelectedIndex = (int)CameraGripLengthMode.Proportional;
        DragGrip(holds, pointsBoard, true, .5, () => Check(pointsBoard.InspectingBefore == true &&
            beforeStrength.Value == 0 && afterStrength.Value == 90, "A zero-weight grip stays pickable and keeps the captured zero length"));
        DragGrip(holds, pointsBoard, false, .6, () => Check(beforeStrength.Value == 0 && afterStrength.Value == 60,
            "The nonzero grip can resize a proportional pair with one zero length"));
        DragGrip(holds, pointsBoard, false, .9);
        lengthMode.SelectedIndex = (int)CameraGripLengthMode.Independent;
        beforeStrength.Value = null;
        Check(pointsBoard.Move.Waypoints!.Points[1].OutwardSides == new CameraWaypointSides(null, .9) &&
            beforeStrength.PlaceholderText == "10", "Clearing one side restores its point default independently");
        DragGrip(holds, pointsBoard, true, .15);
        AimGrip(holds, pointsBoard, false, 270);
        Drag(holds, pointsBoard, .45, .68, .45, .68);
        Check(pointStrength.Value is null, "Selecting another waypoint shows its own override");
        pointStrength.Value = 95;
        target.SelectedIndex = 3;
        Drag(holds, pointsBoard, .45, .68, .45, .68);
        Check(pointStrength.Value is null && pointStrength.PlaceholderText == "20",
            "Selecting the same point on the return shows the independent return default");
        pointStrength.Value = 0;
        Drag(holds, pointsBoard, .58, .20, .58, .20);
        pointStrength.Value = 90;
        Check(beforeStrength.Value is null && afterStrength.Value is null, "Return sides begin independently on a linked path");
        DragGrip(holds, pointsBoard, true, .25, () => Check(pointsPreview.Returning && pointsPreview.InspectedProgress > 2d / 3,
            "The return approach grip previews the opposite section in travel order"));
        DragGrip(holds, pointsBoard, false, .75);
        AimGrip(holds, pointsBoard, true, 90);
        AimGrip(holds, pointsBoard, false, 0);
        Check(pointsBoard.Move.ReturnPath is null && pointsBoard.Move.Waypoints!.Points[1] is
            { OutwardAngles: { Before: 180, After: 270 }, ReturnAngles: { Before: 90, After: 0 } },
            "Four independent grip angles share the same waypoint coordinates");
        Check(pointsBoard.Move.ReturnPath is null && pointsBoard.Move.Waypoints!.Points[1] is
            { OutwardSides: { Before: .15, After: .9 }, ReturnSides: { Before: .25, After: .75 } },
            $"A linked waypoint keeps all four strengths (out {pointsBoard.Move.Waypoints!.Points[1].OutwardSides}, return {pointsBoard.Move.Waypoints.Points[1].ReturnSides})");
        Check(pointsBoard.Move.ReturnPath is null && pointsBoard.Move.Waypoints!.Points[0] is { SmoothingStrength: .95, ReturnSmoothingStrength: 0 } &&
            pointsBoard.Move.Waypoints.Points[1] is { SmoothingStrength: .1, ReturnSmoothingStrength: .9 },
            "Four distinct point strengths keep the return coordinates linked");
        var link = GripLink(holds);
        link.IsChecked = true;
        Check(pointsBoard.StrengthGrips() is { Before.Angle: 90, After.Angle: 270 },
            "Linking aligns the departure to the authored approach");
        AimGrip(holds, pointsBoard, false, 195, whileHeld: () =>
        {
            var pair = pointsBoard.StrengthGrips()!.Value;
            Check(pair.Before.Angle == 15 && pair.After.Angle == 195 && pair.Before.Axis * pair.After.Axis < -.99999 &&
                beforeStrength.Value == 25 && afterStrength.Value == 75,
                "The opposite return grip rotates during the drag and retains its own length");
        });
        Check(pointsBoard.Move.ReturnPath is null && pointsBoard.Move.Waypoints!.Points[1].OutwardAngles == new CameraGripAngles(180, 270) &&
            !pointsBoard.Move.Waypoints.Points[0].ReturnAngles.Linked, "A grip link belongs only to its waypoint and direction");
        lengthMode.SelectedIndex = (int)CameraGripLengthMode.Equal;
        DragGrip(holds, pointsBoard, true, .65);
        Check(pointsBoard.Move.ReturnPath is null && pointsBoard.Move.Waypoints!.Points[1] is
            { ReturnSides: { Linked: true, Before: .65 }, OutwardSides: { Linked: false, Before: .15, After: .9 } } &&
            !pointsBoard.Move.Waypoints.Points[0].ReturnSides.Linked, "A length edit on shared coordinates affects only that waypoint and leg");
        outwardStrength.Value = 50;
        returnStrength.Value = null;
        holds.UpdateLayout();
        using (var snapshot = new RenderTargetBitmap(new PixelSize((int)holds.Bounds.Width, (int)holds.Bounds.Height), new Vector(96, 96)))
        {
            snapshot.Render(holds);
            snapshot.Save(Path.Combine(directory, "camera-point-strength.png"), PngBitmapEncoderOptions.Default);
        }
        outwardStrength.Value = 90;
        returnStrength.Value = 20;
        target.SelectedIndex = 2;
        Drag(holds, pointsBoard, .45, .68, .46, .69);
        Check(pointsBoard.Move.Waypoints!.Points[0] is { SmoothingStrength: .95, ReturnSmoothingStrength: 0 } &&
            pointStrength.Value == 95, "Moving a shared point keeps both strengths attached");
        Drag(holds, pointsBoard, .46, .69, .45, .68);
        target.SelectedIndex = 3;
        Drag(holds, pointsBoard, .45, .68, .45, .68);
        pointStrength.Value = null;
        Check(pointStrength.PlaceholderText == "20" && pointsBoard.Move.Waypoints.Points[0] is
            { SmoothingStrength: .95, ReturnSmoothingStrength: null }, "Clearing a return point restores only its return default");
        target.SelectedIndex = 2;
        Drag(holds, pointsBoard, .58, .20, .58, .20);
        returnStrength.Value = null;
        Check(pointsBoard.Move.ReturnSmoothingStrength is null && pointsBoard.Move.LegSmoothingStrength(true) == .9,
            "Clearing the return strength restores inheritance");
        returnJoins.SelectedIndex = 1;
        Click(ButtonIn(holds, "Delete point"));
        var outwardPoints = pointsBoard.Move!.Waypoints!;
        Check(outwardPoints.Points.Length == 1 && Math.Abs(outwardPoints.Points[0].Y - .68) < .003 &&
            pointsBoard.Move.ReturnPath is null, "Removing a selected outward point also updates an inherited return");
        Check(!pointStrength.IsEnabled && pointStrength.Value is null && outwardPoints.Points[0].SmoothingStrength == .95,
            "Deleting the other point preserves its sibling strength and clears selection");
        target.SelectedIndex = 3;
        Drag(holds, pointsBoard, .45, .68, .45, .68);
        Check(pointsBoard.Move.ReturnPath is null, "Selecting an inherited return point keeps both paths linked");
        Drag(holds, pointsBoard, .45, .68, .48, .25);
        Check(pointsBoard.Move.Waypoints == outwardPoints && pointsBoard.Move.ReturnPath?.Waypoints?.Points.Length == 1 &&
            PathField(holds, "ReturnPath").SelectedIndex == 1, "Dragging an inherited return point creates an independent path");
        var selectedCrop = pointsBoard.Geometry.View(new(.48, .25, (pointsBoard.Move.Start.Size + pointsBoard.Move.End.Size) / 2));
        CheckPreviewPixel(ReadCropCenter(holds, pointsPreview), pointsPreview, selectedCrop);
        PathField(holds, "ReturnPath").SelectedIndex = 2;
        TimeField(holds, "ReturnWaveHeight").Value = 6;
        TimeField(holds, "ReturnWaveCycles").Value = 1;
        Click(ButtonIn(holds, "Play preview"));
        await Wait(() => !pointsBoard.Returning && pointsBoard.Seconds > .25);
        outwardStrength.Value = 85;
        Check(pointsBoard.Move!.SmoothingStrength == .85 && pointsBoard.Seconds > .25 && ButtonIn(holds, "Pause").IsEnabled,
            "Changing outward strength while playing preserves the preview playhead");
        await Wait(() => pointsBoard.Returning && pointsBoard.Seconds is > .78 and < .93);
        Click(ButtonIn(holds, "Pause"));
        var pausedAtPoint = pointsBoard.Seconds;
        var initialPointPixel = ReadCropCenter(holds, pointsPreview);
        Drag(holds, pointsBoard, .48, .25, .48, .72);
        var pointPixel = ReadCropCenter(holds, pointsPreview);
        var shaped = pointsBoard.Move!;
        CheckPreviewPixel(pointPixel, pointsPreview, pointsBoard.Geometry.ViewAtProgress(shaped, pausedAtPoint / 1.4, true));
        Check(pointsBoard.Seconds == pausedAtPoint && pointPixel != initialPointPixel && shaped.Waypoints == outwardPoints,
            "Dragging a return waypoint updates the paused sinusoidal crop at the same time");
        returnJoins.SelectedIndex = 2;
        shaped = pointsBoard.Move!;
        var smoothPixel = ReadCropCenter(holds, pointsPreview);
        CheckPreviewPixel(smoothPixel, pointsPreview, pointsBoard.Geometry.ViewAtProgress(shaped, pausedAtPoint / 1.4, true));
        Check(pointsBoard.Seconds == pausedAtPoint && smoothPixel != pointPixel && shaped.ReturnSmoothWaypoints == true,
            "Switching the sine return to smooth joins changes the paused crop at the same time");
        returnStrength.Value = 0;
        CheckPreviewPixel(ReadCropCenter(holds, pointsPreview), pointsPreview, pointsBoard.Geometry.ViewAtProgress(shaped with
            { ReturnSmoothWaypoints = false }, pausedAtPoint / 1.4, true));
        returnStrength.Value = 35;
        shaped = pointsBoard.Move!;
        var strengthPixel = ReadCropCenter(holds, pointsPreview);
        CheckPreviewPixel(strengthPixel, pointsPreview, pointsBoard.Geometry.ViewAtProgress(shaped, pausedAtPoint / 1.4, true));
        Check(shaped.SmoothingStrength == .85 && shaped.ReturnSmoothingStrength == .35 && smoothPixel != strengthPixel &&
            pointsBoard.Seconds == pausedAtPoint, "Editing only the return strength changes the paused wave crop at the same time");
        pointStrength.Value = 85;
        shaped = pointsBoard.Move!;
        var localPixel = ReadCropCenter(holds, pointsPreview);
        CheckPreviewPixel(localPixel, pointsPreview, pointsBoard.Geometry.ViewAtProgress(shaped, pausedAtPoint / 1.4, true));
        Check(pointsBoard.Seconds == pausedAtPoint && localPixel != strengthPixel &&
            shaped.ReturnPath?.Waypoints?.Points[0].ReturnSmoothingStrength == .85 &&
            shaped.Waypoints!.Points[0].ReturnSmoothingStrength is null,
            "Editing a point on the detached sine return changes only its paused crop");
        DragGrip(holds, pointsBoard, false, .20);
        Check(ReadCropCenter(holds, pointsPreview) == localPixel,
            "The departure setting leaves the paused return approach unchanged");
        DragGrip(holds, pointsBoard, true, .05, () =>
        {
            var draftCrop = pointsBoard.Geometry.ViewAtPosition(pointsBoard.Move!, pausedAtPoint, true);
            var pixel = ReadCropCenter(holds, pointsPreview);
            CheckPreviewPixel(pixel, pointsPreview, draftCrop);
            Check(pixel != localPixel && beforeStrength.Value == 5 && afterStrength.Value == 20,
                "The paused sine return crop and both fields update while the approach grip is held");
        });
        var approachPixel = ReadCropCenter(holds, pointsPreview);
        CheckPreviewPixel(approachPixel, pointsPreview, pointsBoard.Geometry.ViewAtPosition(pointsBoard.Move!, pausedAtPoint, true));
        Check(approachPixel != localPixel && pointsBoard.Seconds == pausedAtPoint,
            "Changing the return approach updates the sine crop at the same paused time");
        beforeStrength.Value = 85;
        var automaticPixel = ReadCropCenter(holds, pointsPreview);
        AimGrip(holds, pointsBoard, false, 210);
        Check(ReadCropCenter(holds, pointsPreview) == automaticPixel, "Turning the departure grip leaves the paused approach crop intact");
        AimGrip(holds, pointsBoard, true, 60, whileHeld: () =>
        {
            var pixel = ReadCropCenter(holds, pointsPreview);
            CheckPreviewPixel(pixel, pointsPreview, pointsBoard.Geometry.ViewAtPosition(pointsBoard.Move!, pausedAtPoint, true));
            Check(pixel != automaticPixel && pointsBoard.Seconds == pausedAtPoint,
                "The paused sine return visibly follows the new approach angle while the grip is held");
        });
        link.IsChecked = true;
        var beforeTurn = ReadCropCenter(holds, pointsPreview);
        AimGrip(holds, pointsBoard, false, 300, whileHeld: () =>
        {
            var pixel = ReadCropCenter(holds, pointsPreview);
            CheckPreviewPixel(pixel, pointsPreview, pointsBoard.Geometry.ViewAtPosition(pointsBoard.Move!, pausedAtPoint, true));
            Check(pointsBoard.Seconds == pausedAtPoint && pixel != beforeTurn && pointsBoard.StrengthGrips() is { Before.Angle: 120, After.Angle: 300 },
                "Turning the linked departure grip updates the paused approach crop on the sine return");
        });
        AimGrip(holds, pointsBoard, true, 60);
        lengthMode.SelectedIndex = (int)CameraGripLengthMode.Equal;
        Check(beforeStrength.Value == 85 && afterStrength.Value == 85, "Linking unequal lengths takes the approach override");
        var longReturnPixel = ReadCropCenter(holds, pointsPreview);
        DragGrip(holds, pointsBoard, false, .03, () =>
        {
            var pair = pointsBoard.StrengthGrips()!.Value;
            var pixel = ReadCropCenter(holds, pointsPreview);
            CheckPreviewPixel(pixel, pointsPreview, pointsBoard.Geometry.ViewAtPosition(pointsBoard.Move!, pausedAtPoint, true));
            Check(pixel != longReturnPixel && pointsBoard.Seconds == pausedAtPoint && beforeStrength.Value == 3 && afterStrength.Value == 3 &&
                pair.Before is { Strength: .03, Angle: 60 } && pair.After is { Strength: .03, Angle: 240 },
                "Shortening the linked departure grip changes the paused sine approach crop before release");
        });
        DragGrip(holds, pointsBoard, true, .85);
        lengthMode.SelectedIndex = (int)CameraGripLengthMode.Independent;
        afterStrength.Value = 42.5m;
        var beforeCoupling = ReadCropCenter(holds, pointsPreview);
        lengthMode.SelectedIndex = (int)CameraGripLengthMode.Proportional;
        Check(ReadCropCenter(holds, pointsPreview) == beforeCoupling && beforeStrength.Value == 85 && afterStrength.Value == 42.5m,
            "Capturing a 2:1 ratio preserves the current return crop and both strengths");
        DragGrip(holds, pointsBoard, false, .02, () =>
        {
            var pair = pointsBoard.StrengthGrips()!.Value;
            var beforeLength = ((Vector)(pair.Before.Position - pair.Before.Offset - pair.Before.Center)).Length;
            var afterLength = ((Vector)(pair.After.Position - pair.After.Offset - pair.After.Center)).Length;
            var pixel = ReadCropCenter(holds, pointsPreview);
            CheckPreviewPixel(pixel, pointsPreview, pointsBoard.Geometry.ViewAtPosition(pointsBoard.Move!, pausedAtPoint, true));
            Check(Math.Abs(beforeLength - 2 * afterLength) < .001 && beforeStrength.Value == 4 && afterStrength.Value == 2 &&
                pointsBoard.Seconds == pausedAtPoint && pixel != beforeCoupling,
                "The proportional departure drag updates both return rays and the paused sine approach before release");
        });
        afterStrength.Value = 90;
        afterStrength.Value = 99;
        Check(beforeStrength.Value == 100 && afterStrength.Value == 50, "Both percentages stop when the longer grip reaches its limit");
        afterStrength.Value = null;
        Check(beforeStrength.Value is null && beforeStrength.PlaceholderText == "85" && afterStrength.PlaceholderText == $"{42.5:0.##}",
            "Clearing a proportional length displays the inherited strengths at the captured ratio");
        DragGrip(holds, pointsBoard, true, 0);
        DragGrip(holds, pointsBoard, false, .425);
        Check(beforeStrength.Value == 85 && afterStrength.Value == 42.5m, "Dragging away from zero restores the captured ratio");
        target.SelectedIndex = 2;
        Drag(holds, pointsBoard, .45, .68, .45, .68);
        DragGrip(holds, pointsBoard, true, .25);
        DragGrip(holds, pointsBoard, true, .95);
        DragGrip(holds, pointsBoard, false, .15);
        AimGrip(holds, pointsBoard, true, 115);
        AimGrip(holds, pointsBoard, false, 315);
        Check(link.IsChecked == false, "The outward waypoint can stay independent of the linked return");
        Check(lengthMode.SelectedIndex == (int)CameraGripLengthMode.Independent, "The outward and return lengths have separate link switches");
        lengthMode.SelectedIndex = (int)CameraGripLengthMode.Equal;
        DragGrip(holds, pointsBoard, false, .7, () => Check(pointsBoard.StrengthGrips() is
            { Before: { Strength: .7, Angle: 115 }, After: { Strength: .7, Angle: 315 } } && link.IsChecked == false,
            "Both outward lengths follow the drag with independent angles"));
        lengthMode.SelectedIndex = (int)CameraGripLengthMode.Independent;
        Check(beforeStrength.Value == 70 && afterStrength.Value == 70, "Unlinking lengths keeps the displayed strengths");
        beforeStrength.Value = 95;
        afterStrength.Value = 15;
        lengthMode.SelectedIndex = (int)CameraGripLengthMode.Proportional;
        DragGrip(holds, pointsBoard, true, .475, () => Check(beforeStrength.Value == 47.5m && afterStrength.Value == 7.5m &&
            link.IsChecked == false && pointsBoard.Move!.ReturnPath!.Value.Waypoints!.Points[0].ReturnSides.Ratio == new CameraGripRatio(1, .5),
            "The outward drag keeps its own proportion with independent angles and preserves the return ratio"));
        DragGrip(holds, pointsBoard, true, .95);
        link.IsChecked = true;
        AimGrip(holds, pointsBoard, false, 320, whileHeld: () => Check(pointsBoard.StrengthGrips() is { Before.Angle: 140, After.Angle: 320 } &&
            pointsBoard.Move!.ReturnPath!.Value.Waypoints!.Points[0].ReturnAngles.Before == 60,
            "Turning the linked outward grips leaves the return axis unchanged"));
        AimGrip(holds, pointsBoard, true, 115);
        link.IsChecked = false;
        Check(pointsBoard.StrengthGrips() is { Before.Angle: 115, After.Angle: 295 },
            "Unlinking preserves both current grip directions");
        AimGrip(holds, pointsBoard, false, 315);
        target.SelectedIndex = 3;
        Drag(holds, pointsBoard, .48, .72, .48, .72);
        Check(link.IsChecked == true && lengthMode.SelectedIndex == (int)CameraGripLengthMode.Proportional &&
            afterStrength.Value == 42.5m, "Selecting the return waypoint restores its own ratio and angle link");
        outwardStrength.Value = 5;
        returnStrength.Value = 10;
        shaped = pointsBoard.Move!;
        holds.UpdateLayout();
        using (var snapshot = new RenderTargetBitmap(new PixelSize((int)holds.Bounds.Width, (int)holds.Bounds.Height), new Vector(96, 96)))
        {
            snapshot.Render(holds);
            snapshot.Save(Path.Combine(directory, "camera-waypoints.png"), PngBitmapEncoderOptions.Default);
            snapshot.Save(Path.Combine(directory, "camera-waypoint-sides.png"), PngBitmapEncoderOptions.Default);
            snapshot.Save(Path.Combine(directory, "camera-strength-grips.png"), PngBitmapEncoderOptions.Default);
            snapshot.Save(Path.Combine(directory, "camera-grip-angles.png"), PngBitmapEncoderOptions.Default);
            snapshot.Save(Path.Combine(directory, "camera-linked-grips.png"), PngBitmapEncoderOptions.Default);
            snapshot.Save(Path.Combine(directory, "camera-grip-lengths.png"), PngBitmapEncoderOptions.Default);
            snapshot.Save(Path.Combine(directory, "camera-proportional-grips.png"), PngBitmapEncoderOptions.Default);
        }
        Click(ButtonIn(holds, "Apply"));
        await Wait(() => !_cameraEditorOpen);
        Check(clip.Framing!.Travel == shaped && layer.Paused, "Applying both waypoint lists preserves the paused live clip");
        _engine.Execute(new(ControlAction.LaunchClip, layer.Id, 0));
        var directMove = shaped with { SmoothWaypoints = false, ReturnSmoothWaypoints = false };
        foreach (var (back, before) in new[] { (false, true), (false, false), (true, true), (true, false) })
        {
            await Wait(() =>
            {
                var elapsed = layer.TimeSeconds;
                var position = shaped.PositionAt(elapsed, out var returning);
                var t = position / shaped.LegDuration(returning);
                if (returning != back || (before == back ? t is < .60 or > .90 : t is < .10 or > .40) ||
                    _media.FrameFor(layer.Id) is not { Version: > 0 }) return false;
                // Pause on a distinguishable part of the approach even if the UI tick arrives late.
                return !before || Math.Abs(pointsBoard.Geometry.At(shaped, elapsed).Y - pointsBoard.Geometry.At(directMove, elapsed).Y) * 255 > 7;
            });
            _engine.Execute(new(ControlAction.PauseLayer, layer.Id));
            var crop = pointsBoard.Geometry.At(shaped, layer.TimeSeconds);
            var probe = await _preview.ProbeAsync();
            string leg = back ? "return" : "outward";
            string side = before ? "approach" : "departure";
            Check(Math.Abs(probe.Red - 255 * (crop.X + crop.Width / 2)) < 5 && Math.Abs(probe.Green - 255 * (crop.Y + crop.Height / 2)) < 5,
                $"GPU output follows the {leg} waypoint {side}");
            var direct = pointsBoard.Geometry.At(directMove, layer.TimeSeconds);
            if (before) Check(Math.Abs(probe.Green - 255 * (direct.Y + direct.Height / 2)) > 5,
                back ? "The return GPU sample distinguishes the smooth wave from the direct join" :
                "The outward GPU sample distinguishes the smooth curve from the corner");
            if (!back || before) _engine.Execute(new(ControlAction.PauseLayer, layer.Id));
        }
        var savedPoints = await Open();
        var savedBoard = savedPoints.GetVisualDescendants().OfType<CameraMoveView>().Single(v => v.Focusable);
        Check(savedBoard.Move == shaped, "Reopening the editor restores both waypoint lists and the return wave");
        Check(PathField(savedPoints, "OutwardJoins").SelectedIndex == 1 && PathField(savedPoints, "ReturnJoins").SelectedIndex == 2,
            "Reopening the camera editor restores both authored join settings");
        Check(TimeField(savedPoints, "OutwardSmoothingStrength").Value == 5 && TimeField(savedPoints, "ReturnSmoothingStrength").Value == 10,
            "Reopening restores independent outward and return strengths");
        PathField(savedPoints, "EditTarget").SelectedIndex = 3;
        savedPoints.UpdateLayout();
        Drag(savedPoints, savedBoard, .48, .72, .48, .72);
        Check(TimeField(savedPoints, "WaypointSmoothingStrength").Value == 85,
            "Reopening and selecting the saved return point restores its override");
        Check(LengthMode(savedPoints).SelectedIndex == (int)CameraGripLengthMode.Proportional && TimeField(savedPoints, "WaypointBeforeStrength").Value == 85 &&
            TimeField(savedPoints, "WaypointAfterStrength").Value == 42.5m, "Reopening restores the unequal proportional return lengths");
        Check(GripLink(savedPoints).IsChecked == true && savedBoard.StrengthGrips() is { Before.Angle: 60, After.Angle: 240 } &&
            savedBoard.Move!.Waypoints!.Points[0].OutwardAngles == new CameraGripAngles(115, 315),
            "Reopening restores both rays for each travel direction");
        Drag(savedPoints, savedBoard, .48, .72, 0, 0);
        var corner = savedBoard.StrengthGrips()!.Value;
        var inside = new Rect(savedBoard.Bounds.Size).Deflate(6);
        Check(inside.Contains(corner.Before.At(0)) && inside.Contains(corner.Before.At(1)) &&
            inside.Contains(corner.After.At(0)) && inside.Contains(corner.After.At(1)) &&
            ((Vector)(corner.Before.At(0) - corner.After.At(0))).Length > 14,
            "At the source corner both grips stay distinct and reachable over their full range");
        var edgePoint = savedBoard.Move!.ReturnPath!.Value.Waypoints!.Points[0];
        DragGrip(savedPoints, savedBoard, false, .6, () => PathField(savedPoints, "EditTarget").SelectedIndex = 2);
        Check(savedBoard.InspectingBefore is null && savedBoard.SelectedWaypoint == -1 && savedBoard.Move.Waypoints == shaped.Waypoints &&
            savedBoard.Move.ReturnPath.Value.Waypoints!.Points[0] == (edgePoint with { ReturnSides = edgePoint.ReturnSides.WithStrength(false, .6) }),
            "Switching direction during a grip drag releases capture without moving a point or editing the other leg");
        Click(ButtonIn(savedPoints, "Remove move"));
        await Wait(() => !_cameraEditorOpen);
        Check(clip.Framing is { Travel: null, Scale: 2 }, "Removing a saved move restores its static original-size framing");
        Select(layer.Id, 1, false);
        var movie = await Open();
        var videoBoard = movie.GetVisualDescendants().OfType<CameraMoveView>().First(v => v.Focusable);
        var bitmap = (WriteableBitmap)videoBoard.Frame!;
        byte[] FrameBytes()
        {
            using var buffer = bitmap.Lock();
            var bytes = new byte[buffer.RowBytes * buffer.Size.Height];
            System.Runtime.InteropServices.Marshal.Copy(buffer.Address, bytes, 0, bytes.Length);
            return bytes;
        }
        var first = FrameBytes();
        movie.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Items.Contains("Ping-pong")).SelectedIndex = (int)CameraLoop.PingPong;
        EaseIn(movie).IsChecked = true;
        TimeField(movie, "DurationSeconds").Value = 1;
        TimeField(movie, "StartHoldSeconds").Value = .8m;
        TimeField(movie, "EndHoldSeconds").Value = 1.2m;
        var timer = movie.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "CameraMoveTime");
        Click(ButtonIn(movie, "Play preview"));
        await Wait(() => !first.AsSpan().SequenceEqual(FrameBytes()));
        Check(videoBoard.Seconds == 0 && timer.Text!.StartsWith("Start hold"),
            "The moving video plays during the initial start hold and the editor shows the countdown");
        await Wait(() => videoBoard.Seconds > .25);
        Check(!first.AsSpan().SequenceEqual(FrameBytes()), "Video frames advance inside the private moving preview");
        TimeField(movie, "BrakeSeconds").Value = .2m;
        TimeField(movie, "ReturnDurationSeconds").Value = .5m;
        TimeField(movie, "ReturnAccelerateSeconds").Value = .05m;
        TimeField(movie, "ReturnBrakeSeconds").Value = .25m;
        PathField(movie, "ReturnPath").SelectedIndex = 2;
        Check(videoBoard.Move?.ReturnPath?.Path == CameraPath.Sine && ButtonIn(movie, "Pause").IsEnabled,
            "Choosing a separate return path while previewing a video keeps playback running");
        Check(videoBoard.Move is { ReturnAccelerateSeconds: .05, ReturnBrakeSeconds: .25 } && ButtonIn(movie, "Pause").IsEnabled,
            "Editing return ramps during video preview keeps playback running");
        Check(videoBoard.Move?.RampTimes == new CameraRampTimes(.5, .2) && videoBoard.Seconds > .25 && ButtonIn(movie, "Pause").IsEnabled,
            "Changing ramp time during a video preview keeps playback running");
        await Wait(() => videoBoard.Seconds > .85);
        await Wait(() => timer.Text!.StartsWith("End hold"));
        Click(ButtonIn(movie, "Pause"));
        var frozenCountdown = timer.Text;
        await Task.Delay(150);
        Check(videoBoard.Seconds == 1 && timer.Text == frozenCountdown,
            "Pausing in the end hold freezes the endpoint and its countdown");
        using (var snapshot = new RenderTargetBitmap(new PixelSize((int)movie.Bounds.Width, (int)movie.Bounds.Height), new Vector(96, 96)))
        {
            snapshot.Render(movie);
            snapshot.Save(Path.Combine(directory, "camera-end-hold.png"), PngBitmapEncoderOptions.Default);
        }
        Click(ButtonIn(movie, "Resume"));
        var turning = FrameBytes();
        await Wait(() => !turning.AsSpan().SequenceEqual(FrameBytes()));
        Check(videoBoard.Seconds == 1 && timer.Text!.StartsWith("End hold"),
            "The end hold resumes at the same crop while the video keeps playing");
        await Wait(() => videoBoard.Returning && videoBoard.Seconds is > 0 and < .4);
        Check(videoBoard.Move?.ReturnSeconds == .5 && timer.Text!.StartsWith("Return"), "Changing the return time while playing updates the video preview");
        Check(!turning.AsSpan().SequenceEqual(FrameBytes()) && Equals(ButtonIn(movie, "Pause").Content, "Pause"),
            "The video keeps playing while the camera returns along its path");
        PathField(movie, "EditTarget").SelectedIndex = 3;
        movie.UpdateLayout();
        Drag(movie, videoBoard, .5, .5, .52, .55);
        Check(videoBoard.Move!.ReturnPath?.Waypoints?.Points.Length == 1 && videoBoard.Move.Waypoints is null &&
            ButtonIn(movie, "Pause").IsEnabled, "Adding a return waypoint during video playback leaves the preview running");
        PathField(movie, "ReturnJoins").SelectedIndex = 2;
        Check(videoBoard.Move.ReturnSmoothWaypoints == true && ButtonIn(movie, "Pause").IsEnabled,
            "Enabling smooth return joins during a video preview keeps playback running");
        TimeField(movie, "ReturnSmoothingStrength").Value = 70;
        Check(videoBoard.Move.ReturnSmoothingStrength == .7 && ButtonIn(movie, "Pause").IsEnabled,
            "Changing return strength during a video preview keeps playback running");
        TimeField(movie, "WaypointSmoothingStrength").Value = 15;
        Check(videoBoard.Move.ReturnPath?.Waypoints?.Points[0].ReturnSmoothingStrength == .15 && ButtonIn(movie, "Pause").IsEnabled,
            "Changing a return point strength during video preview keeps playback running");
        DragGrip(movie, videoBoard, true, .30);
        DragGrip(movie, videoBoard, true, .15);
        DragGrip(movie, videoBoard, false, .90);
        AimGrip(movie, videoBoard, true, 90, .90);
        AimGrip(movie, videoBoard, false, 90);
        var overlap = videoBoard.StrengthGrips()!.Value;
        Check(((Vector)(overlap.Before.Position - overlap.After.Position)).Length >= 15 &&
            videoBoard.Move!.ReturnPath!.Value.Waypoints!.Points[0].ReturnAngles == new CameraGripAngles(90, 90),
            "Equal rays with equal strength remain separately pickable during video playback");
        AimGrip(movie, videoBoard, true, 150, .15);
        var gripToReset = videoBoard.StrengthGrips()!.Value.Before;
        using (var mouse = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true))
            videoBoard.RaiseEvent(new PointerPressedEventArgs(videoBoard, mouse, movie, videoBoard.TranslatePoint(gripToReset.Position, movie)!.Value,
                0, new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None, 2));
        Check(videoBoard.Move!.ReturnPath!.Value.Waypoints!.Points[0].ReturnAngles == new CameraGripAngles(null, 90) &&
            ButtonIn(movie, "Pause").IsEnabled, "Double-click restores one automatic angle while the video keeps playing");
        Check(videoBoard.Move.ReturnPath?.Waypoints?.Points[0].ReturnSides == new CameraWaypointSides(.15, .9) &&
            ButtonIn(movie, "Pause").IsEnabled, "Both side edits take effect during video playback");
        GripLink(movie).IsChecked = true;
        Check(videoBoard.StrengthGrips() is { Before.Angle: 270, After.Angle: 90 },
            "A single authored departure supplies the axis when linking");
        AimGrip(movie, videoBoard, true, 20, whileHeld: () => Check(ButtonIn(movie, "Pause").IsEnabled &&
            videoBoard.StrengthGrips() is { Before.Angle: 20, After.Angle: 200 }, "Linked grips follow each other in the playing video preview"));
        var resetPair = videoBoard.StrengthGrips()!.Value.After;
        using (var mouse = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true))
            videoBoard.RaiseEvent(new PointerPressedEventArgs(videoBoard, mouse, movie, videoBoard.TranslatePoint(resetPair.Position, movie)!.Value,
                0, new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None, 2));
        var autoPair = videoBoard.StrengthGrips()!.Value;
        Check(GripLink(movie).IsChecked == true && autoPair.Before.Angle is null && autoPair.After.Angle is null &&
            autoPair.Before.Axis * autoPair.After.Axis < -.99999 && videoBoard.Move.ReturnPath?.Waypoints?.Points[0].ReturnSides == new CameraWaypointSides(.15, .9),
            "Double-click restores one automatic shared axis and keeps the separate grip strengths");
        LengthMode(movie).SelectedIndex = (int)CameraGripLengthMode.Proportional;
        DragGrip(movie, videoBoard, false, .6, () => Check(ButtonIn(movie, "Pause").IsEnabled &&
            TimeField(movie, "WaypointBeforeStrength").Value == 10 && TimeField(movie, "WaypointAfterStrength").Value == 60,
            "Both grips keep the 1:6 ratio during the running video preview"));
        Click(ButtonIn(movie, "Replay"));
        await Wait(() => ButtonIn(movie, "Apply").IsEnabled && videoBoard.Seconds > .08);
        Click(ButtonIn(movie, "Cancel"));
        await Wait(() => !_cameraEditorOpen);
        Check(layer.Clips[1]!.Framing is null && ReferenceEquals(layer.ActiveClip, clip) && layer.Paused,
            "Replaying and cancelling the video draft leave the selection's live layer untouched");
        var stale = await Open();
        File.SetLastWriteTimeUtc(video, File.GetLastWriteTimeUtc(video).AddSeconds(3));
        Click(ButtonIn(stale, "Apply"));
        await Wait(() => !_cameraEditorOpen);
        Check(layer.Clips[1]!.Framing is null, "A changed source file invalidates the open camera draft");
    }
}
