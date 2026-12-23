using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using VideoMixer.Core;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

internal sealed partial class ClipPlaybackWindow : Window
{
    private readonly bool _posterOnly;
    private readonly ClipPlayback _posterRange;
    private readonly double _tempoBpm;
    internal TextBox InPoint { get; } = new() { MinHeight=40 };
    internal TextBox OutPoint { get; } = new() { MinHeight=40 };
    internal CheckBox ToEnd { get; } = new() { Content="To end of file" };
    internal ComboBox Mode { get; } = new() { ItemsSource=new[] { "Loop","One-shot · hold last frame","One-shot · clear layer" },MinHeight=40,
        HorizontalAlignment=HorizontalAlignment.Stretch };
    internal NumericUpDown LoopFade { get; } = new() { Minimum=0,Maximum=5,Increment=.1m,FormatString="0.0",MinHeight=40,Value=0 };
    internal ComboBox Direction { get; } = new() { ItemsSource = new[] { "Forward", "Reverse", "Ping-pong" }, MinHeight = 40,
        HorizontalAlignment = HorizontalAlignment.Stretch };
    internal ComboBox Timing { get; } = new()
    {
        ItemsSource = new[] { "Manual speed", "Set tempo" }, MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch
    };
    internal NumericUpDown Speed { get; } = new()
    {
        Minimum = (decimal)ClipPlayback.MinimumSpeed, Maximum = (decimal)ClipPlayback.MaximumSpeed,
        Increment = .05m, FormatString = "0.##", MinHeight = 40
    };
    internal NumericUpDown LoopBeats { get; } = new()
    {
        Minimum = (decimal)ClipPlayback.MinimumLoopBeats, Maximum = (decimal)ClipPlayback.MaximumLoopBeats,
        Increment = 1, FormatString = "0.##", MinHeight = 40
    };
    private Control? _speedField, _beatsField;
    private readonly TextBlock _timingSummary = Ui.Help("");
    internal Button ApplyButton { get; }
    internal Button SetInButton { get; }
    internal Button SetOutButton { get; }
    internal TextBlock Message { get; } = Ui.Help("");
    internal Slider Playhead { get; } = new() { Minimum=0,Maximum=1,IsEnabled=false };
    internal TextBox PositionText { get; } = new() { MinHeight=40 };
    internal Image PreviewImage { get; } = new() { Height=180,Stretch=Stretch.Uniform };
    internal ThumbnailPixels? PreviewPixels { get; private set; }
    internal double? DisplayedSeconds { get; private set; }
    internal Task Cleanup { get; private set; } = Task.CompletedTask;
    internal TextBlock PreviewStatus { get; } = Ui.Help("Reading source information…");
    private readonly TextBlock _durationText=Ui.Help("Reading media duration…"), _rangeText=Ui.Text("",14,StudioColors.Accent,true);
    private readonly Grid _rangeStrip=new() { Height=12,ColumnDefinitions=new("*,*,*"),ClipToBounds=true };
    private readonly Grid _headStrip=new() { Height=18,ColumnDefinitions=new("*,2,*"),ClipToBounds=true };
    private readonly List<Control> _seekControls=[];
    private readonly CancellationTokenSource _stop=new();
    private readonly Func<CancellationToken,Task<MediaMetadata>> _inspect;
    private readonly ScrubPreview _preview;
    private Task _probe=Task.CompletedTask, _previewTask=Task.CompletedTask;
    private CancellationTokenSource? _previewStop;
    private Bitmap? _bitmap;
    private double? _duration, _frameRate;
    private bool _closed, _updating, _probeFinished;
    private int _previewRevision;

