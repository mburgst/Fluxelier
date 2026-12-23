using System.Diagnostics;
using System.Text.Json;
using VideoMixer.Media;

// Original mathematical visuals, MIT. No downloaded media, fonts or shader code.
var output = Path.GetFullPath(args.FirstOrDefault() ?? "samples/demos");
Directory.CreateDirectory(output);
var ffmpeg = FfmpegLocator.Find() ?? throw new FileNotFoundException("Run scripts/Install-Ffmpeg.ps1 first.");
var manifest = new List<DemoLibrary.DemoEntry>();

await Encode("neon-tunnel.mp4", "Neon tunnel", 0, 640, 360, 24, 96);
await Encode("liquid-ribbons.mp4", "Liquid ribbons", 1, 640, 360, 24, 96);
await Encode("prism-rotation.mp4", "Prism rotation", 2, 640, 360, 24, 96);
await Encode("pulse-dots.gif", "Pulse dots", 3, 320, 180, 12, 48);
await Encode("kinetic-tiles.gif", "Kinetic tiles", 4, 320, 180, 12, 48);
await Encode("gradient-atlas.png", "Gradient atlas", 1, 960, 540, 1, 1);
await Encode("transparent-orbits.png", "Transparent orbits", 5, 960, 540, 1, 1);
await Encode("color-checker.png", "Color checker", 4, 960, 540, 1, 1);
await Encode("prism-still.jpg", "Prism still", 2, 960, 540, 1, 1);
await Encode("woven-waves.mp4", "Woven waves", 6, 640, 360, 24, 96);
await Encode("radar-sweep.mp4", "Radar sweep", 7, 640, 360, 24, 96);
await Encode("diamond-bloom.gif", "Diamond bloom", 8, 320, 180, 12, 48);
await Encode("paper-cut.png", "Paper cut", 9, 960, 540, 1, 1);
await Encode("sunset-contours.jpg", "Sunset contours", 10, 960, 540, 1, 1);
await Encode("cyan-blueprint.bmp", "Cyan blueprint", 11, 960, 540, 1, 1);
await Encode("petal-glass.webp", "Petal glass", 12, 960, 540, 1, 1);

