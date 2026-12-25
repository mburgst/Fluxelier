using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

internal sealed partial class PerformanceWindow : Window
{
    private readonly MixerEngine _engine;
    private readonly Action<ControlTarget> _learn;
    private MixerProject _project;
    private readonly DispatcherTimer _timer=new() { Interval=TimeSpan.FromMilliseconds(100) };
    private readonly Grid _macroGrid=new() { ColumnDefinitions=new("*,*"),RowDefinitions=new("Auto,Auto,Auto,Auto"),ColumnSpacing=10,RowSpacing=6 };
    private readonly List<Action<PerformanceFrame>> _macroRefresh=[];
    internal readonly List<Slider> MacroSliders=[];
    private readonly List<Action> _finishGestures=[];
    private readonly List<Action> _macroFinishGestures=[];
    private readonly List<Control> _configurationControls=[];
    private readonly List<Control> _macroConfigurationControls=[];
    private bool _refreshing,_pickerUpdating;
    internal TabControl Tabs { get; }=new();
    internal XyPad Pad { get; }=new();
    private readonly ComboBox _x=new(),_y=new();
    private readonly TextBlock _xyValues=Ui.Help("");
    private MixerEngine.ControlGesture? _xyGesture;
    private readonly TextBlock _status=Ui.Help("Bind targets to macros or choose an LFO. Manual values stay separate from driven values.");
    private readonly TextBlock _lockStatus=Ui.Text("Performance lock is on. Live controls are active.",12,StudioColors.Accent);
    private readonly TextBlock _midi=Ui.Help("");
    private sealed record MacroOption(Guid Id,string Name) { public override string ToString()=>Name; }
    internal sealed record TargetOption(ControlTarget Target,string Label) { public override string ToString()=>Label; }
    internal ComboBox TargetPicker { get; }=new() { HorizontalAlignment=HorizontalAlignment.Stretch,MaxDropDownHeight=320 };
    private readonly TextBox _targetSearch=new() { PlaceholderText="Search target, clip or effect…" };
    internal ComboBox DriverPicker { get; }=new();
    private readonly NumericUpDown _from=Number(0,1,0,.05m),_to=Number(0,1,1,.05m),_period=Number(.125m,128,4,.25m),_phase=Number(0,1,0,.05m);
    private readonly ComboBox _wave=new() { ItemsSource=Enum.GetValues<ModulationWave>(),SelectedIndex=0 },_clock=new() { ItemsSource=Enum.GetValues<ModulationClock>(),SelectedIndex=0 };
    private readonly CheckBox _lfoOn=new() { Content="LFO enabled",IsChecked=true,MinHeight=40 };
    private readonly TextBlock _targetReadout=Ui.Help("");
    internal Slider ManualSlider { get; }=new() { Minimum=0,Maximum=1 };
    internal Button ApplyDriverButton { get; }
    internal Button ResumeButton { get; }
    private MixerEngine.DriverDraft? _driverDraft;
    private Control? _lfoFields;
    private AudioAnalysisWindow? _audio;
    internal Expander BindingExpander { get; }=new() { Header="Assigned targets",HorizontalAlignment=HorizontalAlignment.Stretch };
    private readonly StackPanel _bindingRows=new() { Spacing=6 };
    private static NumericUpDown Number(decimal minimum,decimal maximum,decimal value,decimal increment)=>new() { Minimum=minimum,Maximum=maximum,Value=value,Increment=increment,FormatString="0.###",MinHeight=40,HorizontalAlignment=HorizontalAlignment.Stretch };
    private static Control Scroll(Control content)=>new ScrollViewer { Content=content,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Padding=new Thickness(0,10,8,0),AllowAutoHide=false };
    private static Button Action(string name,Action click,string? style=null) { var button=Ui.Button(name,click,style); button.MinHeight=40; return button; }
    private Button ConfigurationAction(string name,Action click,string? style=null)
    {
        var button=Action(name,()=> { if(!_engine.PerformanceLocked)click(); },style);
        _configurationControls.Add(button);
        return button;
    }
    public PerformanceWindow(MixerEngine engine,Action<ControlTarget> learn)
    {
        _engine=engine; _learn=learn; _project=engine.Project;
        Title="Fluxelier · Perform"; Width=1140; Height=850; MinWidth=960; MinHeight=600; WindowStartupLocation=WindowStartupLocation.CenterOwner;
        ApplyDriverButton=Action("Apply driver",ApplyDriver,"primary");
        ResumeButton=Action("Resume driver",()=> { if(TargetPicker.SelectedItem is TargetOption t) { _engine.ResumeDriver(t.Target); LoadDriver(); } });
        Tabs.ItemsSource=new[] { new TabItem { Header="XY",Content=Scroll(BuildXy()) },new TabItem { Header="Drivers",Content=Scroll(BuildDrivers()) },
            new TabItem { Header="Looks",Content=BuildLooks() },new TabItem { Header="Gesture",Content=Scroll(BuildGesture()) },
            new TabItem { Header="Morph",Content=Scroll(BuildLookMorph()) } };
        var root=new Grid { RowDefinitions=new("Auto,*,Auto"),RowSpacing=14,Margin=new Thickness(20) };
        Ui.Place(root,Ui.Columns("*,Auto,Auto",Ui.Stack(Ui.Text("Perform",26,bold:true),Ui.Help("Eight macros · fixed targets · one driver per parameter")),
            Action("Audio analysis…",OpenAudio),Action("Close",()=>Close())),0);
        var body=new Grid { ColumnDefinitions=new("*,440"),ColumnSpacing=18 };
        Ui.Place(body,new ScrollViewer { Content=_macroGrid,Padding=new Thickness(0,0,8,0),AllowAutoHide=false,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,BringIntoViewOnFocusChange=true },0);
        Ui.Place(body,Tabs,1); Ui.Place(root,body,0,1); Ui.Place(root,Ui.Stack(_lockStatus,_status,_midi),0,2); Content=root;
        BuildMacros(); RefreshOptions(); RefreshLooks(); _engine.Changed+=Changed;
        _engine.PerformanceLockChanged+=RefreshLock; RefreshLock();
        _timer.Tick+=(_,_)=>RefreshLive(); Opened+=(_,_)=> { _timer.Start(); RefreshLive(); };
        Closed+=(_,_)=> { _audio?.Close(); FinishGestures(); _timer.Stop(); _engine.Changed-=Changed; _engine.PerformanceLockChanged-=RefreshLock; };
    }