    public ClipPlaybackWindow(ClipDefinition clip,Func<CancellationToken,Task<MediaMetadata>>? inspect=null,
        Func<double,CancellationToken,Task<ThumbnailPixels>>? readFrame=null,ClipExcerptDraft? excerpts=null,bool posterOnly=false,
        double tempoBpm=120, Func<Task<string?>>? chooseMarkerFile=null)
    {
        _posterOnly=posterOnly; _posterRange=clip.Playback;
        _tempoBpm=tempoBpm;
        _excerpts=excerpts;
        _chooseMarkerFile = chooseMarkerFile ?? PickMarkerFile;
        var trimEditor = excerpts is null && !posterOnly;
        if (excerpts is not null) InitializeExcerptSource(clip);
        var snapshot=clip with { };
        _inspect=inspect ?? (token => MediaProbe.ReadAsync(snapshot.Kind,snapshot.Source,FfmpegLocator.FindProbe(),token));
        _preview=new(readFrame ?? ((seconds,token) => ThumbnailExtractor.ExtractFrameAsync(snapshot,
            FfmpegLocator.Find() ?? throw new FileNotFoundException("FFmpeg is unavailable. Enter In and Out manually."),seconds,token)));
        Title="Fluxelier · Clip playback"; Width=trimEditor ? 1040 : 740; Height=trimEditor ? 720 : 880; MinWidth=560; MinHeight=620;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        InPoint.Text=ClipTime.Format(clip.Playback.InSeconds);
        OutPoint.Text=clip.Playback.OutSeconds is { } end ? ClipTime.Format(end) : "";
        OutPoint.PlaceholderText="00:00:00.000";
        ToEnd.IsChecked=clip.Playback.OutSeconds is null; OutPoint.IsEnabled=ToEnd.IsChecked!=true;
        Mode.SelectedIndex=(int)clip.Playback.Mode;
        Direction.SelectedIndex=(int)clip.Playback.Direction;
        LoopFade.Value=(decimal)clip.Playback.LoopFadeSeconds;
        Timing.SelectedIndex=clip.Playback.LoopBeats is null ? 0 : 1;
        Speed.Value=(decimal)clip.Playback.Speed;
        LoopBeats.Value=(decimal)(clip.Playback.LoopBeats ?? ClipPlayback.DefaultLoopBeats);
        ApplyButton=Ui.Button(excerpts is null ? "Apply to clip" : "Insert excerpts",Apply,"primary"); ApplyButton.IsEnabled=false;
        if(posterOnly) { Title="Fluxelier · Clip poster"; Height=740; ApplyButton.Content="Use displayed frame"; }
        var cancel=Ui.Button("Cancel",() => Close()); cancel.IsCancel=true;
        AutomationProperties.SetName(InPoint,"In time, inclusive");
        AutomationProperties.SetName(OutPoint,"Out time, exclusive");
        AutomationProperties.SetName(PositionText,"Source position timecode");
        AutomationProperties.SetName(Mode,"Playback mode");
        AutomationProperties.SetName(Direction,"Playback direction");
        AutomationProperties.SetName(LoopFade,"Loop fade in seconds");
        AutomationProperties.SetName(Timing,"Clip timing");
        AutomationProperties.SetName(Speed,"Clip speed multiplier");
        AutomationProperties.SetName(LoopBeats,"Loop length in beats");
        AutomationProperties.SetLiveSetting(Message,AutomationLiveSetting.Polite);
        SetInButton=SeekButton("Set In here",() => InPoint.Text=ClipTime.Format(Playhead.Value));
        SetOutButton=SeekButton("Set Out here",() => { OutPoint.Text=ClipTime.Format(Playhead.Value); ToEnd.IsChecked=false; });
        var jump=SeekButton("Go",JumpToText);
        PositionText.KeyDown+=(_,e) => { if(e.Key==Key.Enter) { JumpToText(); e.Handled=true; } };
        Ui.ConfigureFader(Playhead,"Source preview position in seconds"); Playhead.SmallChange=.1; Playhead.LargeChange=1;
        Playhead.PropertyChanged+=(_,e) => { if(e.Property==Slider.ValueProperty && !_updating) Seek(Playhead.Value); };
        _seekControls.Add(PositionText);
        InPoint.TextChanged+=(_,_) => RefreshRange(); OutPoint.TextChanged+=(_,_) => RefreshRange();
        Mode.SelectionChanged+=(_,_) => RefreshTimingFields();
        Direction.SelectionChanged+=(_,_) => RefreshTimingFields();
        Timing.SelectionChanged+=(_,_) => RefreshTimingFields();
        Speed.ValueChanged+=(_,_)=>RefreshRange();
        LoopBeats.ValueChanged+=(_,_)=>RefreshRange();
        LoopFade.ValueChanged+=(_,_)=>RefreshRange();
        ToEnd.IsCheckedChanged+=(_,_) => {
            OutPoint.IsEnabled=ToEnd.IsChecked!=true;
            if(OutPoint.IsEnabled && string.IsNullOrWhiteSpace(OutPoint.Text) && _duration is { } length) OutPoint.Text=ClipTime.Format(length);
            RefreshRange();
        };
        var reset=Ui.Button("Use whole video",() => { InPoint.Text=ClipTime.Format(0); ToEnd.IsChecked=true; }); reset.MinHeight=44;
        _rangeStrip.Background=Ui.Brush(StudioColors.Raised); Ui.Place(_rangeStrip,new Border { Background=Ui.Brush(StudioColors.Accent) },1);
        Ui.Place(_headStrip,new Border { Background=Ui.Brush("#FFFFFF") },1);
        var strip=new Grid(); strip.Children.Add(_rangeStrip); strip.Children.Add(_headStrip);
        ToolTip.SetTip(strip,"Gold marks the selected range. White marks the preview position.");
        var navigation=Ui.Columns("Auto,Auto,*,Auto,Auto,Auto",SeekButton("−1 s",() => Seek(Playhead.Value-1)),SeekButton("−0.1 s",() => Seek(Playhead.Value-.1)),
            PositionText,jump,SeekButton("+0.1 s",() => Seek(Playhead.Value+.1)),SeekButton("+1 s",() => Seek(Playhead.Value+1)));
        var toIn=SeekButton("Go to In",() => { if(ClipTime.TryParse(InPoint.Text,out var value)) Seek(value); });
        var toOut=SeekButton("Before Out",() => { if(ReadRange(out var range) && (range.OutSeconds ?? _duration) is { } value) Seek(Math.Max(range.InSeconds,value-PreviewSeek.Step(_frameRate))); });
        var fields=Ui.Columns("*,*",Ui.Field("IN · inclusive",Ui.Columns("*,Auto",InPoint,toIn)),Ui.Field("OUT · exclusive",Ui.Columns("*,Auto",OutPoint,toOut)));
        var previewContent=Ui.Stack(PreviewImage,PreviewStatus,
            Ui.Columns("*,Auto",Ui.Text("SELECTED RANGE",10,StudioColors.Accent),Ui.Text("│ Preview position",10)),strip,Playhead,
            Ui.Field("SOURCE POSITION",navigation),Ui.Columns("*,*",SetInButton,SetOutButton));
        previewContent.Spacing=6;
        var rangeContent=Ui.Stack(Ui.Columns("*,Auto",ToEnd,reset),_rangeText);
        var title=Ui.Text(clip.Name,22,bold:true); ToolTip.SetTip(title,clip.Name);
        var previewCard=Ui.Card(previewContent,12);
        ScrollViewer editor;
        if (trimEditor)
        {
            PreviewStatus.MaxLines=2;
            PreviewStatus.TextTrimming=TextTrimming.CharacterEllipsis;
            PreviewStatus.Bind(ToolTip.TipProperty,PreviewStatus.GetObservable(TextBlock.TextProperty));
            ToolTip.SetTip(ApplyButton,"Apply to this placement and keep the current play or pause state. One Undo restores the previous settings.");
            editor=Ui.InspectorScroll(BuildTrimEditor(title,previewCard,fields,rangeContent));
        }
        else
        {
            StackPanel content;
            if (posterOnly)
            {
                previewContent.Children.Add(fields);
                SetInButton.IsVisible=SetOutButton.IsVisible=false;
                content=Ui.Stack(title,Ui.Help("Choose a source frame inside this clip's range. This changes only its tile image; live playback stays untouched."),
                    Ui.Help(clip.Playback.RangeLabel),_durationText,previewCard,
                    Ui.Button("Use automatic poster",() => Close(new ClipPosterChoice(null))));
            }
            else
            {
                previewContent.Children.Insert(2,fields);
                content=Ui.Stack(title,_durationText,previewCard,Ui.Card(rangeContent,12),
                    BuildPlaybackFields(),
                    Ui.Help("Choose a range and playback mode, then add the excerpt to the list."));
            }
            editor=new ScrollViewer { Content=content,AllowAutoHide=false,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled };
            SizeChanged+=(_,e) => PreviewImage.Height=Math.Clamp(e.NewSize.Height-490,130,180);
        }
        var root=new Grid { RowDefinitions=new("*,Auto"),RowSpacing=10,Margin=new Thickness(24) };
        Ui.Place(root,excerpts is null ? editor : BuildExcerptEditor(editor),0);
        Message.IsVisible=false;
        Message.PropertyChanged+=(_,e) => { if(e.Property==TextBlock.TextProperty) Message.IsVisible=!string.IsNullOrWhiteSpace(Message.Text); };
        Ui.Place(root,Ui.Stack(Message,Ui.DialogFooter(cancel,ApplyButton)),0,1); Content=root;
        SetSeekEnabled(false); RefreshTimingFields();
        Opened+=(_,_) => _probe=ReadDuration(posterOnly ? clip.PosterSeconds ?? clip.Playback.InSeconds : clip.Playback.InSeconds);
        Closed+=(_,_) => { _closed=true; _stop.Cancel(); _previewStop?.Cancel(); ClearPreview(); Cleanup=CleanUp(); };
    }