await Shader("circuit-pulse.frag", "Circuit pulse", """
void mainImage(out vec4 color, in vec2 fragCoord) {
    vec2 uv=fragCoord/iResolution.y*10.0;
    vec2 q=abs(fract(uv)-.5);
    float line=1.0-smoothstep(.015,.055,min(q.x,q.y));
    float pulse=.5+.5*sin(uv.x*.9+uv.y*.7-iTime*2.0);
    vec3 tint=mix(vec3(.04,.3,.8),vec3(.1,1.,.6),pulse);
    color=vec4(tint*(.03+line*pulse),1.0);
}
""");
await Shader("ribbon-warp.frag", "Ribbon warp", """
void mainImage(out vec4 color, in vec2 fragCoord) {
    vec2 p=(fragCoord*2.0-iResolution.xy)/iResolution.y;
    float wave=p.y+sin(p.x*2.5+iTime*.7)*.3;
    float bands=pow(.5+.5*cos(wave*16.0-iTime),5.0);
    vec3 rgb=.5+.5*cos(vec3(0,2,4)+p.x*2.0+iTime*.25);
    color=vec4(rgb*(.03+bands*.97),1.0);
}
""");
await Shader("orbit-lights.frag", "Orbit lights", """
void mainImage(out vec4 color, in vec2 fragCoord) {
    vec2 p=(fragCoord*2.0-iResolution.xy)/iResolution.y; vec3 rgb=vec3(0);
    for(int i=0;i<9;i++) {
        float k=float(i), a=k*6.2831853/9.0+iTime*.4;
        vec2 q=vec2(cos(a),sin(a))*(.5+.1*sin(iTime+k));
        rgb+=exp(-length(p-q)*23.0)*(.5+.5*cos(k+vec3(0,2,4)));
    }
    color=vec4(rgb,clamp(max(rgb.r,max(rgb.g,rgb.b)),0.0,1.0));
}
""");
await Shader("hex-pulse.frag", "Hex pulse", """
void mainImage(out vec4 color, in vec2 fragCoord) {
    vec2 p=(fragCoord*2.0-iResolution.xy)/iResolution.y*4.0;
    float row=floor(p.y/1.5); p.x+=mod(row,2.0)*.8660254;
    vec2 cell=vec2(mod(p.x+.8660254,1.7320508)-.8660254,mod(p.y+.75,1.5)-.75);
    float edge=max(abs(cell.x)*.8660254+abs(cell.y)*.5,abs(cell.y));
    float line=exp(-abs(edge-(.45+.12*sin(iTime*1.5+row)))*55.0);
    color=vec4(mix(vec3(.025,.02,.09),vec3(.75,.28,1.),line),1.);
}
""");
await Shader("star-rain.frag", "Star rain", """
void mainImage(out vec4 color, in vec2 fragCoord) {
    vec2 p=fragCoord/iResolution.y; vec3 rgb=vec3(.01,.025,.07);
    for(int i=0;i<22;i++) {
        float k=float(i), x=fract(sin(k*12.17)*431.1)*iResolution.x/iResolution.y;
        float y=fract(k*.618-iTime*(.08+.01*mod(k,5.)));
        vec2 d=(p-vec2(x,y))*vec2(1.,.45);
        rgb+=exp(-length(d)*170.)*vec3(.5+.5*sin(k),.7,1.);
    }
    color=vec4(rgb,1.);
}
""");
await Shader("polar-fan.frag", "Polar fan", """
void mainImage(out vec4 color, in vec2 fragCoord) {
    vec2 p=(fragCoord*2.0-iResolution.xy)/iResolution.y;
    float a=atan(p.y,p.x), r=length(p), blades=pow(.5+.5*cos(a*12.+sin(r*5.-iTime)*2.),6.);
    vec3 rgb=mix(vec3(.01,.07,.09),vec3(.1,1.,.65),blades*exp(-r*.6));
    color=vec4(rgb,1.);
}
""");
await Shader("moire-field.frag", "Moire field", """
void mainImage(out vec4 color, in vec2 fragCoord) {
    vec2 p=(fragCoord*2.0-iResolution.xy)/iResolution.y;
    vec2 origin=vec2(sin(iTime*.3),cos(iTime*.4))*.25;
    float a=.5+.5*sin(length(p-origin)*55.);
    float b=.5+.5*sin(length(p+origin)*57.);
    color=vec4(mix(vec3(.04,.025,.07),vec3(1.,.55,.18),a*b),1.);
}
""");
await Shader("glass-cells.frag", "Glass cells", """
void mainImage(out vec4 color, in vec2 fragCoord) {
    vec2 p=fragCoord/iResolution.y*7., cell=floor(p), q=fract(p)-.5;
    float radius=.25+.08*sin(iTime+cell.x*.8+cell.y);
    float ring=exp(-abs(length(q)-radius)*65.);
    vec3 tint=.5+.5*cos(vec3(0.,2.,4.)+cell.x*.5+cell.y*.7+iTime*.2);
    color=vec4(tint,ring*.85);
}
""");
await File.WriteAllTextAsync(Path.Combine(output,"manifest.json"), JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
await File.WriteAllTextAsync(Path.Combine(output,"README.md"), """
# Original VideoMixer demo media

All 24 files were created for VideoMixer from original mathematical patterns and GLSL code. No downloaded media, stock images, third-party shaders or fonts are included. Code and generated visuals: MIT; see LICENSE.txt.

The starter set places each of these files once: Motion, Stills and Shaders occupy separate rows beside the eight unique built-in generators. Only the first generator starts playing. No tools or network connection are needed to construct the layout; decoding media needs the separately installed FFmpeg.

Use **Add missing demo media here** in the Clip inspector to insert only sources not already placed anywhere in the matrix. A repeated click adds nothing. Missing sources insert rightward in the selected layer, atomically, without starting playback or spilling into another layer. Ordinary file drops, library placement and Copy/Paste still allow deliberate reuse. Existing saved sessions are not deduplicated automatically.

- 5 MP4 videos: 640×360, 24 FPS, four-second loops, MPEG-4 Part 2; no audio.
- 3 animated GIFs: 320×180, 12 FPS, four-second loops.
- 4 PNG images: 960×540; transparent-orbits.png and paper-cut.png include alpha.
- 2 JPEG images, 1 BMP and 1 lossless WebP: 960×540; petal-glass.webp includes alpha.
- 8 local mainImage GLSL shaders, including transparent light and glass overlays.

Regenerate with `scripts/Generate-Demos.ps1`. The C# source is in `src/VideoMixer.DemoAssets/Program.cs`; FFmpeg is used only for encoding. This is an explicit development command; the application never downloads or generates media automatically at startup. Output bytes can vary between FFmpeg builds.
""");
Console.WriteLine($"Created {manifest.Count} original demos in {output}");

async Task Shader(string file, string name, string body)
{
    await File.WriteAllTextAsync(Path.Combine(output,file), "// Original VideoMixer demo · MIT. Uniforms: iTime, iResolution.\n"+body+"\n");
    manifest.Add(new(file,name));
}

async Task Encode(string file, string name, int kind, int width, int height, int fps, int count)
{
    Console.WriteLine($"Generating {file}…");
    var start = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardError = true };
    void Add(params string[] values) { foreach (var value in values) start.ArgumentList.Add(value); }
    Add("-hide_banner","-loglevel","error","-y","-f","rawvideo","-pix_fmt","rgba","-s",$"{width}x{height}","-r",fps.ToString(),"-i","pipe:0","-an","-threads","2");
    switch (Path.GetExtension(file))
    {
        case ".mp4": Add("-c:v","mpeg4","-q:v","4","-pix_fmt","yuv420p","-movflags","+faststart"); break;
        case ".gif": Add("-filter_complex_threads","1","-filter_complex","split[frames][colors];[colors]palettegen=stats_mode=diff[palette];[frames][palette]paletteuse=dither=bayer","-loop","0"); break;
        case ".webp": Add("-frames:v","1","-c:v","libwebp","-lossless","1"); break;
        default: Add("-frames:v","1","-update","1"); if (file.EndsWith(".jpg")) Add("-q:v","2"); break;
    }
    Add(Path.Combine(output,file));
    using var process = Process.Start(start) ?? throw new IOException("FFmpeg did not start.");
    var errors = process.StandardError.ReadToEndAsync();
    try
    {
        var pixels = new byte[width*height*4];
        for (var frame = 0; frame < count; frame++)
        {
            Render(pixels, width, height, kind, count == 1 ? .8 : frame/(double)fps);
            await process.StandardInput.BaseStream.WriteAsync(pixels);
        }
        process.StandardInput.Close();
        await process.WaitForExitAsync();
        if (process.ExitCode != 0) throw new IOException(await errors);
    }
    finally { if (!process.HasExited) process.Kill(entireProcessTree:true); }
    manifest.Add(new(file,name));
}

