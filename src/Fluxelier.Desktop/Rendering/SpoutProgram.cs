using Silk.NET.OpenGL;
using Fluxelier.Media;

namespace Fluxelier.Desktop.Rendering;

public sealed partial class MixerSurface
{
    internal SpoutOutput? ProgramSpoutOutput { get; set; }
    internal VirtualCameraOutput? ProgramVirtualCamera { get; set; }
    private (uint Fbo, uint Texture) _programExportTarget;
    private (int Width, int Height) _programExportTargetSize;
    private (int Width, int Height, bool Alpha) _programExportDrawSize;

    private void RenderProgramExports(SpoutOutput? spout, VirtualCameraOutput? camera, ProgramRecorder? recorder, StillRequest? still, LedOutput? leds,
        uint canvas, int exportWidth, int exportHeight)
    {
        if (recorder is null) ReleaseReadbacks(_recordingReadbacks);
        if (leds is null) ReleaseReadbacks(_ledReadbacks);
        else if (exportHeight < leds.Height) (exportWidth, exportHeight) = (leds.Width, leds.Height);
        if (exportHeight == 0)
        {
            ReleaseProgramExportTarget();
            return;
        }
        _programExportDrawSize = default;
        if (spout is not null)
        {
            spout.SetBlackout(engine.Project.Blackout);
            try { spout.Sample(pixels => ReadProgramFrame(canvas, spout.Width, spout.Height, exportWidth, exportHeight, pixels)); }
            catch (InvalidOperationException error)
            {
                ReleaseProgramExportTarget();
                spout.Fail("Spout Program export failed · " + error.Message);
            }
        }
        if (camera is not null)
        {
            camera.SetBlackout(engine.Project.Blackout);
            camera.Sample(pixels => ReadProgramFrame(canvas, VirtualCameraOutput.Width, VirtualCameraOutput.Height,
                exportWidth, exportHeight, pixels));
        }
        if (recorder is not null) ReadProgram(_recordingReadbacks, recorder, canvas, exportWidth, exportHeight);
        if (leds is not null) ReadProgram(_ledReadbacks, leds, canvas, exportWidth, exportHeight);
        if (still is not null) CompleteStill(still, canvas, exportWidth, exportHeight);
    }

    private unsafe void ReadProgramFrame(uint canvas, int width, int height, int targetWidth, int targetHeight, byte[] rgba)
    {
        DrawProgramExport(canvas, width, height, targetWidth, targetHeight);
        fixed (byte* pixels = rgba) _gl!.ReadPixels(0, 0, (uint)width, (uint)height, PixelFormat.Rgba, PixelType.UnsignedByte, pixels);
    }

    private void DrawProgramExport(uint canvas, int width, int height, int targetWidth, int targetHeight, bool alpha = false)
    {
        if (_programExportTargetSize != (targetWidth, targetHeight) || _programExportTarget.Fbo == 0)
        {
            ReleaseProgramExportTarget();
            _programExportTarget = CreateTemporalTarget((uint)targetWidth, (uint)targetHeight);
            _programExportTargetSize = (targetWidth, targetHeight);
        }
        var gl = _gl!;
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, _programExportTarget.Fbo);
        if (_programExportDrawSize != (width, height, alpha))
        {
            gl.ClearColor(0, 0, 0, alpha && !engine.Project.Blackout ? 0 : 1);
            gl.Clear(ClearBufferMask.ColorBufferBit);
            var aspect = (double)_width / _height;
            var visibleWidth = Math.Min(width, Math.Max(1, (int)Math.Round(height * aspect)));
            var visibleHeight = Math.Min(height, Math.Max(1, (int)Math.Round(width / aspect)));
            int x = (width - visibleWidth) / 2, y = (height - visibleHeight) / 2;
            if (alpha) PresentRecordingAlpha(canvas, x, y, visibleWidth, visibleHeight);
            else PresentUnwarped(canvas, x, y, visibleWidth, visibleHeight, OutputMaster);
            _programExportDrawSize = (width, height, alpha);
        }
    }

    private void ReleaseProgramExportTarget()
    {
        if (_gl is not null) DeleteTarget(_programExportTarget);
        _programExportTarget = default;
        _programExportTargetSize = default;
        _programExportDrawSize = default;
    }
}
