using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Fluxelier.Network;

namespace Fluxelier.Desktop;

internal sealed partial class NodeCard
{
    private sealed record CueChoice(NodeCueInfo Cue)
    {
        public override string ToString() => $"{Cue.Name} · {(Cue.Layers == 1 ? "1 layer" : $"{Cue.Layers} layers")}{(Cue.Follows ? " · goes on by itself" : "")}";
    }

    private readonly ComboBox _cue = new() { Name = "NodeCueChoice", PlaceholderText = "Choose a cue", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _cueState = Ui.Help("");
    private NodeCueInfo[] _cues = [];

    internal Guid? CueId => (_cue.SelectedItem as CueChoice)?.Cue.Id;

    private Control BuildCue()
    {
        AutomationProperties.SetName(_cue, "Cue");
        _cue.SelectionChanged += (_, _) => _window.ShowGroup();
        return Ui.Stack(_cue, _cueState);
    }

    internal void ShowCue()
    {
        var cues = !IsPresentation && Client.State.Cues is { Version: 1 } offered ? offered.Catalog : [];
        if (!_cues.SequenceEqual(cues))
        {
            var selected = CueId;
            _cues = cues;
            var choices = cues.Select(cue => new CueChoice(cue)).ToArray();
            _cue.ItemsSource = choices;
            // A cue that is gone is never replaced by another one without asking.
            _cue.SelectedIndex = selected is null ? (choices.Length == 1 ? 0 : -1) : Array.FindIndex(choices, choice => choice.Cue.Id == selected);
        }
        _cue.IsEnabled = Client.Connected && cues.Length > 0 && _window.ChoosesCues;
        _cue.IsVisible = cues.Length > 0;
        var part = _window.CueGroup?.Participants.FirstOrDefault(node => ReferenceEquals(node.Client, Client));
        _cueState.Text = part is not null ? Describe(part)
            : IsPresentation ? "Playlists have no cues. Start its feed on the Play page."
            : Client.State.Cues is not { Version: 1 } ? "This node is too old for shared cues. Update it."
            : cues.Length == 0 ? "This set has no cues. Create them there in the Show window, or send a set that has some." : "";
        _cueState.IsVisible = !string.IsNullOrEmpty(_cueState.Text);
        _cueState.Foreground = Ui.Brush(part?.Result switch
        {
            NodeCueResult.Ready or NodeCueResult.Started or NodeCueResult.Armed or NodeCueResult.Scheduled => StudioColors.Live,
            NodeCueResult.Rejected or NodeCueResult.Unconfirmed or NodeCueResult.Missed => StudioColors.Danger,
            _ => StudioColors.Muted
        });
    }

    private static string Describe(NodeCueParticipant part)
    {
        var word = part.Result switch
        {
            NodeCueResult.Preparing => "Getting ready", NodeCueResult.Armed => "Ready", NodeCueResult.Rejected => "Not possible",
            NodeCueResult.Unconfirmed => "Not confirmed", NodeCueResult.Missed => "Too late", var result => result.ToString()
        };
        return part.Detail.StartsWith(word, StringComparison.OrdinalIgnoreCase) || part.Detail.Length == 0 ? $"{part.CueName}: {(part.Detail.Length == 0 ? word : part.Detail)}" : $"{part.CueName}: {word} · {part.Detail}";
    }
}