    private StackPanel BuildTrimEditor(TextBlock title, Border preview, Grid fields, Control rangeOptions)
    {
        var form = Ui.Card(Ui.Stack(Ui.Text("Trim & playback", 16, bold: true), fields, rangeOptions,
            BuildPlaybackFields()), 12);
        preview.VerticalAlignment = form.VerticalAlignment = VerticalAlignment.Top;
        fields.RowDefinitions = new RowDefinitions("Auto,Auto");
        fields.RowSpacing = 8;
        var area = new Grid { ColumnDefinitions = new ColumnDefinitions("*,348"), RowDefinitions = new RowDefinitions("Auto,Auto"),
            RowSpacing = 12, ColumnSpacing = 12 };
        Ui.Place(area, preview, 0);
        Ui.Place(area, form, 1);

        void Arrange(Size size)
        {
            var wide = size.Width >= 900;
            area.ColumnDefinitions[1].Width = new GridLength(wide ? 348 : 0);
            Grid.SetColumnSpan(preview, wide ? 1 : 2);
            Grid.SetColumn(form, wide ? 1 : 0);
            Grid.SetRow(form, wide ? 0 : 1);
            Grid.SetColumnSpan(form, wide ? 1 : 2);
            Grid.SetColumnSpan(fields.Children[0], wide ? 2 : 1);
            Grid.SetColumnSpan(fields.Children[1], wide ? 2 : 1);
            Grid.SetColumn(fields.Children[1], wide ? 0 : 1);
            Grid.SetRow(fields.Children[1], wide ? 1 : 0);
            PreviewImage.Height = wide ? Math.Clamp(size.Height * .32, 160, 288) : Math.Clamp(size.Height - 490, 130, 180);
        }

        Arrange(new Size(Width, Height));
        SizeChanged += (_, e) => Arrange(e.NewSize);
        return Ui.Stack(Ui.Columns("*,Auto", title, _durationText), area);
    }

