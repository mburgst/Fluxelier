using Avalonia.Controls;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task<string?> RunShowCheckAction(ShowCheckAction action, Window owner)
    {
        if (_closing || _fileDialogOpen || _importing || _editingClipPlayback || _directGroupKind is not null)
            return "Finish the current operation before using this check result.";
        if (action.EditsSet && !CanEdit()) return MixerEngine.PerformanceLockMessage;

        var previousStatus = _status.Text;
        switch (action.Kind)
        {
            case ShowCheckActionKind.SystemInfo:
                await OpenSystemInfo(owner);
                break;
            case ShowCheckActionKind.RevealSlice:
                if (action.SliceId is not { } sliceId || !_engine.Project.Outputs.Profiles.Any(p => p.Slices.Any(s => s.Id == sliceId)))
                    return "This slice is no longer in the set. Run the check again.";
                OpenOutputMapping();
                if (_outputEditor?.RevealSlice(sliceId) != true) return "Finish the open mapping draft before visiting another slice.";
                break;
            case ShowCheckActionKind.RevealCue:
                if (action.CueId is not { } cueId || !_engine.Project.Show.Cues.Any(cue => cue.Id == cueId))
                    return "This cue is no longer in the set. Run the check again.";
                _engine.SelectCue(cueId);
                OpenShow();
                if (_showWindow is { } show) show.CueTabs.SelectedIndex = 0;
                break;
            case ShowCheckActionKind.RevealClip:
            case ShowCheckActionKind.TrimClip:
            case ShowCheckActionKind.ChoosePoster:
                if (action.LayerId is not { } layerId || action.ClipId is not { } clipId || _engine.Find(layerId) is not { } layer)
                    return "This clip is no longer in its layer. Run the check again.";
                var slot = layer.Clips.FindIndex(clip => clip?.Id == clipId);
                if (slot < 0) return "This clip is no longer in its layer. Run the check again.";
                if (action.Kind == ShowCheckActionKind.RevealClip)
                {
                    owner.WindowState = WindowState.Minimized;
                    Activate();
                }
                RevealMatrixClip(layer.Id, slot);
                if (action.Kind == ShowCheckActionKind.TrimClip) await EditClipPlayback(owner);
                if (action.Kind == ShowCheckActionKind.ChoosePoster) await EditClipPoster(owner);
                break;
            case ShowCheckActionKind.InspectResource:
            case ShowCheckActionKind.RelinkResource:
            case ShowCheckActionKind.PreviewLiveInput:
                var resource = _engine.Project.Resources.FirstOrDefault(resource => resource.Id == action.ResourceId);
                if (resource is null) return "This media resource is no longer in the set. Run the check again.";
                if (action.Kind == ShowCheckActionKind.InspectResource && resource.Kind.IsFileBacked())
                    await InspectResource(resource.Id, owner);
                else if (action.Kind == ShowCheckActionKind.RelinkResource && resource.Kind.IsFileBacked())
                    await RelinkResource(resource.Id, owner);
                else if (action.Kind == ShowCheckActionKind.PreviewLiveInput && resource.Kind == SourceKind.LiveCapture)
                    await PreviewLiveInput(owner, resource.Source, resource.Name);
                else
                    return "This media resource has changed. Run the check again.";
                break;
        }
        return _status.Text != previousStatus ? _status.Text : null;
    }
}