    private void OpenAudio()
    {
        if (_audio is { } current) { current.Activate(); return; }
        var window = new AudioAnalysisWindow(_engine);
        window.Closed += (_,_) => _audio = null;
        _audio = window;
        window.ShowTool(this);
    }
    private void RefreshLock()
    {
        var editable=!_engine.PerformanceLocked;
        _lockStatus.IsVisible=!editable;
        foreach(var control in _configurationControls.Concat(_macroConfigurationControls))control.IsEnabled=editable;
        LoadDriver();
        RefreshBindingRows();
        RefreshLive();
    }
    private void Changed(ChangeKind kind)
    {
        if (kind == ChangeKind.LookMorphValues) return;
        if(!ReferenceEquals(_project,_engine.Project)) {
            FinishGestures(); _project=_engine.Project; _lookTargets.Clear(); BuildMacros(); RefreshOptions(); LoadDriver(); RefreshLooks(projectChanged: true);
            _status.Text="Session changed · controls now belong to the new session.";
        } else if(kind is ChangeKind.Structure or ChangeKind.Effects)RefreshOptions();
        else if(kind==ChangeKind.Performance) { RefreshMacroOptions(); RefreshLooks(); }
        RefreshLive();
    }
    private void BuildMacros()
    {
        _macroGrid.Children.Clear(); _macroRefresh.Clear(); MacroSliders.Clear(); _macroFinishGestures.Clear(); _macroConfigurationControls.Clear();
        var project=_project;
        var editable=!_engine.PerformanceLocked;
        for(var i=0;i<project.Performance.Macros.Count;i++) {
            var macro=project.Performance.Macros[i]; var target=new ControlTarget(ControlAction.MacroValue,MacroId:macro.Id);
            var name=new TextBox { Text=macro.Name,MinHeight=34 }; var enabled=new CheckBox { IsChecked=macro.Enabled,MinHeight=34 };
            ToolTip.SetTip(enabled,"Enable this macro's target bindings");
            void Rename() { if(_engine.PerformanceLocked || !ReferenceEquals(project,_engine.Project))return; if(!_engine.ConfigureMacro(macro.Id,name.Text ?? "",macro.Enabled)) { name.Text=macro.Name; _status.Text="Use a macro name between 1 and 64 characters."; } }
            name.LostFocus+=(_,_)=>Rename(); name.KeyDown+=(_,e)=> { if(e.Key==Key.Enter) { Rename(); e.Handled=true; } };
            enabled.IsCheckedChanged+=(_,_)=> { if(!_refreshing && !_engine.PerformanceLocked && ReferenceEquals(project,_engine.Project))_engine.ConfigureMacro(macro.Id,macro.Name,enabled.IsChecked==true); };
            var slider=new Slider { Minimum=0,Maximum=1,Value=macro.Value }; MacroSliders.Add(slider); Ui.ConfigureFader(slider,"Macro "+(i+1));
            _macroFinishGestures.Add(WireGestureSlider(slider,()=>target));
            var value=Ui.Text("",11,StudioColors.Accent);
            var learn=Action("Learn",()=> { if(_engine.PerformanceLocked)return; _learn(target); _status.Text="MIDI learn · "+macro.Name+" · move a physical control."; });
            name.IsEnabled=enabled.IsEnabled=learn.IsEnabled=editable;
            _macroConfigurationControls.AddRange([name,enabled,learn]);
            var targets=Action("Targets",()=> { Tabs.SelectedIndex=1; DriverPicker.SelectedIndex=project.Performance.Macros.IndexOf(macro)+1; BindingExpander.IsExpanded=true; RefreshBindingRows(); });
            learn.HorizontalAlignment=targets.HorizontalAlignment=HorizontalAlignment.Stretch;
            var content=Ui.Stack(Ui.Columns("Auto,*,Auto",Ui.Text($"{i+1:00}",11,StudioColors.Accent,true),name,enabled),
                Ui.Columns("*,Auto",slider,value),Ui.Columns("*,*",learn,targets)); content.Spacing=3;
            var card=Ui.Card(content,6);
            Ui.Place(_macroGrid,card,i%2,i/2);
            _macroRefresh.Add(frame=> {
                if(!name.IsFocused)name.Text=macro.Name; enabled.IsChecked=macro.Enabled; slider.Value=macro.Value;
                var live=frame.Read(target,macro.Value); var missing=macro.Bindings.Count(b=>!_engine.IsBoundTargetAvailable(b.Target));
                value.Text=$"Base {macro.Value:P0} · live {live:P0}\n{macro.Bindings.Length} {(macro.Bindings.Length==1 ? "target" : "targets")}"+(missing>0 ? $" · {missing} missing" : "");
                ToolTip.SetTip(value,_engine.DriverStatus(target));
            });
        }
    }
    private Action WireGestureSlider(Slider slider,Func<ControlTarget?> target)
    {
        MixerEngine.ControlGesture? edit=null;
        void Start() { if(edit is null && target() is { } t)edit=_engine.BeginControlGesture([t]); }
        void Finish() { edit?.Commit(); edit=null; }
        slider.AddHandler(InputElement.PointerPressedEvent,(_,_)=>Start(),RoutingStrategies.Tunnel,handledEventsToo:true);
        slider.AddHandler(InputElement.PointerReleasedEvent,(_,_)=>Finish(),RoutingStrategies.Bubble,handledEventsToo:true);
        slider.PointerCaptureLost+=(_,_)=>Finish();
        slider.AddHandler(InputElement.KeyDownEvent,(_,_)=>Start(),RoutingStrategies.Tunnel,handledEventsToo:true);
        slider.AddHandler(InputElement.KeyUpEvent,(_,_)=>Finish(),RoutingStrategies.Bubble,handledEventsToo:true);
        slider.PropertyChanged+=(_,e)=> { if(_refreshing || e.Property!=Slider.ValueProperty || target() is not { } t)return;
            if(edit is not null)edit.Update(new LookValue(t,slider.Value)); else _engine.EditPerformanceValue(t,slider.Value); };
        return Finish;
    }
    private void FinishGestures() { foreach(var finish in _finishGestures.Concat(_macroFinishGestures).ToArray())finish(); _xyGesture?.Commit("XY gesture"); _xyGesture=null; }
    private Control BuildXy()
    {
        _configurationControls.AddRange([_x,_y]);
        _x.HorizontalAlignment=_y.HorizontalAlignment=HorizontalAlignment.Stretch;
        Pad.BeginGesture+=()=> { var p=_project.Performance; _xyGesture=_engine.BeginControlGesture([new(ControlAction.MacroValue,MacroId:p.XMacroId),new(ControlAction.MacroValue,MacroId:p.YMacroId)]); };
        Pad.Changed+=(x,y)=> { var p=_project.Performance; _xyGesture?.Update(new(new(ControlAction.MacroValue,MacroId:p.XMacroId),x),new(new(ControlAction.MacroValue,MacroId:p.YMacroId),y)); };
        Pad.EndGesture+=()=> { _xyGesture?.Commit("XY gesture"); _xyGesture=null; };
        return Ui.Stack(Ui.Text("Play two macros together",19,bold:true),Ui.Help("Drag or touch the pad. Arrow keys adjust; Shift makes larger steps. Each gesture is one Undo."),
            Ui.Columns("*,*",Ui.Field("X · left → right",_x),Ui.Field("Y · bottom → top",_y)),
            ConfigurationAction("Use this pair",()=> { FinishGestures(); if(_x.SelectedItem is MacroOption x && _y.SelectedItem is MacroOption y) _status.Text=_engine.SetXyMacros(x.Id,y.Id) ? "XY pair updated." : "Choose two different macros."; }),Pad,_xyValues,
            Ui.Help("Macro bindings stay attached to their original effect or layer, regardless of selection or clip bank. Missing targets are shown, never reassigned by name."));
    }
    private Control BuildDrivers()
    {
        _configurationControls.AddRange([_from,_to,_wave,_clock,_period,_phase,_lfoOn]);
        _targetSearch.TextChanged+=(_,_)=>RefreshOptions(); TargetPicker.SelectionChanged+=(_,_)=> { if(!_pickerUpdating) { FinishGestures(); LoadDriver(); } };
        DriverPicker.SelectionChanged+=(_,_)=> { if(_lfoFields is not null)_lfoFields.IsVisible=DriverPicker.SelectedIndex==9; RefreshBindingRows(); };
        Ui.ConfigureFader(ManualSlider,"Selected target manual base"); _finishGestures.Add(WireGestureSlider(ManualSlider,()=> (TargetPicker.SelectedItem as TargetOption)?.Target));
        _lfoFields=Ui.Stack(Ui.Columns("*,*",Ui.Field("Wave",_wave),Ui.Field("Clock",_clock)),Ui.Columns("*,*",Ui.Field("Cycle · beats or seconds",_period),Ui.Field("Phase · 0–1",_phase)),_lfoOn);
        BindingExpander.Content=_bindingRows;
        return Ui.Stack(Ui.Text("Parameter drivers",19,bold:true),_targetSearch,TargetPicker,_targetReadout,
            Ui.Field("Manual base · moving takes over",ManualSlider),ResumeButton,
            Ui.Field("DRIVER",DriverPicker),BindingExpander,Ui.Columns("*,*",Ui.Field("From · 0–1",_from),Ui.Field("To · 0–1",_to)),_lfoFields,
            ApplyDriverButton,ConfigurationAction("Remove selected driver",()=> { if(TargetPicker.SelectedItem is TargetOption t) { _engine.RemoveDriver(t.Target); LoadDriver(); } }),
            Ui.Help("Apply replaces this target's previous driver. Reverse From/To to invert. Choice switches, clip triggers and recursive macro targets are excluded."));
    }
    private void RefreshBindingRows()
    {
        _bindingRows.Children.Clear(); BindingExpander.IsVisible=DriverPicker.SelectedIndex is >=1 and <=8;
        if(!BindingExpander.IsVisible)return;
        var project=_project; var macro=project.Performance.Macros[DriverPicker.SelectedIndex-1]; BindingExpander.Header=$"Assigned targets · {macro.Bindings.Length}/16";
        foreach(var b in macro.Bindings) {
            var label=(_engine.IsBoundTargetAvailable(b.Target) ? "" : "Missing · ")+_engine.DescribeMidiTarget(b.Target)+$"\n{b.From:P0} → {b.To:P0}";
            var select=Action("",()=> { if(ReferenceEquals(project,_engine.Project))SelectTarget(b.Target); });
            select.Content=Ui.Help(label); select.HorizontalAlignment=HorizontalAlignment.Stretch; select.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            var remove=Action("×",()=> { if(!_engine.PerformanceLocked && ReferenceEquals(project,_engine.Project)) { _engine.RemoveDriver(b.Target); LoadDriver(); } });
            remove.IsEnabled=!_engine.PerformanceLocked;
            ToolTip.SetTip(remove,"Remove this target binding · Undo available");
            _bindingRows.Children.Add(Ui.Columns("*,Auto",select,remove));
        }
        if(macro.Bindings.IsEmpty)_bindingRows.Children.Add(Ui.Help("No targets yet. Select a parameter above and choose Apply driver."));
    }
    internal void SelectTarget(ControlTarget target)
    {
        _targetSearch.Text=""; RefreshOptions();
        var option=(TargetPicker.ItemsSource as IEnumerable<TargetOption>)?.FirstOrDefault(t=>t.Target==PerformanceTargets.Canonical(target));
        if(option is null) { option=new(PerformanceTargets.Canonical(target),_engine.DescribeMidiTarget(target)); TargetPicker.ItemsSource=new[] { option }; }
        TargetPicker.SelectedItem=option; Tabs.SelectedIndex=1; LoadDriver();
    }
    private void RefreshOptions()
    {
        var selected=(TargetPicker.SelectedItem as TargetOption)?.Target;
        var query=_targetSearch.Text ?? "";
        var options=_engine.PerformanceTargetsForUi().Where(t=>t.Label.Contains(query,StringComparison.OrdinalIgnoreCase)).Take(200).Select(t=>new TargetOption(t.Target,t.Label)).ToList();
        foreach(var t in _project.Performance.Macros.SelectMany(m=>m.Bindings.Select(b=>b.Target)).Concat(_project.Performance.Drivers.Select(d=>d.Target)).Distinct())
            if(!PerformanceTargets.Available(_project,t) && options.Count<220)options.Add(new(t,"Missing · "+_engine.DescribeMidiTarget(t)));
        _pickerUpdating=true; TargetPicker.ItemsSource=options; TargetPicker.SelectedItem=options.FirstOrDefault(o=>o.Target==selected) ?? options.FirstOrDefault(); _pickerUpdating=false;
        RefreshMacroOptions();
        if(_driverDraft is null || selected!=(TargetPicker.SelectedItem as TargetOption)?.Target)LoadDriver();
        RefreshLookTargets();
    }
    private void RefreshMacroOptions()
    {
        var p=_project.Performance; var selectedDriver=DriverPicker.SelectedIndex; var x=(_x.SelectedItem as MacroOption)?.Id; var y=(_y.SelectedItem as MacroOption)?.Id;
        var options=p.Macros.Select(m=>new MacroOption(m.Id,m.Name)).ToArray();
        _x.ItemsSource=options; _y.ItemsSource=options; _x.SelectedItem=options.FirstOrDefault(m=>m.Id==(x ?? p.XMacroId)) ?? options.Single(m=>m.Id==p.XMacroId); _y.SelectedItem=options.FirstOrDefault(m=>m.Id==(y ?? p.YMacroId)) ?? options.Single(m=>m.Id==p.YMacroId);
        DriverPicker.ItemsSource=new[] { "Manual · no driver" }.Concat(p.Macros.Select(m=>m.Name)).Append("LFO").ToArray(); DriverPicker.SelectedIndex=Math.Max(0,selectedDriver);
        RefreshGestureMacros(options);
        RefreshBindingRows();
    }
    private void LoadDriver()
    {
        _driverDraft=TargetPicker.SelectedItem is TargetOption target ? _engine.BeginDriverEdit(target.Target) : null;
        var draft=_driverDraft; var lfo=draft?.Lfo; var binding=draft?.Binding;
        DriverPicker.SelectedIndex=lfo is not null ? 9 : draft?.MacroId is { } id ? _project.Performance.Macros.FindIndex(m=>m.Id==id)+1 : 0;
        _from.Value=(decimal)(lfo?.From ?? binding?.From ?? 0); _to.Value=(decimal)(lfo?.To ?? binding?.To ?? 1);
        _wave.SelectedItem=lfo?.Wave ?? ModulationWave.Sine; _clock.SelectedItem=lfo?.Clock ?? ModulationClock.Beats;
        _period.Value=(decimal)(lfo?.Period ?? 4); _phase.Value=(decimal)(lfo?.Phase ?? 0); _lfoOn.IsChecked=lfo?.Enabled ?? true;
        ApplyDriverButton.IsEnabled=!_engine.PerformanceLocked && draft is not null;
    }
    private void ApplyDriver()
    {
        if(_engine.PerformanceLocked || _driverDraft is not { } draft || _from.Value is not { } from || _to.Value is not { } to || _period.Value is not { } period || _phase.Value is not { } phase)return;
        Guid? macro=DriverPicker.SelectedIndex is >=1 and <=8 ? _project.Performance.Macros[DriverPicker.SelectedIndex-1].Id : null;
        var lfo=DriverPicker.SelectedIndex==9 ? new ParameterDriver(draft.Target,(double)from,(double)to,(ModulationWave)_wave.SelectedItem!, (ModulationClock)_clock.SelectedItem!,(double)period,(double)phase,_lfoOn.IsChecked==true) : null;
        _status.Text=draft.Apply(macro,lfo,(double)from,(double)to) ? "Driver applied · one Undo · manual base preserved." : "Target or driver changed, or the target limit was reached. Reload the target before applying.";
        LoadDriver();
    }
    private void RefreshLive()
    {
        _refreshing=true;
        try {
            var frame=_engine.SamplePerformance(); foreach(var refresh in _macroRefresh)refresh(frame);
            var p=_project.Performance; var x=_engine.FindMacro(p.XMacroId)!; var y=_engine.FindMacro(p.YMacroId)!;
            var vx=frame.Read(new(ControlAction.MacroValue,MacroId:x.Id),x.Value); var vy=frame.Read(new(ControlAction.MacroValue,MacroId:y.Id),y.Value);
            Pad.SetValues(vx,vy); _xyValues.Text=$"X · {x.Name}: {vx:P0}     Y · {y.Name}: {vy:P0}";
            if(TargetPicker.SelectedItem is TargetOption t) {
                var value=PerformanceTargets.Read(_project,t.Target); ManualSlider.IsEnabled=value is not null; if(value is { } v)ManualSlider.Value=v;
                _targetReadout.Text=_engine.DriverStatus(t.Target)+(value is { } n ? $"\nBase {n:P0} · effective {frame.Read(t.Target,n):P0}" : " · remove this binding or undo the target removal.");
                ResumeButton.IsEnabled=_engine.IsManual(t.Target);
            }
            _gestureStatus.Text=_engine.GestureStatus;
            RefreshLookMorph();
            _midi.Text=_engine.LastMidiFeedback is { } feedback ? $"MIDI · {feedback.State} · {feedback.Message.Device} / {feedback.Message.Number} · "+(feedback.Target is { } mt ? _engine.DescribeMidiTarget(mt) : "unmapped") : "MIDI Learn uses the existing mapping and pickup settings.";
        } finally { _refreshing=false; }
    }
}
