using System.Text;
using VideoMixer.Core;
using VideoMixer.Media;
using Xunit;

namespace VideoMixer.Tests;

public sealed class ShaderTextureTests
{
    private const string Url = "https://www.shadertoy.com/view/Xx1234";
    private const string Code = "void mainImage(out vec4 c,in vec2 p){c=texture(iChannel0,p/iResolution.xy);}";
    private static ShaderTexture Texture(int channel = 0) => new(channel,2,1,[255,0,0,255,0,0,255,128],true,true,false,"original.bmp","Original fixture · MIT");
    private static Task Validate(ShaderAsset asset,CancellationToken token) { token.ThrowIfCancellationRequested(); asset.Validate(); return Task.CompletedTask; }
    [Fact]
    public void ExistingLocalShadersKeepBomAndUtf16Support()
    {
        using var files = new TestMediaFolder(); var source = "void mainImage(out vec4 c,in vec2 p){c=vec4(1.0);}";
        foreach (var encoding in new Encoding[] { new UTF8Encoding(true),Encoding.Unicode })
        {
            var path = Path.Combine(files.Root,Guid.NewGuid()+".frag"); File.WriteAllText(path,source,encoding);
            Assert.Equal(source,ShaderAsset.Load(path).Source);
        }
    }
    [Fact]
    public void BundleRoundtripPreservesPixelsSamplingAndAttribution()
    {
        var asset = new ShaderAsset(1,Code,[Texture()]); var restored = ShaderAsset.Parse(asset.Serialize());
        Assert.Equal(Code,restored.Source); Assert.Equal(asset.Textures[0].Pixels,restored.Textures[0].Pixels);
        Assert.True(restored.Textures[0].Nearest); Assert.True(restored.Textures[0].Repeat); Assert.False(restored.Textures[0].FlipY);
        Assert.Equal("Original fixture · MIT",restored.Textures[0].Attribution);
        Assert.Throws<InvalidDataException>(() => new ShaderAsset(1,Code,[]).Validate());
        Assert.Throws<InvalidDataException>(() => new ShaderAsset(1,Code,[Texture(1)]).Validate());
        Assert.Throws<InvalidDataException>(() => new ShaderAsset(1,Code,[Texture(),Texture()]).Validate());
    }
    [Theory]
    [InlineData(-1,2,1,8)] [InlineData(4,2,1,8)] [InlineData(0,0,1,0)] [InlineData(0,513,1,2052)] [InlineData(0,2,1,7)]
    public void InvalidTextureDimensionsAndChannelsFailBeforeGpu(int channel,int width,int height,int size) =>
        Assert.Throws<InvalidDataException>(() => new ShaderAsset(1,Code,[Texture() with { Channel=channel,Width=width,Height=height,Pixels=new byte[size] }]).Validate());
    [Fact]
    public void BundleRejectsUnknownVersionsDuplicatePropertiesAndOversizedFiles()
    {
        var text = Encoding.UTF8.GetString(new ShaderAsset(1,Code,[Texture()]).Serialize());
        Assert.Throws<InvalidDataException>(() => ShaderAsset.Parse(Encoding.UTF8.GetBytes(text.Replace("\"Version\":1","\"Version\":2"))));
        Assert.Throws<InvalidDataException>(() => ShaderAsset.Parse(Encoding.UTF8.GetBytes(text.Replace("\"Version\":1","\"Version\":1,\"Version\":1"))));
        Assert.Throws<InvalidDataException>(() => ShaderAsset.Parse(Encoding.UTF8.GetBytes(text.Replace("\"Version\":1","\"Version\":1,\"ExternalPath\":\"file.txt\""))));
        Assert.Throws<InvalidDataException>(() => ShaderAsset.Parse(new byte[ShaderAsset.MaximumBytes+1]));
    }
    [Fact]
    public void ChannelsAreOptInAndOnlyStaticTwoDimensionalInputsAreAccepted()
    {
        Assert.Throws<InvalidDataException>(() => ShaderSourceRules.Validate(Code));
        Assert.Equal(new[] { 0,3 },ShaderSourceRules.TextureChannels(Code+"\n// iChannel1\n#define OTHER iChannel3"));
        ShaderSourceRules.ValidateShadertoy(Code,true);
        Assert.Throws<NotSupportedException>(() => ShaderSourceRules.ValidateShadertoy(Code.Replace("iChannel0","iChannel4"),true));
        Assert.Throws<NotSupportedException>(() => ShaderSourceRules.ValidateShadertoy("uniform samplerCube cube;\n"+Code,true));
    }
    [Fact]
    public async Task ImageDecodeFitsWithoutUpscalingAndBundleWorksWithoutOriginalFile()
    {
        using var files = new TestMediaFolder(); var path = WriteBitmap(files.Root,1024,256);
        var input = new ShaderTextureInput(0,path,true,false,true,"Fixture image · MIT");
        var texture = await ShaderTextureDecoder.ReadAsync(input,default);
        Assert.Equal(512,texture.Width); Assert.Equal(128,texture.Height); Assert.Equal(texture.Width*texture.Height*4,texture.Pixels.Length);
        Assert.Equal(255,texture.Pixels[0]); Assert.Equal(0,texture.Pixels[1]); Assert.Equal(255,texture.Pixels[3]);
        var provider = new NoNetwork(); var importer = new ShadertoyImporter(provider,Path.Combine(files.Root,"cache"));
        var imported = await importer.ImportAsync(new(Url,SourceText:Code,Textures:[input],Name:"Portable fixture",Author:"VideoMixer",License:"MIT"),Validate);
        Assert.EndsWith(".vmshader",imported.Clip.Source); Assert.Equal(SourceKind.Shader,MediaImport.FromFile(imported.Clip.Source).Kind);
        var portable = MediaImport.FromFile(imported.Clip.Source);
        Assert.Equal("Portable fixture",portable.Name); Assert.Equal(Url,portable.OriginUrl); Assert.Equal(imported.Clip.Attribution,portable.Attribution);
        Assert.Equal("SHADERTOY",ClipPresentation.TypeLabel(portable));
        var details = await MediaProbe.ReadAsync(SourceKind.Shader,imported.Clip.Source,null); Assert.Contains("1 texture",details.Codec);
        File.Delete(path);
        var again = await importer.ImportAsync(new(Url),Validate); Assert.True(again.Reused); Assert.Equal(imported.Clip.Source,again.Clip.Source); Assert.Equal(0,provider.Calls);
        Assert.Equal(texture.Pixels,ShaderAsset.Load(again.Clip.Source).Textures[0].Pixels);
        var engine = new MixerEngine(); engine.InsertClips(engine.Project.Layers[0].Id,0,[imported.Clip]);
        var session = Path.Combine(files.Root,"test.mix.json"); await ProjectStorage.SaveAsync(session,engine.Project);
        var loaded = await ProjectStorage.LoadAsync(session,new MixerLimits()); Assert.Equal(imported.Clip.Source,loaded.Resources.Single(r => r.Kind == SourceKind.Shader).Source);
        engine.Undo(); Assert.True(File.Exists(imported.Clip.Source)); engine.Redo();
        Assert.Equal(imported.Clip.ResourceId,engine.Project.Layers[0].Clips[0]!.ResourceId);
    }
    [Fact]
    public async Task TextureSettingsCreateIndependentVersionsAndDamagedBundlesAreNotOverwritten()
    {
        using var files = new TestMediaFolder(); var path = WriteBitmap(files.Root,4,2); var provider = new NoNetwork();
        var importer = new ShadertoyImporter(provider,Path.Combine(files.Root,"cache"));
        var request = new ShadertoyImportOptions(Url,SourceText:Code,Textures:[new(0,path)]);
        var first = await importer.ImportAsync(request,Validate); var again = await importer.ImportAsync(request,Validate); Assert.True(again.Reused);
        var second = await importer.ImportAsync(request with { Textures=[new(0,path,Repeat:false)] },Validate);
        Assert.False(second.Reused); Assert.NotEqual(first.Clip.Source,second.Clip.Source);
        var bundle = ShaderAsset.Load(first.Clip.Source); Assert.Equal(4,bundle.Textures[0].Width); Assert.Equal(2,bundle.Textures[0].Height);
        Assert.True(bundle.Textures[0].Repeat); Assert.False(ShaderAsset.Load(second.Clip.Source).Textures[0].Repeat);
        await File.WriteAllTextAsync(second.Clip.Source,"broken cache");
        var fallback = await importer.ImportAsync(new(Url),Validate); Assert.Equal(first.Clip.Source,fallback.Clip.Source);
        Assert.Equal("broken cache",await File.ReadAllTextAsync(second.Clip.Source));
    }
    [Fact]
    public async Task MissingTexturesInvalidSourcesAndCancellationLeaveNoPublishedFiles()
    {
        using var files = new TestMediaFolder(); var cache = Path.Combine(files.Root,"cache"); var importer = new ShadertoyImporter(new NoNetwork(),cache);
        var path = WriteBitmap(files.Root,4,2); var input = new ShaderTextureInput(0,path);
        await Assert.ThrowsAsync<InvalidDataException>(() => importer.ImportAsync(new(Url,SourceText:Code,Textures:[input,input]),Validate));
        await Assert.ThrowsAsync<NotSupportedException>(() => importer.ImportAsync(new(Url,Textures:[input]),Validate));
        await Assert.ThrowsAsync<NotSupportedException>(() => importer.ImportAsync(new(Url,SourceText:"{}",Textures:[input]),Validate));
        await Assert.ThrowsAsync<InvalidDataException>(() => importer.ImportAsync(new(Url,SourceText:Code,Textures:[input with { Channel=1 }]),Validate));
        await Assert.ThrowsAsync<IOException>(() => importer.ImportAsync(new(Url,SourceText:Code,Textures:[input]),(_,_) => throw new IOException("Compiler failure")));
        using var cancel = new CancellationTokenSource(); cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => importer.ImportAsync(new(Url,SourceText:Code,Textures:[input]),Validate,cancel.Token));
        Assert.False(Directory.Exists(cache));
    }
    private sealed class NoNetwork : IShadertoySource
    {
        public int Calls;
        public Task<string> FetchAsync(ShadertoyLink link,string key,CancellationToken cancellation) { Calls++; throw new IOException("Unexpected network access"); }
    }
    private static string WriteBitmap(string directory,int width,int height)
    {
        var path = Path.Combine(directory,Guid.NewGuid()+".bmp"); var stride = (width*3+3)&~3;
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write((ushort)0x4d42); writer.Write(54+stride*height); writer.Write(0); writer.Write(54);
        writer.Write(40); writer.Write(width); writer.Write(height); writer.Write((ushort)1); writer.Write((ushort)24);
        writer.Write(0); writer.Write(stride*height); writer.Write(0); writer.Write(0); writer.Write(0); writer.Write(0);
        var row = new byte[stride]; for (var x = 0; x < width; x++) row[x*3+2] = 255;
        for (var y = 0; y < height; y++) writer.Write(row); return path;
    }
}
