using System.Collections.Immutable;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

internal sealed class ClipKeyframesWindow : Window
{
    internal sealed record Target(Guid? EffectId,string? Key,string Label,double Default,bool Available = true)
    {
        public override string ToString() => Label;
    }

    internal sealed record Edit(Target Target,ClipKeyframeTrack? Track);
    private readonly TextBox[] _times = new TextBox[ClipKeyframeTrack.MaximumPoints];
    private readonly NumericUpDown[] _levels = new NumericUpDown[ClipKeyframeTrack.MaximumPoints];
    private readonly CheckBox _ease = new() { Content = "Ease between points", IsChecked = true, MinHeight = 40 };
    private readonly TextBlock _message = Ui.Help("");
    private readonly Button _save, _remove;
    private readonly ComboBox _targets;
    private readonly ClipDefinition _clip;

    internal ClipKeyframesWindow(ClipDefinition clip)
    {
        _clip = clip;
        var targets = new List<Target>();
        if (ClipPlayback.Supports(clip.Kind)) targets.Add(new(null,null,"Playback speed",ClipKeyframeTrack.SpeedLevel(clip.Playback.Speed)));
        foreach (var effect in clip.Effects)
        {
            var name = effect.Isf?.Name ?? EffectCatalog.Get(effect.Kind).Name;
            targets.Add(new(effect.Id,null,name+" · Strength",effect.Amount));
            targets.AddRange(EffectParameters.For(effect).Where(parameter => parameter.Type == EffectParameterType.Number)
                .Select(parameter => new Target(effect.Id,parameter.Key,name+" · "+parameter.Label,effect.Parameter(parameter.Key))));
        }
        foreach (var track in clip.Automation?.Tracks ?? [])
            if (!targets.Any(target => target.EffectId == track.EffectId && target.Key == track.ParameterKey))
                targets.Add(new(track.EffectId,track.ParameterKey,"Unavailable target · "+(track.ParameterKey ?? "strength"),0,false));
        _targets = new() { ItemsSource = targets, SelectedIndex = 0, MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(_targets,"Clip keyframe target");
        Title = "Clip keyframes · "+clip.Name;
        Width = 540; Height = 670; MinWidth = 460; MinHeight = 490;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var rows = Ui.Stack(Ui.Columns("*,*",Ui.Text("Source time"),Ui.Text("Value")));
        for (var index = 0; index < _times.Length; index++)
        {
            _times[index] = new() { MinHeight = 40, MaxLength = 16, PlaceholderText = "Optional" };
            _levels[index] = new() { MinHeight = 40, Maximum = 100, Increment = 1, FormatString = "0.##" };
            AutomationProperties.SetName(_times[index],$"Keyframe {index+1} source time");
            AutomationProperties.SetName(_levels[index],$"Keyframe {index+1} value");
            rows.Children.Add(Ui.Columns("*,*",_times[index],_levels[index]));
        }
        _save = Ui.Button("Save track",Save,"primary");
        _remove = Ui.Button("Remove track",() =>
        {
            if (_targets.SelectedItem is Target target) Close(new Edit(target,null));
        });
        var cancel = Ui.Button("Cancel",Close);
        cancel.IsCancel = true;
        var root = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 8, Margin = new Thickness(14) };
        Ui.Place(root,Ui.Stack(Ui.Field("Target",_targets),_ease,_message),0);
        Ui.Place(root,Ui.InspectorScroll(rows),0,1);
        Ui.Place(root,Ui.Columns("Auto,*,Auto",_remove,cancel,_save),0,2);
        Content = root;
        _targets.SelectionChanged += (_,_) => LoadTrack();
        LoadTrack();
    }

    private void LoadTrack()
    {
        if (_targets.SelectedItem is not Target target) { _save.IsEnabled = _remove.IsEnabled = false; return; }
        var track = _clip.Automation?.Tracks.FirstOrDefault(item => item.EffectId == target.EffectId && item.ParameterKey == target.Key);
        var speed = target.EffectId is null;
        _save.IsEnabled = target.Available;
        _remove.IsEnabled = track is not null;
        _ease.IsChecked = track?.Ease ?? true;
        _message.Text = speed ? "Enter absolute source times and speed multipliers from 0.25× to 4×. Set tempo uses the beat length." :
            "Enter two to eight timecodes and values from 0 to 100%.";
        for (var index = 0; index < _times.Length; index++)
        {
            var point = track is not null && index < track.Points.Length ? track.Points[index] : (ClipKeyframe?)null;
            var time = point?.Seconds ?? (index switch { 0 => _clip.Playback.InSeconds, 1 => _clip.Playback.OutSeconds, _ => null });
            _times[index].Text = time is { } seconds ? ClipTime.Format(seconds) : "";
            _levels[index].Minimum = speed ? (decimal)ClipPlayback.MinimumSpeed : 0;
            _levels[index].Maximum = speed ? (decimal)ClipPlayback.MaximumSpeed : 100;
            _levels[index].Increment = speed ? .05m : 1;
            var level = point?.Level ?? target.Default;
            _levels[index].Value = (decimal)(speed ? ClipKeyframeTrack.Speed(level) : level*100);
        }
    }

    private void Save()
    {
        if (_targets.SelectedItem is not Target { Available: true } target) return;
        var points = ImmutableArray.CreateBuilder<ClipKeyframe>();
        for (var index = 0; index < _times.Length; index++)
        {
            if (string.IsNullOrWhiteSpace(_times[index].Text)) continue;
            if (!ClipTime.TryParse(_times[index].Text,out var time) || _levels[index].Value is not { } value)
            {
                _message.Text = $"Enter a time and value at keyframe {index+1}.";
                return;
            }
            var level = target.EffectId is null ? ClipKeyframeTrack.SpeedLevel((double)value) : (double)value/100;
            points.Add(new(time,Math.Clamp(level,0,1)));
        }
        var track = new ClipKeyframeTrack(target.EffectId,target.Key,_ease.IsChecked == true,
            points.OrderBy(point => point.Seconds).ToImmutableArray());
        if (!track.AvailableOn(_clip))
        {
            _message.Text = "Use at least two distinct keyframe times.";
            return;
        }
        Close(new Edit(target,track));
    }
}

public sealed partial class MainWindow
{
    private bool _editingKeyframes;

    private async Task EditClipKeyframes()
    {
        if (_editingKeyframes || IsPresentationSet || !CanEdit() || SelectedClip is not { } clip || clip.Kind.IsLiveInput()) return;
        if (ClipPlayback.Supports(clip.Kind) && clip.Playback.OutSeconds is null)
        {
            SetStatus("Choose an explicit Out in Trim… before adding timed keyframes to this video or GIF.");
            return;
        }
        var project = _engine.Project;
        var layer = _selectedLayer;
        var expected = clip.Automation;
        var revision = _engine.PerformanceLockRevision;
        _editingKeyframes = true;
        try
        {
            var window = new ClipKeyframesWindow(clip);
            AttachBlackoutShortcut(window);
            if (await window.ShowToolDialog<ClipKeyframesWindow.Edit?>(this) is { } edit && ReferenceEquals(project,_engine.Project) && CanEdit(revision))
                SetStatus(_engine.SetClipKeyframes(layer,clip,expected,edit.Target.EffectId,edit.Target.Key,edit.Track)
                    ? "Clip keyframes updated · Undo available" : "The clip or target changed, or all eight tracks are in use.");
        }
        finally { _editingKeyframes = false; }
    }
}
