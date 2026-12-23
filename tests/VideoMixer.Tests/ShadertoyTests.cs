using System.Net;
using System.Text;
using System.Text.Json;
using VideoMixer.Core;
using VideoMixer.Media;
using Xunit;

namespace VideoMixer.Tests;

public sealed class ShadertoyTests
{
    private const string Url = "https://www.shadertoy.com/view/Xx1234";
    private const string Image = "// Original fixture, MIT\nvoid mainImage(out vec4 c,in vec2 p){c=vec4(p/iResolution.xy,0.5+0.5*sin(iTime),1.0);}";
    private static Task Validate(ShaderAsset code,CancellationToken token) { token.ThrowIfCancellationRequested(); code.Validate(); return Task.CompletedTask; }
    private static string Json(string image = Image,string? common = null,object[]? inputs = null,string type = "image",string id = "Xx1234")
    {
        var passes = new List<object> { new { type,code=image,inputs=inputs ?? [] } };
        if (common is not null) passes.Add(new { type="common",code=common,inputs=Array.Empty<object>() });
        return JsonSerializer.Serialize(new { Shader = new { info = new { id,name="Original fixture",username="VideoMixer",license="MIT",description="Own test content" },renderpass=passes } });
    }
    [Theory]
    [InlineData(Url)]
    [InlineData("http://shadertoy.com/view/Xx1234?tracking=ignored#fragment")]
    [InlineData("https://www.shadertoy.com/embed/Xx1234?gui=true")]
    [InlineData(" https://shadertoy.com/view/Xx1234/ ")]
    public void LinksCanonicalizeWithoutKeepingQueryOrFragment(string input) => Assert.Equal(Url,ShadertoyLink.Parse(input).Url);

    [Theory]
    [InlineData("https://shadertoy.com.evil.test/view/Xx1234")]
    [InlineData("https://shadertoy.com@evil.test/view/Xx1234")]
    [InlineData("https://user@shadertoy.com/view/Xx1234")]
    [InlineData("https://shadertoy.com:999/view/Xx1234")]
    [InlineData("https://shadertoy.com/view/../Xx1234")]
    [InlineData("https://shadertoy.com/view/short")]
    [InlineData("https://shadertoy.com/api/v1/shaders/Xx1234")]
    [InlineData("file:///shadertoy.com/view/Xx1234")]
    public void ForeignHostsCredentialsAndNonShaderUrlsAreRejected(string input) => Assert.Throws<FormatException>(() => ShadertoyLink.Parse(input));

    [Fact]
    public void ApiDocumentKeepsIdentityAttributionAndCommonBeforeImage()
    {
        var doc = ShadertoyDocument.Parse(Json(common:"// Common authorship\nfloat gain(){return 0.5;}"),ShadertoyLink.Parse(Url));
        Assert.Equal("Original fixture",doc.Name); Assert.Equal("VideoMixer",doc.Author); Assert.Equal("MIT",doc.License);
        Assert.True(doc.Source.IndexOf("float gain",StringComparison.Ordinal) < doc.Source.IndexOf("void mainImage",StringComparison.Ordinal));
        Assert.Contains("Original fixture, MIT",doc.Source);
        Assert.Throws<InvalidDataException>(() => ShadertoyDocument.Parse(Json(id:"Ab1234"),ShadertoyLink.Parse(Url)));
        Assert.Throws<InvalidDataException>(() => ShadertoyDocument.Parse("{\"Shader\":{},\"Shader\":{}}",ShadertoyLink.Parse(Url)));
        Assert.Throws<InvalidDataException>(() => ShadertoyDocument.Parse("{\"Error\":\"not available\"}",ShadertoyLink.Parse(Url)));
    }
    [Theory]
    [InlineData("buffer")]
    [InlineData("sound")]
    [InlineData("cubemap")]
    [InlineData("unknown")]
    public void UnsupportedPassesAreRejectedAsWholeDocuments(string type) =>
        Assert.Throws<NotSupportedException>(() => ShadertoyDocument.Parse(Json(type:type),ShadertoyLink.Parse(Url)));

