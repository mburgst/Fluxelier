using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using VideoMixer.Network;

namespace VideoMixer.Desktop;

internal sealed partial class NodesWindow
{
    private readonly DispatcherTimer _monitorTimer=new() { Interval=TimeSpan.FromMilliseconds(500) };
    private void StartMonitoring()
    {
        _monitorTimer.Tick+=(_,_)=> {
            foreach(var node in _nodes.ToArray()) { node.RefreshMonitorStatus(); _=node.PollPreview(); }
        };
        _monitorTimer.Start();
    }
    private sealed partial class NodeView
    {
        private readonly CheckBox _images=new() { Name="NodeMonitorImages",Content="Preview images",MinHeight=40 };
        private readonly ComboBox _monitorQuality=new() { Name="NodeMonitorQuality",ItemsSource=new[] { "160 × 90 · 1 fps","320 × 180 · 2 fps" },SelectedIndex=0,Width=170 };
        private readonly ComboBox _monitorOutput=new() { Name="NodeMonitorOutput",MinWidth=200,HorizontalAlignment=HorizontalAlignment.Stretch };
        private readonly Image _monitorImage=new() { Name="NodeMonitorImage",Stretch=Stretch.Uniform };
        private readonly TextBlock _monitorOverlay=Ui.Text("Preview off",12,StudioColors.Text,true);
        private readonly TextBlock _health=Ui.Help(""),_healthMetrics=Ui.Help(""),_imageStatus=Ui.Help("Images are off · local playback is unchanged"),_historyStatus=Ui.Help(""),_decoderStatus=Ui.Help("");
        private readonly Queue<(double Fps,double Cpu)> _healthHistory=[];
        private Bitmap? _monitorBitmap;
        private NodeMonitorClient? _monitorChannel;
        private bool _previewBusy,_removed,_outputCatalogSeen;
        private long _imageGeneration;
        private double _imageReceivedAt,_nextImageAt,_nextHealthAt;
        private Guid _imageLayout;
        private string _imageMessage="Preview off";
        private NodeRenderStatus[] _outputs=[];
        private sealed record MonitorOutputChoice(Guid Id,string Name) { public override string ToString()=>Name; }
        private Control BuildMonitoring()
        {
            _monitorOverlay.HorizontalAlignment=HorizontalAlignment.Center; _monitorOverlay.VerticalAlignment=VerticalAlignment.Center;
            var picture=new Grid { Width=240,Height=135,Background=Brushes.Black }; picture.Children.Add(_monitorImage); picture.Children.Add(_monitorOverlay);
            _images.IsCheckedChanged+=(_,_)=> { _imageGeneration++; ClearImage(); if(_images.IsChecked!=true) { StopPreview(); _imageMessage="Preview off"; } else { _imageMessage="Connecting preview…"; _nextImageAt=Client.ClockNowMs+100; } };
            _monitorOutput.SelectionChanged+=(_,_)=> { _imageGeneration++; ClearImage(); _healthHistory.Clear(); if(_images.IsChecked==true)_imageMessage="Waiting for selected output…"; };
            _monitorQuality.SelectionChanged+=(_,_)=> { _imageGeneration++; ClearImage(); };
            return Ui.Stack(Ui.Columns("*,Auto,Auto",_health,_images,_monitorQuality),_monitorOutput,
                Ui.Columns("240,*",picture,Ui.Stack(_healthMetrics,_imageStatus,_historyStatus)),
                new Expander { Header="Decoder status",Content=_decoderStatus,HorizontalAlignment=HorizontalAlignment.Stretch },
                Ui.Help("Preview uses a separate pinned connection. CPU callback time and decoded frames are diagnostics, not display latency. No automatic control reconnect."));
        }
        private void ClearImage()
        {
            _monitorImage.Source=null; _monitorBitmap?.Dispose(); _monitorBitmap=null; _imageReceivedAt=0;
        }
        private void StopPreview()
        {
            _monitorChannel?.Dispose(); _monitorChannel=null; ClearImage();
        }
        public void DisposeMonitoring() { _removed=true; _imageGeneration++; StopPreview(); }
        public void RefreshMonitorStatus()
        {
            var s=Client.State; var now=Client.ClockNowMs;
            _health.Text=NodeMonitoring.Health(s,Client.Connected,Client.StatusAgeMs);
            _health.Foreground=Ui.Brush(_health.Text.StartsWith("Connected") ? StudioColors.Live : StudioColors.Pending);
            var outputs=s.Health?.Outputs??[];
            if(!_outputs.Select(o=>(o.Id,o.Name)).SequenceEqual(outputs.Select(o=>(o.Id,o.Name)))) {
                var selected=(_monitorOutput.SelectedItem as MonitorOutputChoice)?.Id; var initial=!_outputCatalogSeen && selected is null;
                _outputCatalogSeen|=outputs.Length>0;
                _outputs=outputs; _monitorOutput.ItemsSource=outputs.Select(o=>new MonitorOutputChoice(o.Id,o.Name)).ToArray();
                _monitorOutput.SelectedIndex=selected is null && initial && outputs.Length==1 ? 0 : Array.FindIndex(outputs,o=>o.Id==selected);
            }
            if(_imageLayout!=s.Layout) { _imageLayout=s.Layout; _imageGeneration++; ClearImage(); _healthHistory.Clear(); }
            var allowed=Client.Connected && s.Monitor is { Version:1,Enabled:true };
            _images.IsEnabled=allowed; _monitorOutput.IsEnabled=_monitorQuality.IsEnabled=allowed;
            if(!allowed) {
                if(_images.IsChecked==true)_images.IsChecked=false;
                _imageMessage=!Client.Connected ? "Disconnected · no current image" : s.Monitor is not { Version:1 } ? "Preview needs a 0.38+ node" : "Enable preview images on the host";
            }
            var output=outputs.FirstOrDefault(o=>o.Id==(_monitorOutput.SelectedItem as MonitorOutputChoice)?.Id);
            if(_images.IsChecked==true && output is null)_imageMessage="Choose an open output";
            _healthMetrics.Text=$"Control status age {Client.StatusAgeMs/1000:0.0} s"+(Client.LastRequestMs is { } rtt ? $" · RTT {rtt:0.0} ms" : "")+
                (output is null ? "\nChoose an open output to inspect frames." : $"\n{output.Width} × {output.Height} · {output.Fps:0.0} FPS · frame age {output.FrameAgeMs/1000:0.0} s\nCPU callback median / p95: {output.CpuMedianMs:0.0} / {output.CpuP95Ms:0.0} ms · {output.EffectPasses} FX passes");
            if(now>=_nextHealthAt && Client.Connected && Client.StatusAgeMs<=3000 && output is not null) {
                _nextHealthAt=now+1000; _healthHistory.Enqueue((output.Fps,output.CpuP95Ms)); while(_healthHistory.Count>60)_healthHistory.Dequeue();
            }
            _historyStatus.Text=_healthHistory.Count==0 ? "" : $"Last {_healthHistory.Count} samples · FPS {_healthHistory.Min(h=>h.Fps):0}–{_healthHistory.Max(h=>h.Fps):0}\nPeak CPU p95 {_healthHistory.Max(h=>h.Cpu):0.0} ms";
            _decoderStatus.Text=s.Health is null ? "Extended decoder diagnostics unavailable on this node." : s.Health.Decoders.Length==0 ? "No native media decoder active." :
                string.Join("\n",s.Health.Decoders.Select(d=>$"{d.Layer} · {d.Clip} · {(d.Error is not null ? "ERROR: "+d.Error : d.Ended ? "ended" : d.Paused ? "paused" : "running")} · {d.Frames} frames · pipe wait {d.PipeWaitMs:0.0} ms"));
            var age=_imageReceivedAt>0 ? Math.Max(0,now-_imageReceivedAt) : double.MaxValue;
            var stale=age>3000 || !Client.Connected || Client.StatusAgeMs>3000;
            _monitorImage.Opacity=stale ? .3 : 1;
            _monitorOverlay.IsVisible=_monitorBitmap is null || stale;
            _monitorOverlay.Text=_monitorBitmap is not null && stale ? "STALE IMAGE" : _imageMessage;
            _imageStatus.Text=_monitorBitmap is null ? _imageMessage : $"Preview received {age/1000:0.0} s ago · {_monitorBitmap.PixelSize.Width} × {_monitorBitmap.PixelSize.Height}"+(stale ? " · stale" : "");
        }
        public async Task PollPreview()
        {
            if(_previewBusy || _removed || _window._closed || _images.IsChecked!=true || !Client.Connected || _window._tabs.SelectedIndex!=0 ||
                _window.WindowState==WindowState.Minimized || Client.ClockNowMs<_nextImageAt || _monitorOutput.SelectedItem is not MonitorOutputChoice output)return;
            _previewBusy=true; var generation=_imageGeneration; var quality=_monitorQuality.SelectedIndex;
            try {
                _monitorChannel??=await Client.OpenMonitorAsync(_window._stop.Token);
                if(_removed || generation!=_imageGeneration)return;
                var reply=await _monitorChannel.PollAsync(output.Id,quality==1 ? 320 : 160,quality==1 ? 180 : 90,_window._stop.Token);
                if(_removed || generation!=_imageGeneration || _images.IsChecked!=true)return;
                if(!reply.Accepted) { _imageMessage=reply.Error??"Preview unavailable"; ClearImage(); return; }
                var frame=reply.Frame!; var bitmap=MonitorBitmap(frame);
                var old=_monitorBitmap; _monitorBitmap=bitmap; _monitorImage.Source=bitmap; old?.Dispose(); _imageReceivedAt=Client.ClockNowMs;
                _imageMessage="";
            } catch(Exception) {
                if(!_removed && generation==_imageGeneration) { _images.IsChecked=false; _imageMessage="Preview disconnected · control remains independent · enable images to retry"; }
            } finally { _previewBusy=false; _nextImageAt=Client.ClockNowMs+(quality==1 ? 500 : 1000); if(_removed || _images.IsChecked!=true)StopPreview(); if(!_removed)RefreshMonitorStatus(); }
        }
        private static unsafe Bitmap MonitorBitmap(NodeMonitorFrame frame)
        {
            var rgba=new byte[frame.Width*frame.Height*4];
            for(var i=0;i<frame.Width*frame.Height;i++) { rgba[i*4]=frame.Rgb[i*3]; rgba[i*4+1]=frame.Rgb[i*3+1]; rgba[i*4+2]=frame.Rgb[i*3+2]; rgba[i*4+3]=255; }
            fixed(byte* data=rgba)return new Bitmap(PixelFormat.Rgba8888,AlphaFormat.Opaque,(IntPtr)data,new PixelSize(frame.Width,frame.Height),new Vector(96,96),frame.Width*4);
        }
    }
}