    private bool UsesSetTempo => Mode.SelectedIndex == (int)ClipPlayMode.Loop && Direction.SelectedIndex == 0 && Timing.SelectedIndex == 1;

    private Control BuildPlaybackFields()
    {
        _speedField = Ui.Field("Speed ×", Speed);
        _beatsField = Ui.Field("Loop length · beats", LoopBeats);
        ToolTip.SetTip(LoopFade, "Use 0 for a cut or 0.1–5 source seconds, up to half the range.");
        ToolTip.SetTip(Timing, "Set tempo fits a VJ loop to the chosen number of beats.");
        var value = new Panel { Children = { _speedField, _beatsField } };
        var fields = Ui.Stack(Ui.Columns("*,112", Ui.Field("Playback mode", Mode), Ui.Field("Loop fade · s", LoopFade)),
            Ui.Columns("*,*", Ui.Field("Timing", Timing), value), Ui.Field("Direction", Direction), _timingSummary);
        fields.Spacing = 6;
        return fields;
    }

    private void RefreshTimingFields()
    {
        var loop = Mode.SelectedIndex == (int)ClipPlayMode.Loop;
        if (!loop && Direction.SelectedIndex == (int)ClipDirection.PingPong) Direction.SelectedIndex = (int)ClipDirection.Forward;
        var forwardLoop = loop && Direction.SelectedIndex == (int)ClipDirection.Forward;
        if (!forwardLoop && Timing.SelectedIndex == 1) Timing.SelectedIndex = 0;
        Timing.IsEnabled = forwardLoop;
        LoopFade.IsEnabled = forwardLoop && !UsesSetTempo;
        if (_speedField is not null) _speedField.IsVisible = !UsesSetTempo;
        if (_beatsField is not null) _beatsField.IsVisible = UsesSetTempo;
        RefreshRange();
    }