    [Fact]
    public void ChannelsExtraPassesInvalidFieldsAndUnsupportedUniformsAreNotSilentlyDiscarded()
    {
        Assert.Throws<NotSupportedException>(() => ShadertoyDocument.Parse(Json(inputs:[new { ctype="texture",channel=0,src="https://example.test/asset" }]),ShadertoyLink.Parse(Url)));
        using var json = JsonDocument.Parse(Json()); var shader = json.RootElement.GetProperty("Shader");
        var duplicate = JsonSerializer.Serialize(new { info=shader.GetProperty("info"),renderpass=new[] { shader.GetProperty("renderpass")[0],shader.GetProperty("renderpass")[0] } });
        Assert.Throws<NotSupportedException>(() => ShadertoyDocument.Parse(duplicate,ShadertoyLink.Parse(Url)));
        Assert.Throws<InvalidDataException>(() => ShadertoyDocument.Parse("{\"info\":1,\"renderpass\":[]}",ShadertoyLink.Parse(Url)));
        foreach (var code in new[] { "uniform float other;\n"+Image,"#include <file>\n"+Image,Image.Replace("sin(iTime)","iDate.x") })
            Assert.Throws<NotSupportedException>(() => ShaderSourceRules.ValidateShadertoy(code));
        Assert.Throws<InvalidDataException>(() => ShaderSourceRules.ValidateShadertoy(Image.Replace("sin(iTime)","texture(iChannel0,p).x")));
        Assert.Equal("// iChannel0 iDate uniform in a comment\n"+Image,ShaderSourceRules.ValidateShadertoy("// iChannel0 iDate uniform in a comment\n"+Image));
        Assert.Throws<InvalidDataException>(() => ShaderSourceRules.Validate(Image+"/*"+new string('界',50000)+"*/"));
    }
    [Fact]
    public async Task HttpProviderUsesOneFixedEndpointAndDoesNotExposeAppKeysInErrors()
    {
        var calls = 0;
        using var client = new HttpClient(new Handler((request,_) => {
            calls++; Assert.Equal("www.shadertoy.com",request.RequestUri!.Host); Assert.Equal("/api/v1/shaders/Xx1234",request.RequestUri.AbsolutePath);
            Assert.Equal("?key=private-test-key",request.RequestUri.Query);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Json()) });
        }));
        var provider = new ShadertoyApiSource(client);
        Assert.Contains("renderpass",await provider.FetchAsync(ShadertoyLink.Parse(Url),"private-test-key",default)); Assert.Equal(1,calls);
        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.FetchAsync(ShadertoyLink.Parse(Url),"bad key&other=value",default)); Assert.Equal(1,calls);
        using var failing = new HttpClient(new Handler((_,_) => throw new HttpRequestException("Request failed with private-test-key in URI")));
        var failure = await Assert.ThrowsAsync<IOException>(() => new ShadertoyApiSource(failing).FetchAsync(ShadertoyLink.Parse(Url),"private-test-key",default));
        Assert.DoesNotContain("private-test-key",failure.ToString()); Assert.Null(failure.InnerException);
        Assert.DoesNotContain("private-test-key",new ShadertoyImportOptions(Url,"private-test-key").ToString());
    }
    [Theory]
    [InlineData(302)]
    [InlineData(403)]
    [InlineData(404)]
    [InlineData(429)]
    public async Task ApiFailuresCannotBecomeShaderSource(int status)
    {
        using var client = new HttpClient(new Handler((_,_) => Task.FromResult(new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent("private-test-key") })));
        var failure = await Assert.ThrowsAsync<IOException>(() => new ShadertoyApiSource(client).FetchAsync(ShadertoyLink.Parse(Url),"private-test-key",default));
        Assert.DoesNotContain("private-test-key",failure.ToString());
    }
    [Fact]
    public async Task ApiBoundsUnknownLengthBodiesRejectsHtmlAndHonorsCancellation()
    {
        foreach (var data in new[] { "<html>not API JSON</html>","{"+new string(' ',ShadertoyApiSource.MaximumBytes) })
        {
            using var client = new HttpClient(new Handler((_,_) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new UnknownLengthContent(data) })));
            await Assert.ThrowsAsync<IOException>(() => new ShadertoyApiSource(client).FetchAsync(ShadertoyLink.Parse(Url),"key",default));
        }
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        using var waiting = new HttpClient(new Handler(async (_,token) => { await Task.Delay(Timeout.Infinite,token); return new HttpResponseMessage(); }));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ShadertoyApiSource(waiting).FetchAsync(ShadertoyLink.Parse(Url),"key",cancelled.Token));
    }
    [Fact]
    public async Task ImportPersistsSourceOriginAndLicenseReusesOfflineAndKeepsOldVersionsForUndo()
    {
        using var files = new TestMediaFolder(); var source = new FixtureSource(Json()); var cache = Path.Combine(files.Root,"cache");
        var importer = new ShadertoyImporter(source,cache); var validations = 0;
        Task Gpu(ShaderAsset text,CancellationToken token) { validations++; return Validate(text,token); }
        var first = await importer.ImportAsync(new(Url,"private-test-key"),Gpu);
        Assert.False(first.Reused); Assert.Equal("SHADERTOY",ClipPresentation.TypeLabel(first.Clip)); Assert.Contains("MIT",first.Clip.Attribution);
        Assert.Contains("Original fixture, MIT",await File.ReadAllTextAsync(first.Clip.Source)); Assert.Equal(Url,first.Clip.OriginUrl);
        var again = await importer.ImportAsync(new(Url),Gpu); Assert.True(again.Reused); Assert.Equal(first.Clip.Source,again.Clip.Source); Assert.Equal(1,source.Calls); Assert.Equal(2,validations);
        var refreshed = await importer.ImportAsync(new(Url,"private-test-key",Refresh:true),Gpu); Assert.True(refreshed.Reused); Assert.Equal(2,source.Calls);
        source.Json = Json(Image.Replace("sin(iTime)","cos(iTime)"));
        var updated = await importer.ImportAsync(new(Url,"private-test-key",Refresh:true),Gpu); Assert.False(updated.Reused); Assert.NotEqual(first.Clip.Source,updated.Clip.Source);
        Assert.Contains("sin(iTime)",await File.ReadAllTextAsync(first.Clip.Source));
        var latest = await importer.ImportAsync(new(Url),Gpu); Assert.Equal(updated.Clip.Source,latest.Clip.Source); Assert.Equal(3,source.Calls);
        var engine = new MixerEngine(); engine.InsertClips(engine.Project.Layers[0].Id,0,[updated.Clip]);
        var path = Path.Combine(files.Root,"shader.mix.json"); await ProjectStorage.SaveAsync(path,engine.Project);
        var loaded = await ProjectStorage.LoadAsync(path,engine.Limits); Assert.Equal(Url,Assert.Single(loaded.Resources).OriginUrl);
        engine.Undo(); Assert.True(File.Exists(updated.Clip.Source)); engine.Redo(); Assert.Equal("SHADERTOY",ClipPresentation.TypeLabel(engine.Project.Layers[0].Clips[0]!));
        foreach (var file in Directory.GetFiles(cache,"*",SearchOption.AllDirectories)) Assert.DoesNotContain("private-test-key",await File.ReadAllTextAsync(file));
    }
    [Fact]
    public async Task PastedSourcesNeedNoProviderAndDamagedCacheIsNeverOverwritten()
    {
        using var files = new TestMediaFolder(); var source = new FixtureSource(Json()); var cache = Path.Combine(files.Root,"cache"); var importer = new ShadertoyImporter(source,cache);
        const string common = "// Original fixture helpers\nfloat gain(){return 0.5;}";
        const string embed = "https://shadertoy.com/embed/Xx1234?gui=true";
        var link = ShadertoyLink.Parse(embed);
        Assert.False(await importer.HasLocalCopyAsync(link));
        var request = new ShadertoyImportOptions(Url,SourceText:Image,Name:"Manual source",Author:"Original author",License:"MIT",CommonSource:common);
        var first = await importer.ImportAsync(request,Validate); Assert.Equal(0,source.Calls); Assert.Contains("Original author",first.Clip.Attribution);
        Assert.Equal($"// Common pass\n{common}\n// Image pass\n{Image}\n",await File.ReadAllTextAsync(first.Clip.Source));
        Assert.True(await importer.HasLocalCopyAsync(link));
        var fromLink = await importer.ImportAsync(new(embed,ApiKey:"unused-test-key",LocalOnly:true),Validate);
        Assert.True(fromLink.Reused); Assert.Equal(first.Clip.Source,fromLink.Clip.Source);
        await Assert.ThrowsAsync<InvalidDataException>(() => importer.ImportAsync(new(Url,CommonSource:common),Validate));
        Assert.True((await importer.ImportAsync(request,Validate)).Reused);
        await File.WriteAllTextAsync(first.Clip.Source,"damaged");
        Assert.False(await importer.HasLocalCopyAsync(link));
        await Assert.ThrowsAsync<InvalidDataException>(() => importer.ImportAsync(new(Url,ApiKey:"unused-test-key",LocalOnly:true),Validate));
        Assert.Equal(0,source.Calls);
        var repaired = await importer.ImportAsync(request,Validate); Assert.NotEqual(first.Clip.Source,repaired.Clip.Source); Assert.Equal("damaged",await File.ReadAllTextAsync(first.Clip.Source));
        var json = await importer.ImportAsync(new(Url,SourceText:Json()),Validate); Assert.Equal("Original fixture",json.Clip.Name); Assert.Equal(0,source.Calls);
    }
    [Fact]
    public void ManualPassFieldsKeepCombinedSourceCompatibleAndRejectAmbiguousInput()
    {
        var link = ShadertoyLink.Parse(Url);
        const string common = "float gain(){return 0.5;}";
        var combined = common+"\n"+Image;
        var document = ShadertoyDocument.FromManualSource(link,combined);
        Assert.Equal(combined,document.Image); Assert.Empty(document.Common);
        Assert.Throws<InvalidDataException>(() => ShadertoyDocument.FromManualSource(link,Json(),common));
        Assert.Throws<InvalidDataException>(() => ShadertoyDocument.FromManualSource(link,common,Image));
        Assert.Throws<InvalidDataException>(() => ShadertoyDocument.FromManualSource(link,Image,Image));
    }
    [Fact]
    public async Task ValidationFailuresAndCancellationNeverPublishPartialShaders()
    {
        using var files = new TestMediaFolder(); var cache = Path.Combine(files.Root,"cache"); Directory.CreateDirectory(cache);
        var keep = Path.Combine(cache,"keep.txt"); File.WriteAllText(keep,"untouched");
        var importer = new ShadertoyImporter(new FixtureSource(Json()),cache); var request = new ShadertoyImportOptions(Url,SourceText:Image);
        await Assert.ThrowsAsync<InvalidDataException>(() => importer.ImportAsync(request,(_,_) => throw new InvalidDataException("GPU compiler rejected fixture")));
        Assert.Empty(Directory.GetDirectories(cache));
        using var stop = new CancellationTokenSource();
        var progress = new InlineProgress(stage => { if (stage.StartsWith("Saving",StringComparison.Ordinal)) stop.Cancel(); });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => importer.ImportAsync(request,Validate,stop.Token,progress));
        Assert.Empty(Directory.GetDirectories(cache)); Assert.Equal("untouched",File.ReadAllText(keep));
    }
    private sealed class FixtureSource(string json) : IShadertoySource
    { public string Json = json; public int Calls; public Task<string> FetchAsync(ShadertoyLink link,string key,CancellationToken token) { token.ThrowIfCancellationRequested(); Calls++; return Task.FromResult(Json); } }
    [Fact]
    public async Task EscapedSourceRemainsReusableWhenCacheJsonExceedsApiResponseLimit()
    {
        using var files = new TestMediaFolder(); var provider = new FixtureSource(Json());
        var importer = new ShadertoyImporter(provider,Path.Combine(files.Root,"cache"));
        var source = "// "+new string('<',100000)+"\n"+Image;
        var first = await importer.ImportAsync(new(Url,SourceText:source),Validate);
        Assert.True(new FileInfo(Path.Combine(Path.GetDirectoryName(first.Clip.Source)!,"source.json")).Length > ShadertoyApiSource.MaximumBytes);
        var again = await importer.ImportAsync(new(Url),Validate);
        Assert.True(again.Reused); Assert.Equal(first.Clip.Source,again.Clip.Source); Assert.Equal(0,provider.Calls);
    }
    private sealed class InlineProgress(Action<string> report) : IProgress<string> { public void Report(string value) => report(value); }
    private sealed class Handler(Func<HttpRequestMessage,CancellationToken,Task<HttpResponseMessage>> handle) : HttpMessageHandler
    { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellation) => handle(request,cancellation); }
    private sealed class UnknownLengthContent(string text) : HttpContent
    {
        protected override bool TryComputeLength(out long length) { length = 0; return false; }
        protected override Task SerializeToStreamAsync(Stream stream,TransportContext? context) => stream.WriteAsync(Encoding.UTF8.GetBytes(text)).AsTask();
        protected override Task<Stream> CreateContentReadStreamAsync() => Task.FromResult<Stream>(new MemoryStream(Encoding.UTF8.GetBytes(text)));
    }
}