static void Render(byte[] pixels, int width, int height, int kind, double seconds)
{
    var phase=seconds*Math.Tau/4;
    Parallel.For(0,height,new ParallelOptions { MaxDegreeOfParallelism = 4 }, y => {
        var py=(2.0*y-height)/height;
        for(var x=0;x<width;x++)
        {
            var px=(2.0*x-width)/height;
            var radius=Math.Sqrt(px*px+py*py); var angle=Math.Atan2(py,px);
            double hue, brightness, alpha=1;
            switch(kind)
            {
                case 0:
                    hue=angle*1.8+phase;
                    brightness=.04+.96*Math.Pow(.5+.5*Math.Cos(12*radius-phase*3),8)*(.6+.4*Math.Cos(angle*6+phase)); break;
                case 1:
                    hue=px*1.5+Math.Sin(py*4-phase)+phase;
                    brightness=.12+.88*Math.Pow(.5+.5*Math.Cos(py*8+Math.Sin(px*3+phase)*2),3); break;
                case 2:
                    hue=angle*3+phase;
                    brightness=.1+.9*Math.Pow(.5+.5*Math.Cos(angle*8-radius*6+phase*2),2); break;
                case 3:
                    var dx=px*4-Math.Floor(px*4)-.5; var dy=py*4-Math.Floor(py*4)-.5;
                    hue=Math.Floor(px*4)*.7+Math.Floor(py*4)+phase;
                    var size=.2+.12*Math.Sin(phase+Math.Floor(px*4)+Math.Floor(py*4));
                    brightness=Math.Sqrt(dx*dx+dy*dy)<size ? 1 : .02; break;
                case 4:
                    var check=((int)Math.Floor(px*5+Math.Sin(phase))+(int)Math.Floor(py*5))%2;
                    hue=px*2+py+phase; brightness=check==0 ? .95 : .08; break;
                case 5:
                    hue=angle+phase; brightness=1;
                    alpha=Math.Clamp(Math.Exp(-Math.Pow((radius-.55)*13,2))+.6*Math.Exp(-radius*8),0,1); break;
                case 6:
                    var weave=Math.Pow(.5+.5*Math.Sin(px*16+Math.Sin(py*5+phase)*2),5);
                    var weft=Math.Pow(.5+.5*Math.Cos(py*15+Math.Cos(px*4-phase)*2),5);
                    hue=.5+px*.7+phase; brightness=.035+.8*Math.Max(weave,weft); break;
                case 7:
                    var sweep=Math.Pow(.5+.5*Math.Cos(angle-phase),32)*Math.Exp(-radius*.7);
                    var rings=Math.Pow(.5+.5*Math.Cos(radius*32),24)*.15;
                    hue=4.4; brightness=.015+.9*sweep+rings; break;
                case 8:
                    var diamond=Math.Abs(px)+Math.Abs(py);
                    hue=diamond*3-phase; brightness=.03+.9*Math.Pow(.5+.5*Math.Cos(diamond*17-phase*2),12); break;
                case 9:
                    var petal=.58+.13*Math.Cos(angle*7);
                    alpha=Math.Clamp((petal-radius)*70,0,1);
                    hue=Math.Floor(radius*15)*.6+1; brightness=.8+.15*Math.Cos(angle*3); break;
                case 10:
                    var ridge=py+.13*Math.Sin(px*3)+.08*Math.Sin(px*7);
                    hue=.2+ridge*.85; brightness=.14+.8*(.5+.5*Math.Cos(Math.Floor(ridge*12)*.7)); break;
                case 11:
                    var gx=Math.Abs(px*7-Math.Round(px*7)); var gy=Math.Abs(py*7-Math.Round(py*7));
                    var grid=Math.Min(gx,gy)<.025 ? .25 : .025;
                    hue=2.7; brightness=Math.Max(grid,Math.Abs(radius-.65)<.008 || Math.Abs(px)<.006 || Math.Abs(py)<.006 ? .95 : .015); break;
                default:
                    var flower=.53+.23*Math.Cos(angle*6);
                    alpha=Math.Clamp(Math.Exp(-Math.Pow((radius-flower)*24,2))*.9,0,1);
                    hue=angle*2+2.8; brightness=.95; break;
            }
            var at=(y*width+x)*4;
            pixels[at]=(byte)Math.Clamp(255*brightness*(.5+.5*Math.Cos(hue)),0,255);
            pixels[at+1]=(byte)Math.Clamp(255*brightness*(.5+.5*Math.Cos(hue+2.1)),0,255);
            pixels[at+2]=(byte)Math.Clamp(255*brightness*(.5+.5*Math.Cos(hue+4.2)),0,255);
            pixels[at+3]=(byte)(alpha*255);
        }
    });
}
