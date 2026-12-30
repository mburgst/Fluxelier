using Fluxelier.Core;
using Silk.NET.OpenGL;

namespace Fluxelier.Desktop.Rendering;

public sealed partial class MixerSurface
{
    // One run of adjacent slices can consume the same canvas. Combining non-adjacent
    // runs would change the stacking order where the quads overlap.
    private sealed class SlicePass(OutputSlice slice, int start, int end)
    {
        public readonly OutputSlice Slice = slice;
        public readonly int Start = start, End = end;
        public readonly Guid Token = Guid.NewGuid();
        public readonly CompositeSources Master = new(), A = new(), B = new();

        public void Clear()
        {
            Master.Clear();
            A.Clear();
            B.Clear();
        }
    }

    private SlicePass[] _slicePasses = [];
    private SlicePass? _activePass;
    private bool SplitOutput => _slicePasses.Length != 0 && engine.Project.Mode == SetMode.Vj;
    private Guid HistoryRoute => _activePass?.Token ?? Guid.Empty;

    private void PlanSlicePasses()
    {
        if (_outputProfile is null || !_mappedSlices.Any(mapped => mapped.Slice.Input != OutputSliceSource.Profile))
        {
            _slicePasses = [];
            return;
        }

        var passes = new List<SlicePass>();
        for (var start = 0; start < _mappedSlices.Length;)
        {
            var slice = _mappedSlices[start].Slice;
            var end = start + 1;
            while (end < _mappedSlices.Length && _mappedSlices[end].Slice.Input == slice.Input &&
                _mappedSlices[end].Slice.InputId == slice.InputId) end++;

            // Geometry-only changes (including a drag in the live draft) keep the effect histories.
            var old = passes.Count < _slicePasses.Length ? _slicePasses[passes.Count] : null;
            passes.Add(old is not null && old.Start == start && old.End == end && old.Slice.Id == slice.Id &&
                old.Slice.Input == slice.Input && old.Slice.InputId == slice.InputId ? old : new(slice, start, end));
            start = end;
        }
        _slicePasses = [.. passes];
    }

    private bool IncludesLayer(LayerState layer)
    {
        if (engine.Project.Mode == SetMode.Presentation) return ActivePlaylistFeed == layer.Id;
        if (_outputProfile is null) return true;
        if (_activePass is { } pass) return pass.Slice.Includes(engine.Project, _outputProfile, layer);
        if (!SplitOutput) return !_outputProfile.UseSelectedLayers || _outputProfile.LayerIds.Contains(layer.Id);

        // Resource pruning and upload pacing run once for the whole window.
        foreach (var route in _slicePasses)
            if (route.Slice.Includes(engine.Project, _outputProfile, layer)) return true;
        return false;
    }

    private void RenderSlicePasses(int fb, int width, int height)
    {
        var gl = _gl!;
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, (uint)fb);
        gl.ClearColor(0, 0, 0, 1);
        gl.Clear(ClearBufferMask.ColorBufferBit);
        try
        {
            foreach (var pass in _slicePasses)
            {
                _activePass = pass;
                pass.Master.BeginFrame();
                int canvas;
                if (pass.Slice.HasSource(engine.Project))
                    canvas = RenderCompositedShow(null, 0);
                else
                {
                    // Draw black even over an earlier slice and even with e.g. master Invert.
                    pass.Clear();
                    canvas = 2;
                    BindTarget(canvas, true, 1);
                    gl.Disable(EnableCap.Blend);
                }
                gl.BindFramebuffer(FramebufferTarget.Framebuffer, (uint)fb);
                PresentMapped(_targets[canvas].Texture, width, height);
            }
        }
        finally { _activePass = null; }
    }
}
