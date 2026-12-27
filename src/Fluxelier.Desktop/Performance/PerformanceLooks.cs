using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

internal sealed partial class PerformanceWindow
{
    private readonly HashSet<ControlTarget> _lookTargets=[];
    private readonly StackPanel _lookChecks=new() { Spacing=2 };
    private readonly TextBox _lookSearch=new() { PlaceholderText="Filter capture targets…" },_lookName=new() { PlaceholderText="Look name",MaxLength=64 };
    private readonly TextBlock _lookCount=Ui.Help("Choose the values this look should remember.");
    internal ListBox LookList { get; }=new() { MinHeight=110,MaxHeight=180 };
    internal Button CaptureLookButton { get; private set; }=null!;
    internal Button RecallLookButton { get; private set; }=null!;
    private sealed record LookOption(Guid Id,string Name,int Count,int Missing) { public override string ToString()=>$"{Name} · {Count} values"+(Missing>0 ? $" · {Missing} missing" : ""); }
    private Control BuildLooks()
    {
        _configurationControls.AddRange([_lookName,_lookChecks]);
        _lookSearch.TextChanged+=(_,_)=>RefreshLookTargets();
        CaptureLookButton=ConfigurationAction("Capture selected values",()=> {
            var look=_engine.CaptureLook(_lookName.Text ?? "",_lookTargets);
            _status.Text=look is null ? "Choose 1–128 available targets and a name. Maximum 32 looks." : "Captured "+look.Name+" · effective values frozen · one Undo.";
            RefreshLooks(); if(look is not null)LookList.SelectedItem=LookList.Items.Cast<LookOption>().FirstOrDefault(l=>l.Id==look.Id);
        },"primary");
        RecallLookButton=Action("Recall selected",()=> {
            if(LookList.SelectedItem is LookOption look)_status.Text=_engine.RecallLook(look.Id)
                ? "Recalled "+look.Name+" · selected values only"+(_engine.PerformanceLocked ? "." : " · Undo available.")
                : "Look has missing targets, or recording is active. Nothing recalled.";
        },"primary");
        var remove=ConfigurationAction("Remove",()=> { if(LookList.SelectedItem is LookOption look)_engine.RemoveLook(look.Id); });
        LookList.MinHeight=90; LookList.MaxHeight=100;
        var root=new Grid { RowDefinitions=new("Auto,Auto,*,Auto,Auto"),RowSpacing=8,Margin=new Thickness(0,10,8,0) };
        Ui.Place(root,Ui.Stack(Ui.Text("Selective looks",19,bold:true),Ui.Help("Capture checked numeric values. Recall takes manual control of those targets; other faders and playback stay as they are."),LookList,Ui.Columns("*,Auto",RecallLookButton,remove)),0);
        Ui.Place(root,_lookSearch,0,1);
        Ui.Place(root,new ScrollViewer { Content=_lookChecks,HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,AllowAutoHide=false },0,2);
        Ui.Place(root,Ui.Columns("*,Auto",_lookCount,ConfigurationAction("Clear",()=> { _lookTargets.Clear(); RefreshLookTargets(); })),0,3);
        Ui.Place(root,Ui.Columns("*,Auto",_lookName,CaptureLookButton),0,4); return root;
    }
    private void RefreshLookTargets()
    {
        _lookChecks.Children.Clear(); var query=_lookSearch.Text ?? "";
        foreach(var (target,label) in _engine.PerformanceTargetsForUi(true).Where(t=>t.Label.Contains(query,StringComparison.OrdinalIgnoreCase)).Take(100)) {
            var check=new CheckBox { Content=Ui.Text(label,12),IsChecked=_lookTargets.Contains(target),MinHeight=40,HorizontalAlignment=HorizontalAlignment.Stretch };
            ToolTip.SetTip(check,label); check.IsCheckedChanged+=(_,_)=> {
                if(check.IsChecked==true) { if(_lookTargets.Count<128)_lookTargets.Add(target); else check.IsChecked=false; } else _lookTargets.Remove(target);
                RefreshLookCount();
            }; _lookChecks.Children.Add(check);
        }
        RefreshLookCount();
    }
    private void RefreshLookCount()=>_lookCount.Text=$"{_lookTargets.Count}/128 selected · first 100 matches shown\nSelection stays when filtering";
    private void RefreshLooks(bool projectChanged = false)
    {
        var selected=(LookList.SelectedItem as LookOption)?.Id;
        var options=_project.Performance.Looks.Select(l=>new LookOption(l.Id,l.Name,l.Values.Length,l.Values.Count(v=>!PerformanceTargets.Available(_project,v.Target,true)))).ToArray();
        LookList.ItemsSource=options; LookList.SelectedItem=options.FirstOrDefault(l=>l.Id==selected) ?? options.FirstOrDefault();
        RefreshLookMorphChoices(options, projectChanged);
    }
    private readonly ComboBox _gestureMacro=new(),_gestureLength=new() { ItemsSource=new[] { 4,8,16 },SelectedIndex=0 };
    private readonly TextBlock _gestureStatus=Ui.Help("Stopped");
    internal Button RecordGestureButton { get; private set; }=null!;
    internal Button PlayGestureButton { get; private set; }=null!;
    private Control BuildGesture()
    {
        _configurationControls.AddRange([_gestureMacro,_gestureLength]);
        RecordGestureButton=ConfigurationAction("Record from next bar",()=> {
            if(_gestureMacro.SelectedItem is MacroOption macro && _gestureLength.SelectedItem is int beats)
                _status.Text=_engine.StartGestureRecording(macro.Id,beats) ? "Armed · move the selected macro during the recording bar(s)." : "A recording is already active.";
        },"primary");
        PlayGestureButton=Action("Play from next bar",()=>_status.Text=_engine.PlayGesture() ? "Gesture playback armed." : "Record a loop first; finish or cancel any current recording.");
        return Ui.Stack(Ui.Text("Record a macro gesture",19,bold:true),Ui.Help("One macro, 4/8/16 beats, at most 512 samples. The curve is stored as one edit. Live knob movements keep their last manual value."),
            Ui.Field("MACRO",_gestureMacro),Ui.Field("LENGTH · BEATS",_gestureLength),RecordGestureButton,_gestureStatus,
            Ui.Columns("*,*",PlayGestureButton,Action("Stop / cancel",()=> { _engine.StopGesture(); _status.Text="Gesture stopped; unfinished recording discarded."; })),
            ConfigurationAction("Remove saved gesture",()=>_engine.ClearGesture()),
            Ui.Help("Playback follows session BPM. Moving that macro by mouse, touch or captured MIDI stops its loop. Opening a session, Stop all and Undo of the recording never start playback automatically. Closing this panel does not stop an already playing loop."));
    }
    private void RefreshGestureMacros(MacroOption[] options)
    {
        var selected=(_gestureMacro.SelectedItem as MacroOption)?.Id; _gestureMacro.ItemsSource=options;
        _gestureMacro.SelectedItem=options.FirstOrDefault(m=>m.Id==selected) ?? options.FirstOrDefault(m=>m.Id==_project.Performance.Gesture?.MacroId) ?? options[0];
    }
    // UI smoke fixture uses the same explicit selection set as the checkboxes.
    internal void ChooseLookTargets(string name,params ControlTarget[] targets) { _lookTargets.Clear(); _lookTargets.UnionWith(targets); _lookName.Text=name; RefreshLookTargets(); }
}