    private Button SeekButton(string label,Action action)
    {
        var button=Ui.Button(label,action); button.MinHeight=44; button.HorizontalAlignment=HorizontalAlignment.Stretch;
        _seekControls.Add(button); return button;
    }
    private void SetSeekEnabled(bool enabled)
    { Playhead.IsEnabled=enabled; foreach(var control in _seekControls) control.IsEnabled=enabled; }
    private async Task ReadDuration(double initial)
    {
        try
        {
            var metadata=await _inspect(_stop.Token); if(_closed) return;
            _duration=metadata.DurationSeconds is >0 and <=ClipPlayback.MaximumSeconds ? metadata.DurationSeconds : null;
            _frameRate=metadata.FrameRate;
            _durationText.Text=_duration is { } length ? "Source duration · "+ClipTime.Format(length)+" · "+metadata.Codec : "Source duration is unavailable.";
            if(_duration is { } duration) { Playhead.Maximum=duration; SetSeekEnabled(true); Seek(initial); }
            else PreviewStatus.Text="Timeline unavailable · enter In and Out manually.";
        }
        catch(OperationCanceledException) { }
        catch(Exception error) when (Expected(error))
        { if(!_closed) { _durationText.Text="Duration unavailable · range will be checked during playback."; PreviewStatus.Text=error.Message; } }
        finally { if(!_closed) { _probeFinished=true; RefreshRange(); } }
    }
    private static bool Expected(Exception error) => error is IOException or InvalidDataException or System.ComponentModel.Win32Exception
        or UnauthorizedAccessException or System.Text.Json.JsonException or TimeoutException or InvalidOperationException;
    internal void Seek(double seconds)
    {
        if(_closed || IsScanningScenes || _duration is not { } duration || !double.IsFinite(seconds)) return;
        var position=Math.Clamp(Math.Round(seconds,3),0,duration);
        _updating=true; Playhead.Value=position; PositionText.Text=ClipTime.Format(position); _updating=false;
        UpdateStrip();
        RefreshExcerpts();
        _previewStop?.Cancel(); var stop=CancellationTokenSource.CreateLinkedTokenSource(_stop.Token); _previewStop=stop;
        _previewTask=ReadPreview(PreviewSeek.Sample(position,duration,_frameRate),++_previewRevision,stop);
        RefreshRange();
    }
    private void JumpToText()
    {
        if(ClipTime.TryParse(PositionText.Text,out var value) && _duration is { } duration && value<=duration) Seek(value);
        else PreviewStatus.Text="Enter a source position between 0 and the source duration.";
    }
    private async Task ReadPreview(double seconds,int revision,CancellationTokenSource stop)
    {
        PreviewStatus.Text="Loading source image at "+ClipTime.Format(seconds)+"…"; PreviewImage.Opacity=.35;
        try
        {
            await Task.Delay(140,stop.Token);
            var pixels=await _preview.ReadAsync(seconds,stop.Token);
            if(_closed || stop.IsCancellationRequested || revision!=_previewRevision) return;
            var bitmap=ToBitmap(pixels); PreviewImage.Source=bitmap; _bitmap?.Dispose(); _bitmap=bitmap;
            PreviewPixels=pixels; DisplayedSeconds=Math.Round(seconds,3); PreviewImage.Opacity=1;
            PreviewStatus.Text="Source image · "+ClipTime.Format(DisplayedSeconds.Value)+" · no effects";
        }
        catch(OperationCanceledException) { }
        catch(Exception error) when (Expected(error))
        { if(!_closed && revision==_previewRevision) { ClearPreview(); PreviewStatus.Text="Preview unavailable · "+error.Message; } }
        finally { if(ReferenceEquals(_previewStop,stop)) _previewStop=null; stop.Dispose(); if(!_closed) RefreshRange(); }
    }
    private void ClearPreview()
    { PreviewImage.Source=null; _bitmap?.Dispose(); _bitmap=null; PreviewPixels=null; DisplayedSeconds=null; }
    private async Task CleanUp()
    {
        try { await Task.WhenAll(_probe,_previewTask,_sceneTask,_markerTask,_preview.DisposeAsync().AsTask()); }
        finally { _stop.Dispose(); }
    }
    private static unsafe Bitmap ToBitmap(ThumbnailPixels pixels)
    {
        fixed(byte* data=pixels.Rgba)
            return new Bitmap(PixelFormat.Rgba8888,pixels.Premultiplied ? AlphaFormat.Premul : AlphaFormat.Unpremul,
                (IntPtr)data,new PixelSize(pixels.Width,pixels.Height),new Vector(96,96),pixels.Width*4);
    }
    private bool ReadRange(out ClipPlayback playback)
    {
        playback=new();
        if(!ClipTime.TryParse(InPoint.Text,out var start)) { Message.Text="Enter a valid In time (seconds or hh:mm:ss.mmm)."; return false; }
        double? end=null;
        if(ToEnd.IsChecked!=true)
        {
            if(!ClipTime.TryParse(OutPoint.Text,out var parsed)) { Message.Text="Enter a valid Out time or choose To end of file."; return false; }
            end=parsed;
        }
        var direction = (ClipDirection)Direction.SelectedIndex;
        var fade=Mode.SelectedIndex == (int)ClipPlayMode.Loop && direction == ClipDirection.Forward && !UsesSetTempo ? (double)(LoopFade.Value ?? 0) : 0;
        var beats=UsesSetTempo ? (double?)LoopBeats.Value : null;
        if (UsesSetTempo && beats is null) { Message.Text="Enter the loop length in beats."; return false; }
        if (!UsesSetTempo && Speed.Value is null) { Message.Text="Enter a clip speed from 0.25× to 4×."; return false; }
        if ((fade > 0 || beats is not null || direction != ClipDirection.Forward) && end is null) end = _duration;
        if (beats is not null && end is null) { Message.Text="Set tempo needs a known source duration or an explicit Out point."; return false; }
        if (direction != ClipDirection.Forward && end is null) { Message.Text="Reverse and ping-pong need a known duration or explicit Out."; return false; }
        playback=new(start,end,(ClipPlayMode)Mode.SelectedIndex,fade,(double)(Speed.Value ?? 1),beats,direction);
        if(!playback.IsValid) { Message.Text="Out must be after In. A loop fade needs a known Out and 0.1–5 seconds, at most half the range."; return false; }
        if(_duration is { } length && (start>=length || end>length+.001))
        { Message.Text="The range must fit inside the source duration."; return false; }
        Message.Text=""; return true;
    }
    private void RefreshRange()
    {
        if(_posterOnly) {
            ApplyButton.IsEnabled=_previewStop is null && PreviewPixels is not null && DisplayedSeconds is { } seconds && ClipPoster.IsValid(SourceKind.Video,_posterRange,seconds);
            Message.Text=ApplyButton.IsEnabled ? "Applies to this placement only · Undo available" : "Wait for an image inside the selected In/Out range.";
            UpdateStrip(); return;
        }
        var valid=ReadRange(out var playback); ApplyButton.IsEnabled=_probeFinished && valid;
        _rangeText.Text=!valid ? "Check range" : (playback.OutSeconds ?? _duration) is { } end
            ? "Selection · "+ClipTime.Format(end-playback.InSeconds) : playback.RangeLabel;
        _timingSummary.Text = valid && playback.LoopBeats is { } beats
            ? $"{beats * 60 / _tempoBpm:0.##} s per loop · {playback.SpeedAtTempo(_tempoBpm):0.##}× at {_tempoBpm:0.#} BPM. Each repeat cuts to In."
            : UsesSetTempo ? "Set tempo uses the source duration or an explicit Out." : "Loop fade uses source seconds. Use 0 for a cut.";
        UpdateStrip();
        RefreshExcerpts();
    }
    private void UpdateStrip()
    {
        var valid=_duration is { } duration && duration>0 && ClipTime.TryParse(InPoint.Text,out _);
        double start=0,end=1;
        if(valid)
        {
            ClipTime.TryParse(InPoint.Text,out var value); start=Math.Clamp(value/_duration!.Value,0,1);
            if(ToEnd.IsChecked!=true) end=ClipTime.TryParse(OutPoint.Text,out value) ? Math.Clamp(value/_duration.Value,0,1) : start;
        }
        _rangeStrip.Opacity=valid && end>start ? 1 : .25;
        _rangeStrip.ColumnDefinitions[0].Width=new GridLength(start,GridUnitType.Star);
        _rangeStrip.ColumnDefinitions[1].Width=new GridLength(Math.Max(0,end-start),GridUnitType.Star);
        _rangeStrip.ColumnDefinitions[2].Width=new GridLength(1-Math.Max(start,end),GridUnitType.Star);
        var head=_duration is >0 ? Math.Clamp(Playhead.Value/_duration.Value,0,1) : 0;
        _headStrip.ColumnDefinitions[0].Width=new GridLength(head,GridUnitType.Star);
        _headStrip.ColumnDefinitions[2].Width=new GridLength(1-head,GridUnitType.Star);
    }
    private void Apply()
    {
        if(_posterOnly) { if(ApplyButton.IsEnabled && _previewStop is null && DisplayedSeconds is { } seconds && ClipPoster.IsValid(SourceKind.Video,_posterRange,seconds)) Close(new ClipPosterChoice(seconds)); return; }
        if(_excerpts is not null) { InsertExcerpts(); return; }
        if(_probeFinished && ReadRange(out var playback)) Close(playback);
    }
}

