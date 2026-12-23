using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using VideoMixer.Core;
using VideoMixer.Desktop.Rendering;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private OutputMappingWindow? _outputEditor;
    private readonly Dictionary<Guid,(Window Window,MixerSurface Surface)> _additionalOutputs=[];
    private readonly D3d11MediaSharing _outputMediaSharing = new(backgroundStaging: true);
    private MixerProject? _outputProject;
    private SetMode _outputMode;
    private bool _outputMappingEnabled;

    private bool OutputNeedsRenderTime(long now)
    {
        if (_outputWindow is { IsVisible: true, WindowState: not WindowState.Minimized } &&
            _outputSurface?.HasOutputPressure(now) == true) return true;
        foreach (var (window, surface) in _additionalOutputs.Values)
            if (window.IsVisible && window.WindowState != WindowState.Minimized && surface.HasOutputPressure(now)) return true;
        return false;
    }

    private MixerSurface CreateOutputSurface(Guid? profileId = null) => new(_engine, _media, _clock)
    {
        OutputProfileId = profileId,
        PlaylistFeedId = _engine.Find(_selectedLayer)?.Id,
        MediaSharing = _outputMediaSharing,
        PaceVjOutputHandoffs = true,
        ShareVjComposition = true,
        UseReadyVjHandoff = true,
        PreferDirectOutput = true,
        ShareIdenticalAvaloniaImages = true,
        PaceReadyOutputProduction = true
    };

    internal void OpenOutputMapping()
    {
        if (!CanEdit()) return;
        if(_outputEditor is null) {
            _outputEditor=new(_engine,_media,_clock,OutputDisplays,ShowProfileOutput,SetOutputPattern);
            _outputEditor.Closed+=(_,_)=>_outputEditor=null; _outputEditor.ShowTool(this);
        } else _outputEditor.Activate();
    }
    private void MaintainOutputWindows()
    {
        var mappingEnabled = _engine.Project.Outputs.Enabled;
        if (ReferenceEquals(_outputProject, _engine.Project) && _outputMode == _engine.Project.Mode)
        {
            if (mappingEnabled == _outputMappingEnabled) return;
            _outputMappingEnabled = mappingEnabled;
            _outputSurface?.RefreshOutputHandoff();
            foreach (var output in _additionalOutputs.Values) output.Surface.RefreshOutputHandoff();
            return;
        }
        _outputProject=_engine.Project;
        _outputMode=_engine.Project.Mode;
        _outputMappingEnabled = mappingEnabled;
        foreach(var output in _additionalOutputs.Values.ToArray())output.Window.Close();
        if(_outputSurface is { } primary)
        {
            primary.OutputProfileId=null;
            primary.PlaylistFeedId=_engine.Find(_selectedLayer)?.Id;
            primary.TestPattern=OutputTestPattern.Off;
            primary.RefreshOutputHandoff();
        }
    }
    private string ShowProfileOutput(Guid id,int display,bool fullscreen)
    {
        if(!_engine.Project.Outputs.Enabled)return "Apply with output mapping enabled before opening a profile.";
        var profile=_engine.Project.Outputs.Profiles.FirstOrDefault(p=>p.Id==id); if(profile is null)return "Profile no longer exists.";
        if(display<0 || display>=Screens.All.Count)return "Display is unavailable; refresh the list.";
        MaintainOutputWindows();
        Window window;
        if(_outputSurface?.OutputProfileId==id)window=_outputWindow!;
        else if(_additionalOutputs.TryGetValue(id,out var existing))window=existing.Window;
        else if(_outputWindow is null || _outputSurface?.OutputProfileId is null) {
            OpenOutput(); _outputSurface!.OutputProfileId=id; window=_outputWindow!;
        } else {
            if(_additionalOutputs.Count>=3)return "At most four local output windows. Close one before opening another.";
            var surface=CreateOutputSurface(id);
            window=new Window { Width=960,Height=Math.Clamp(960d*profile.Height/profile.Width,240,900),Background=Brushes.Black,Content=surface };
            _additionalOutputs[id]=(window,surface);
            AttachBlackoutShortcut(window);
            window.KeyDown+=(_,e)=> {
                if(e.Key==Key.F11) { window.WindowState=window.WindowState==WindowState.FullScreen ? WindowState.Normal : WindowState.FullScreen; e.Handled=true; }
                if(e.Key==Key.Escape) { window.WindowState=WindowState.Normal; e.Handled=true; }
            };
            window.Closed+=(_,_)=>_additionalOutputs.Remove(id); window.Show();
        }
        window.Title=$"Fluxelier · {profile.Name} · {profile.Width} × {profile.Height} · F11 / Esc";
        var screen=Screens.All[display]; window.WindowState=WindowState.Normal; window.Position=new PixelPoint(screen.WorkingArea.X+24,screen.WorkingArea.Y+24);
        if(fullscreen)window.WindowState=WindowState.FullScreen; window.Activate();
        return $"{profile.Name} on display {display+1} · actual display {screen.Bounds.Width} × {screen.Bounds.Height}. F11 / Esc changes fullscreen.";
    }
    private void SetOutputPattern(Guid id,OutputTestPattern pattern)
    {
        if(_outputSurface?.OutputProfileId==id)_outputSurface.TestPattern=pattern;
        if(_additionalOutputs.TryGetValue(id,out var output))output.Surface.TestPattern=pattern;
    }
    private void CloseMappedOutputs()
    {
        _outputEditor?.Close(); foreach(var output in _additionalOutputs.Values.ToArray())output.Window.Close();
    }
}