public sealed partial class MainWindow
{
    private void RefreshPerformanceReadouts()
    {
        var frame=_engine.SamplePerformance(); var target=new ControlTarget(ControlAction.MasterOpacity);
        _masterReadout.Text=_engine.IsDriven(target) ? $"{_engine.Project.MasterOpacity:P0} → {frame.Read(target,_engine.Project.MasterOpacity):P0}" : _engine.Project.MasterOpacity.ToString("P0");
        ToolTip.SetTip(_masterReadout,"Manual base → effective · "+_engine.DriverStatus(target));
        foreach(var row in _rowViews.Values)row.RefreshDrivenOpacity(frame);
        RefreshMacroValues(frame);
    }
    private PerformanceWindow? _performanceWindow;
    private void OpenPerformance(ControlTarget? target=null,Guid? macro=null)
    {
        if(_performanceWindow is null) {
            _performanceWindow=new(_engine,Learn,ShowAudioTab); AttachBlackoutShortcut(_performanceWindow);
            _performanceWindow.Closed+=(_,_)=>_performanceWindow=null; _performanceWindow.ShowTool(this);
        } else _performanceWindow.Activate();
        if(target is not null)_performanceWindow.SelectTarget(target);
        if(macro is { } id)_performanceWindow.SelectMacro(id);
    }
}
