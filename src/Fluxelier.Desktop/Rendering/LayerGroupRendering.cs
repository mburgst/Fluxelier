using Fluxelier.Core;

namespace Fluxelier.Desktop.Rendering;

public sealed partial class MixerSurface
{
    // One saved backdrop per active depth. Siblings reuse it. Slots 0–6 and
    // the patch pool remain available to every child, including transitions.
    private const int GroupTargetOffset = PatchTargetOffset + NodePatch.MaximumTargets;
    private readonly (uint Fbo, uint Texture)[] _groupTargets = new (uint, uint)[LayerGroup.MaxDepth];
    private int _groupDepth, _groupTargetsUsed;
    internal int ResidentLayerGroupTargets => _groupTargets.Count(t => t.Texture != 0);

    private int RenderLayerBranch(Guid? bus, Guid? parent, int composition, ref bool needsBlack)
    {
        var project = engine.Project;
        var drawn = 0;
        foreach (var layer in project.Layers)
        {
            if (project.Show.CrossfadeEnabled && layer.GroupId != bus) continue;
            if (layer.LayerGroupId == parent)
            {
                composition = RenderShowLayer(layer, composition, ref needsBlack);
                continue;
            }

            // The first member anchors the group even when only a later member
            // is playing. A change of visibility cannot reorder the mix.
            if (project.BranchOf(layer, parent) is not { } child) continue;
            var bit = 1 << project.LayerGroups.IndexOf(child);
            if ((drawn & bit) != 0) continue;
            drawn |= bit;
            if (!HasVisibleMember(child, bus)) continue;

            var saved = SaveGroupBackdrop(composition, needsBlack);
            needsBlack = false;
            BindTarget(2, true, 0);
            var clear = false;
            int submix;
            _groupDepth++;
            try { submix = RenderLayerBranch(bus, child.Id, 2, ref clear); }
            finally { _groupDepth--; }
            composition = submix == 2 ? 3 : 2;
            BlendLayer(submix, saved, composition, child.Blend, child.Opacity, PicturePlacement.Full);
        }
        return composition;
    }

    private bool HasVisibleMember(LayerGroup group, Guid? bus)
    {
        var project = engine.Project;
        foreach (var layer in project.Layers)
            if ((!project.Show.CrossfadeEnabled || layer.GroupId == bus) && layer.ActiveClip is not null &&
                IncludesLayer(layer) && !project.Hides(layer) && _performance.ReadOpacity(layer) > 0 &&
                project.BranchOf(layer, group.ParentId) == group) return true;
        return false;
    }

    private int SaveGroupBackdrop(int composition, bool black)
    {
        var target = GroupTargetOffset + _groupDepth;
        if (_groupTargets[_groupDepth].Texture == 0)
        {
            var gl = _gl!;
            var pair = _groupTargets[_groupDepth] = (gl.GenFramebuffer(), gl.GenTexture());
            AttachColorStorage(pair, _width, _height, "Layer group framebuffer is incomplete.");
        }
        _groupTargetsUsed = Math.Max(_groupTargetsUsed, _groupDepth + 1);
        if (black) BindTarget(target, true, 1);
        else MixTargets(composition, composition, target, 0);
        return target;
    }

    private void ReleaseGroupTargets(int keep = 0)
    {
        for (var index = keep; index < _groupTargets.Length; index++)
        {
            if (_groupTargets[index].Texture == 0) continue;
            DeleteTarget(_groupTargets[index]);
            _groupTargets[index] = default;
        }
    }
}
