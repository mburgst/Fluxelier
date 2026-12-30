using System.Diagnostics;
using Silk.NET.OpenGL;
using Fluxelier.Core;

namespace Fluxelier.Desktop.Rendering;

internal sealed record OutputMonitorPixels(int Width,int Height,long Frame,byte[] Rgb);
public sealed partial class MixerSurface
{
    internal Guid OutputInstanceId { get; }=Guid.NewGuid();
    private long _lastRenderedAt;
    internal double RenderFrameAgeMs=>_lastRenderedAt==0 ? 3000 : Stopwatch.GetElapsedTime(_lastRenderedAt).TotalMilliseconds;
    private sealed record MonitorCapture(MixerProject Project,OutputConfiguration Configuration,Guid? Profile,Guid? Feed,OutputTestPattern Pattern,
        int Width,int Height,CancellationToken Cancellation,TaskCompletionSource<OutputMonitorPixels> Completion);
    private MonitorCapture? _monitorCapture;
    private uint _monitorFbo,_monitorTexture;
    private int _monitorWidth,_monitorHeight;
    private long _monitorUsed;
    internal bool HasMonitorTargets=>_monitorFbo!=0;
    internal async Task<OutputMonitorPixels> CaptureOutputAsync(int width,int height,CancellationToken cancellation)
    {
        if(!((width==160 && height==90) || (width==320 && height==180)))throw new ArgumentOutOfRangeException(nameof(width));
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancellation); deadline.CancelAfter(TimeSpan.FromMilliseconds(750));
        var capture=new MonitorCapture(engine.Project,engine.Project.Outputs,OutputProfileId,ActivePlaylistFeed,TestPattern,width,height,deadline.Token,new(TaskCreationOptions.RunContinuationsAsynchronously));
        if(Interlocked.CompareExchange(ref _monitorCapture,capture,null) is not null)throw new InvalidOperationException("Output capture already pending.");
        try { RequestReadbackFrame(); return await capture.Completion.Task.WaitAsync(deadline.Token); }
        finally { Interlocked.CompareExchange(ref _monitorCapture,null,capture); }
    }
    private void FailMonitorCapture(string reason)=>Interlocked.Exchange(ref _monitorCapture,null)?.Completion.TrySetException(new IOException(reason));
    private unsafe void CaptureOutput(uint source,int fb,int fullWidth,int fullHeight)
    {
        var request=Interlocked.Exchange(ref _monitorCapture,null);
        if(request is null) { if(_monitorFbo!=0 && Stopwatch.GetElapsedTime(_monitorUsed).TotalSeconds>5)ReleaseMonitorTargets(); return; }
        if(request.Cancellation.IsCancellationRequested) { request.Completion.TrySetCanceled(); return; }
        if(!ReferenceEquals(request.Project,engine.Project) || !ReferenceEquals(request.Configuration,engine.Project.Outputs) ||
            request.Profile!=OutputProfileId || request.Feed!=ActivePlaylistFeed || request.Pattern!=TestPattern) {
            request.Completion.TrySetException(new IOException("Output identity changed; image discarded.")); return;
        }
        var gl=_gl!;
        try {
            if(_monitorFbo==0) { _monitorFbo=gl.GenFramebuffer(); _monitorTexture=gl.GenTexture(); }
            BindInput(_monitorTexture); SetTextureOptions();
            if(_monitorWidth!=request.Width || _monitorHeight!=request.Height) {
                gl.TexImage2D(TextureTarget.Texture2D,0,InternalFormat.Rgba8,(uint)request.Width,(uint)request.Height,0,PixelFormat.Rgba,PixelType.UnsignedByte,null);
                _monitorWidth=request.Width; _monitorHeight=request.Height;
            }
            gl.BindFramebuffer(FramebufferTarget.Framebuffer,_monitorFbo);
            gl.FramebufferTexture2D(FramebufferTarget.Framebuffer,FramebufferAttachment.ColorAttachment0,TextureTarget.Texture2D,_monitorTexture,0);
            if(gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer)!=GLEnum.FramebufferComplete)throw new IOException("Output monitor framebuffer unavailable.");
            gl.Viewport(0,0,(uint)request.Width,(uint)request.Height); gl.Disable(EnableCap.Blend);
            gl.ClearColor(0,0,0,1); gl.Clear(ClearBufferMask.ColorBufferBit);
            var scale=Math.Min(request.Width/(double)fullWidth,request.Height/(double)fullHeight);
            var areaW=Math.Max(1,(int)Math.Round(fullWidth*scale)); var areaH=Math.Max(1,(int)Math.Round(fullHeight*scale));
            var x=(request.Width-areaW)/2; var y=(request.Height-areaH)/2;
            if (SplitOutput)
            {
                // The reusable composition texture now contains only the last pass.
                // Sample the finished presentation once without advancing any effect twice.
                gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, (uint)fb);
                gl.BlitFramebuffer(0, 0, fullWidth, fullHeight, x, y, x + areaW, y + areaH,
                    ClearBufferMask.ColorBufferBit, BlitFramebufferFilter.Linear);
                gl.BindFramebuffer(FramebufferTarget.Framebuffer, _monitorFbo);
            }
            else if(_outputConfig.Enabled)PresentMapped(source,areaW,areaH,x,y);
            else {
                var w=Math.Max(1,Math.Min(areaW,(int)(areaH*16d/9))); var h=Math.Max(1,(int)(w*9d/16));
                PresentUnwarped(source,x+(areaW-w)/2,y+(areaH-h)/2,w,h,OutputMaster);
            }
            var rgba=new byte[request.Width*request.Height*4];
            fixed(byte* pixels=rgba)gl.ReadPixels(0,0,(uint)request.Width,(uint)request.Height,PixelFormat.Rgba,PixelType.UnsignedByte,pixels);
            var rgb=new byte[request.Width*request.Height*3];
            for(var row=0;row<request.Height;row++)for(var col=0;col<request.Width;col++) {
                var src=((request.Height-1-row)*request.Width+col)*4; var dst=(row*request.Width+col)*3;
                rgb[dst]=rgba[src]; rgb[dst+1]=rgba[src+1]; rgb[dst+2]=rgba[src+2];
            }
            _monitorUsed=Stopwatch.GetTimestamp();
            if(request.Cancellation.IsCancellationRequested)request.Completion.TrySetCanceled();
            else request.Completion.TrySetResult(new(request.Width,request.Height,OutputFrameCount+1,rgb));
        } catch(Exception error) { request.Completion.TrySetException(error); ReleaseMonitorTargets(); }
        finally { gl.BindFramebuffer(FramebufferTarget.Framebuffer,(uint)fb); gl.Viewport(0,0,(uint)fullWidth,(uint)fullHeight); }
    }
    private void ReleaseMonitorTargets()
    {
        if(_monitorFbo!=0)_gl!.DeleteFramebuffer(_monitorFbo);
        if(_monitorTexture!=0)_gl!.DeleteTexture(_monitorTexture);
        _monitorFbo=_monitorTexture=0; _monitorWidth=_monitorHeight=0;
    }
}