internal sealed record ClipPosterChoice(double? Seconds);

public sealed partial class MainWindow
{
    private Border _clipPlaybackCard=null!;
    private MenuItem _trimClipAction=null!;
    private readonly TextBlock _playbackSummary=Ui.Text("",12,StudioColors.Muted);
    private bool _editingClipPlayback;
    private async Task EditClipPoster(Window? owner = null)
    {
        if(_editingClipPlayback || !CanEdit() || SelectedClip is not { } clip || !ClipPlayback.Supports(clip.Kind)) return;
        _editingClipPlayback=true;
        ClipPlaybackWindow? window=null;
        try {
        var draft=new ClipPosterDraft(_engine,_engine.Find(_selectedLayer)!,clip);
        var source=new FileInfo(clip.Source); var length=source.Exists ? source.Length : -1; var modified=source.LastWriteTimeUtc;
        window=new ClipPlaybackWindow(clip,posterOnly:true);
            var choice=await window.ShowToolDialog<ClipPosterChoice?>(owner ?? this); if(choice is null) return;
            source.Refresh();
            if(!source.Exists || source.Length!=length || source.LastWriteTimeUtc!=modified || !draft.Apply(choice.Seconds))
                SetStatus("Clip, source, range or poster changed. Reopen Choose poster; nothing applied.");
            else SetStatus(choice.Seconds is { } seconds ? "Clip poster · "+ClipTime.Format(seconds)+" · Undo available" : "Automatic clip poster restored");
        }
        catch(Exception e) { ShowError(e); }
        finally { try { if(window is not null) await window.Cleanup; } finally { _editingClipPlayback=false; } }
    }
    private async Task EditClipPlayback(Window? owner = null)
    {
        if(_editingClipPlayback || !CanEdit() || SelectedClip is not { } clip || !ClipPlayback.Supports(clip.Kind)) return;
        var editRevision = _engine.PerformanceLockRevision;
        _editingClipPlayback=true;
        var layerId=_selectedLayer; var project=_engine.Project; var source=clip.Source; var initial=clip.Playback;
        var sourceVersion = ClipPlaybackWindow.ReadSourceVersion(source);
        var window=new ClipPlaybackWindow(clip,tempoBpm:project.TempoBpm);
        try
        {
            var result=await window.ShowToolDialog<ClipPlayback?>(owner ?? this);
            if(result is null || !CanEdit(editRevision)) return;
            if(!ReferenceEquals(project,_engine.Project) || !ReferenceEquals(_engine.Find(layerId)?.Clips.FirstOrDefault(c => c?.Id==clip.Id),clip)
                || clip.Source!=source || clip.Playback!=initial || ClipPlaybackWindow.ReadSourceVersion(source)!=sourceVersion)
            { SetStatus("Clip, source or range changed while editing; nothing was applied."); return; }
            SetStatus(_engine.SetClipPlayback(layerId,clip.Id,result) ? clip.Name+" · "+result.ModeLabel+" · "+result.RangeLabel : "Clip is no longer in this layer; nothing changed.");
        }
        finally { try { await window.Cleanup; } finally { _editingClipPlayback=false; } }
    }
}
