using Silk.NET.OpenGL;
using VideoMixer.Media;

namespace VideoMixer.Desktop.Rendering;

public sealed partial class MixerSurface
{
    internal SpoutOutput? ProgramSpoutOutput { get; set; }
    internal VirtualCameraOutput? ProgramVirtualCamera { get; set; }
    private (uint Fbo, uint Texture) _programExportTarget;
    private (int Width, int Height) _programExportTargetSize;
    private (int Width, int Height) _programExportDrawSize;

    private void RenderProgramExports(SpoutOutput? spout, VirtualCameraOutput? camera, uint canvas)
    {
        if (spout is null && camera is null)
        {
            ReleaseProgramExportTarget();
            return;
        }
        var exportWidth = spout?.Width ?? VirtualCameraOutput.Width;
        var exportHeight = spout?.Height ?? VirtualCameraOutput.Height;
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
        if (camera is null) return;
        camera.SetBlackout(engine.Project.Blackout);
        camera.Sample(pixels => ReadProgramFrame(canvas, VirtualCameraOutput.Width, VirtualCameraOutput.Height,
            exportWidth, exportHeight, pixels));
    }

    private unsafe void ReadProgramFrame(uint canvas, int width, int height, int targetWidth, int targetHeight, byte[] rgba)
    {
        if (_programExportTargetSize != (targetWidth, targetHeight) || _programExportTarget.Fbo == 0)
        {
            ReleaseProgramExportTarget();
            _programExportTarget = CreateTemporalTarget((uint)targetWidth, (uint)targetHeight);
            _programExportTargetSize = (targetWidth, targetHeight);
        }
        var gl = _gl!;
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, _programExportTarget.Fbo);
        if (_programExportDrawSize != (width, height))
        {
            gl.ClearColor(0, 0, 0, 1);
            gl.Clear(ClearBufferMask.ColorBufferBit);
            var aspect = (double)_width / _height;
            var visibleWidth = Math.Min(width, Math.Max(1, (int)Math.Round(height * aspect)));
            var visibleHeight = Math.Min(height, Math.Max(1, (int)Math.Round(width / aspect)));
            PresentUnwarped(canvas, (width - visibleWidth) / 2, (height - visibleHeight) / 2, visibleWidth, visibleHeight, OutputMaster);
            _programExportDrawSize = (width, height);
        }
        fixed (byte* pixels = rgba) gl.ReadPixels(0, 0, (uint)width, (uint)height, PixelFormat.Rgba, PixelType.UnsignedByte, pixels);
    }

    private void ReleaseProgramExportTarget()
    {
        if (_gl is not null) DeleteTemporalTarget(_programExportTarget);
        _programExportTarget = default;
        _programExportTargetSize = default;
        _programExportDrawSize = default;
    }
}
