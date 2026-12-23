using System.Diagnostics;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

internal sealed class ShadertoyImportWindow : Window
{
    private const string ImageCopyInstruction = "In Chrome, click inside Image and press Ctrl+A, then Ctrl+C. If there is a Common tab, copy it next in the same way.";
    internal readonly TextBox Link = new() { PlaceholderText = "https://www.shadertoy.com/view/…", MinHeight = 44, MaxLength = 2048 };
    internal readonly TextBox Key = new() { PlaceholderText = "Shadertoy app key · kept only for this import", PasswordChar = '●', MaxLength = 128, MinHeight = 44 };
    internal readonly TextBox Source = new() { PlaceholderText = "Paste mainImage GLSL or a complete Shadertoy JSON export", AcceptsReturn = true,
        Height = 170, MaxLength = ShadertoyApiSource.MaximumBytes, FontFamily = new FontFamily("Consolas"), FontSize = 12 };
    internal readonly TextBox Common = new() { PlaceholderText = "Paste the optional Common pass", AcceptsReturn = true,
        Height = 124, MaxLength = ShadertoyApiSource.MaximumBytes, FontFamily = new FontFamily("Consolas"), FontSize = 12 };
    internal readonly ComboBox Mode = new() { ItemsSource = new[] { "Manual source · no API key", "Local copy / API (optional)" }, SelectedIndex = 0, MinHeight = 44, Width = 260 };
    internal readonly TextBlock LocalCopyStatus = Ui.Help("");
    private readonly TextBox _name = new() { MaxLength = 512, MinHeight = 44 },
        _author = new() { MaxLength = 512, MinHeight = 44 },
        _license = new() { MaxLength = 4096, MinHeight = 44 };
    private readonly CheckBox _refresh = new() { Content = "Fetch latest version instead of using the local copy", MinHeight = 44 };
    private readonly TextBlock _message = Ui.Help("");
    private readonly ScrollViewer _messageViewport;
    private readonly Func<ShadertoyLink,CancellationToken,Task<bool>>? _hasLocalCopy;
    private readonly Action<ShadertoyLink> _openChrome;
    private readonly Func<uint> _clipboardSequence;
    private readonly Func<Task<string?>> _readClipboard;
    private readonly DispatcherTimer _chromeCopyTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private readonly TimeSpan _chromeCopyTimeout = TimeSpan.FromSeconds(90);
    private readonly TextBlock _chromeCopyStatus = Ui.Help("");
    private readonly Button _copyChromeImage, _copyChromeCommon, _stopChromeCopy;
    private ShadertoyLink? _chromePage;
    private ChromeCopyStep? _chromeCopyStep;
    private bool _readingClipboard;
    private CancellationTokenSource? _localCopyCancellation;
    private Task<bool>? _localCopyCheck;
    private bool _closed;
    internal readonly ShaderTexturePicker Textures;
    public ShadertoyImportWindow(string destination,string? url) : this(destination,url,null) { }

    public ShadertoyImportWindow(string destination,string? url,Func<ShadertoyLink,CancellationToken,Task<bool>>? hasLocalCopy)
        : this(destination,url,hasLocalCopy,ShadertoyChrome.Open,ShadertoyChrome.ClipboardSequenceNumber,null) { }

    internal ShadertoyImportWindow(string destination,string? url,Func<ShadertoyLink,CancellationToken,Task<bool>>? hasLocalCopy,
        Action<ShadertoyLink> openChrome,Func<uint> clipboardSequence,Func<Task<string?>>? readClipboard)
    {
        _hasLocalCopy = hasLocalCopy;
        _openChrome = openChrome;
        _clipboardSequence = clipboardSequence;
        _readClipboard = readClipboard ?? ReadClipboard;
        Title = $"{Program.ProductName} · Shadertoy import"; Width = 760; Height = 740; MinWidth = 520; MinHeight = 410;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Link.Text = url; Key.Text = Environment.GetEnvironmentVariable("VIDEOMIXER_SHADERTOY_KEY");
        _messageViewport = new ScrollViewer { Content = _message, MaxHeight = 80,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Textures = new(this,ShowMessage);
        _message.Name = "ImportValidationMessage";
        _message.Foreground = Ui.Brush(StudioColors.Danger);
        AutomationProperties.SetLiveSetting(_message,AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(LocalCopyStatus,AutomationLiveSetting.Polite);
        AutomationProperties.SetName(Link,"Shadertoy link");
        AutomationProperties.SetName(Mode,"Import method");
        AutomationProperties.SetName(Key,"Shadertoy app key");
        AutomationProperties.SetName(Source,"Image shader source code");
        AutomationProperties.SetName(Common,"Common shader source code");
        AutomationProperties.SetName(_name,"Shader name");
        AutomationProperties.SetName(_author,"Shader author");
        AutomationProperties.SetName(_license,"Original license or attribution");

        var api = Ui.Stack(Ui.Field("App key",Key),_refresh,
            Ui.Help("Reuse an existing local copy offline, or fetch an API-visible shader with your own app key. Shadertoy restricts key creation to eligible accounts. Use Manual source if you do not have a key."));
        _copyChromeImage = Ui.Button("Copy from Chrome…",() => BeginChromeCopy(common:false));
        _copyChromeCommon = Ui.Button("Copy Common",() => BeginChromeCopy(common:true));
        _stopChromeCopy = Ui.Button("Stop watching",() => StopChromeCopy("Clipboard watching stopped."));
        _copyChromeImage.MinHeight = _copyChromeCommon.MinHeight = _stopChromeCopy.MinHeight = 44;
        AutomationProperties.SetLiveSetting(_chromeCopyStatus,AutomationLiveSetting.Polite);
        var chromeGuide = Ui.Card(Ui.Stack(Ui.Row(_copyChromeImage,_copyChromeCommon,_stopChromeCopy),_chromeCopyStatus),10);
        chromeGuide.IsVisible = ShadertoyChrome.IsSupported || readClipboard is not null;
        _chromeCopyTimer.Tick += (_,_) => _ = PollChromeCopy();
        var pasteImage = Ui.Button("Paste Image",() => { StopChromeCopy(); Source.Focus(); Source.Paste(); });
        var loadImage = Ui.Button("Load GLSL / JSON…",() => _ = LoadSource(Source,true));
        var pasteCommon = Ui.Button("Paste Common",() => { StopChromeCopy(); Common.Focus(); Common.Paste(); });
        var loadCommon = Ui.Button("Load Common GLSL…",() => _ = LoadSource(Common,false));
        pasteImage.MinHeight = loadImage.MinHeight = pasteCommon.MinHeight = loadCommon.MinHeight = 44;
        var textureSection = new Expander { Header = "Textures · iChannel0–3", HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = Textures, MinHeight = 44 };
        var attribution = Ui.Stack(Ui.Text("Attribution for GLSL",13,bold:true),
            Ui.Columns("*,*",Ui.Field("Name (optional)",_name),Ui.Field("Author (optional)",_author)),
            Ui.Field("Original license or attribution (optional)",_license),
            Ui.Help("Keep the author's original comments in GLSL. API JSON includes its own metadata."));
        var manualSource = Ui.Stack(
            chromeGuide,
            Ui.Help("For combined GLSL or a complete JSON export, use Image only."),
            Ui.Row(pasteImage,loadImage),Ui.Field("Image",Source),
            Ui.Row(pasteCommon,loadCommon),Ui.Field("Common (optional)",Common),textureSection,attribution);
        void ShowMode()
        {
            api.IsVisible = Mode.SelectedIndex == 1;
            manualSource.IsVisible = Mode.SelectedIndex == 0;
            ResetChromePage();
            ShowMessage("");
            CheckLocalCopy();
        }
        Mode.SelectionChanged += (_,_) => ShowMode(); ShowMode();
        foreach (var field in new[] { Link,Key,Source,Common,_name,_author,_license })
            field.PropertyChanged += (_,e) => { if (e.Property == TextBox.TextProperty) ShowMessage(""); };
        Source.PropertyChanged += (_,e) => { if (e.Property == TextBox.TextProperty) SourceEdited(); };
        Common.PropertyChanged += (_,e) => { if (e.Property == TextBox.TextProperty) SourceEdited(); };
        Link.PropertyChanged += (_,e) => { if (e.Property == TextBox.TextProperty) { ResetChromePage(); CheckLocalCopy(); } };
        void SourceEdited() { StopChromeCopy(); UpdateLocalCopyVisibility(); }
        async Task Submit()
        {
            StopChromeCopy();
            try
            {
                var link = ShadertoyLink.Parse(Link.Text ?? ""); var manual = Mode.SelectedIndex == 0;
                var pasted = manual ? Source.Text ?? "" : "";
                var common = manual ? Common.Text ?? "" : "";
                var textures = manual ? Textures.Inputs : [];
                var localOnly = false;
                if (manual && string.IsNullOrWhiteSpace(pasted))
                {
                    if (!string.IsNullOrWhiteSpace(common) || textures.Length > 0)
                        throw new InvalidDataException("Paste or load Image GLSL first.");
                    var check = _localCopyCheck;
                    if (check is null) throw new InvalidDataException("Paste or load GLSL / API JSON first.");
                    var found = await check;
                    if (_closed || _localCopyCheck != check || Mode.SelectedIndex != 0 ||
                        !string.IsNullOrWhiteSpace(Source.Text) || !string.IsNullOrWhiteSpace(Common.Text) || Textures.Inputs.Length > 0) return;
                    if (!found) throw new InvalidDataException("Paste or load GLSL / API JSON first.");
                    localOnly = true;
                }
                else if (manual)
                {
                    var json = pasted.AsSpan().TrimStart().StartsWith("{", StringComparison.Ordinal);
                    var document = ShadertoyDocument.FromManualSource(link,pasted,common,_name.Text,_author.Text,_license.Text,
                        textureChannels: !json || textures.Length > 0);
                    foreach (var channel in ShaderSourceRules.TextureChannels(document.Source))
                        if (!textures.Any(t => t.Channel == channel)) throw new InvalidDataException($"Select a local image for iChannel{channel} under Textures.");
                }
                Close(new ShadertoyImportOptions(link.Url,manual ? "" : Key.Text?.Trim() ?? "",pasted,_name.Text ?? "",_author.Text ?? "",
                    _license.Text ?? "",!manual && _refresh.IsChecked == true,textures,LocalOnly:localOnly,CommonSource:common));
            }
            catch (Exception error) when (error is FormatException or InvalidDataException or NotSupportedException) { ShowMessage(error.Message); }
        }
        var openPage = Ui.Button("Open in browser",() => _ = OpenSourcePage());
        openPage.MinHeight = 44;
        var linkField = Ui.Field("Shader link",Ui.Columns("*,Auto",Link,openPage));
        var modeField = Ui.Field("Import method",Mode);
        Mode.HorizontalAlignment = HorizontalAlignment.Left;
        var target = Ui.Help(destination);
        target.Foreground = Ui.Brush(StudioColors.Accent);
        var content = Ui.Stack(target,linkField,modeField,LocalCopyStatus,api,manualSource,
            Ui.Help("Supports one Image pass, optional Common code and up to four local image textures. Buffers, feedback and audio are unavailable."),
            Ui.Help("Fluxelier checks GPU compilation before insertion. Imported shaders keep their original license."));
        var cancel = Ui.Button("Cancel",Close);
        cancel.IsCancel = true;
        var import = Ui.Button("Import shader",() => _ = Submit(),"primary");
        var root = new Grid { Margin = new Thickness(22), RowDefinitions = new("Auto,*,Auto"), RowSpacing = 12 };
        Ui.Place(root,Ui.Text("Shadertoy import",23,bold:true),0);
        Ui.Place(root,new ScrollViewer { Content = content, AllowAutoHide = false,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },0,1);
        Ui.Place(root,Ui.Stack(_messageViewport,Ui.DialogFooter(cancel,import)),0,2);
        Content = root;
        Opened += (_,_) => { Link.Focus(); Link.SelectAll(); CheckLocalCopy(); };
        Activated += (_,_) => _ = PollChromeCopy();
        Closed += (_,_) => { _closed = true; ResetChromePage(); CancelLocalCopyCheck(); Key.Text = ""; };
    }

    private sealed class ChromeCopyStep(ShadertoyLink link,bool common,uint sequence)
    {
        public ShadertoyLink Link { get; } = link;
        public bool Common { get; } = common;
        public uint Sequence { get; set; } = sequence;
        public long Started { get; } = Stopwatch.GetTimestamp();
        public string Pass => Common ? "Common" : "Image";
    }

    private async Task<string?> ReadClipboard() => Clipboard is { } clipboard ? await clipboard.TryGetTextAsync() : null;

    private void BeginChromeCopy(bool common)
    {
        if (_closed || Mode.SelectedIndex != 0 || _chromeCopyStep is not null) return;
        ShowMessage("");
        try
        {
            var link = ShadertoyLink.Parse(Link.Text ?? "");
            if (common && (!_copyChromeCommon.IsVisible || _chromePage != link)) return;
            var step = new ChromeCopyStep(link,common,_clipboardSequence());
            _chromeCopyStep = step;
            ShowChromeCopyStatus(CopyInstruction(step));
            if (!common)
            {
                _openChrome(link);
                _chromePage = link;
            }
            _chromeCopyTimer.Start();
        }
        catch (Exception error)
        {
            ResetChromePage();
            ShowMessage(error.Message);
        }
    }

    private static string CopyInstruction(ChromeCopyStep step) => step.Common
        ? "In the same Chrome tab, select Common, click inside the editor, then press Ctrl+A and Ctrl+C. If the shader has no Common pass, select Import shader."
        : ImageCopyInstruction;

    private async Task PollChromeCopy()
    {
        if (_chromeCopyStep is not { } step) return;
        if (CopyTimedOut(step) || _readingClipboard) return;
        try
        {
            var sequence = _clipboardSequence();
            if (sequence == 0 || sequence == step.Sequence) return;
            _readingClipboard = true;
            var text = await _readClipboard();
            if (!ReferenceEquals(_chromeCopyStep,step) || CopyTimedOut(step) || _clipboardSequence() != sequence) return;
            step.Sequence = sequence;
            if (!IsCopiedPass(step,text))
            {
                ShowChromeCopyStatus($"Clipboard did not contain supported {step.Pass} GLSL. " + CopyInstruction(step));
                return;
            }

            StopChromeCopy();
            if (step.Common)
            {
                Common.Text = text;
                ShowChromeCopyStatus("Common copied to its field. Review the code and select Import shader.");
                return;
            }

            Source.Text = text;
            var commonStep = new ChromeCopyStep(step.Link,common:true,sequence);
            _chromeCopyStep = commonStep;
            ShowChromeCopyStatus("Image copied. " + CopyInstruction(commonStep));
            _chromeCopyTimer.Start();
        }
        catch (Exception)
        {
            if (ReferenceEquals(_chromeCopyStep,step))
                ShowChromeCopyStatus("Clipboard is unavailable. " + CopyInstruction(step));
        }
        finally { _readingClipboard = false; }
    }

    private bool CopyTimedOut(ChromeCopyStep step)
    {
        if (Stopwatch.GetElapsedTime(step.Started) < _chromeCopyTimeout) return false;
        StopChromeCopy($"{step.Pass} copy timed out. Start the step again or paste the code directly.");
        return true;
    }

    private bool IsCopiedPass(ChromeCopyStep step,string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 128 * 1024) return false;
        try
        {
            if (!step.Common)
            {
                ShadertoyDocument.FromCode(step.Link,text,textureChannels:true);
                return true;
            }
            // A Common pass can be declarations or preprocessor code. Reject ordinary copied text before combining it with Image.
            var code = Regex.Replace(text,@"/\*[\s\S]*?\*/|//[^\r\n]*"," ");
            if (!Regex.IsMatch(code,@"(?m)^[ \t]*(?:#[ \t]*(?:define|undef|if|ifdef|ifndef|extension|pragma|line)\b|(?:const\s+|lowp\s+|mediump\s+|highp\s+)*(?:void|bool|int|uint|float|double|[biud]?vec[234]|d?mat[234](?:x[234])?|struct)\s+[A-Za-z_]\w*\s*[;({=\[]|precision\s+\w+\s+\w+\s*;)"))
                return false;
            ShadertoyDocument.FromManualSource(step.Link,Source.Text ?? "",text,textureChannels:true);
            return true;
        }
        catch (Exception error) when (error is InvalidDataException or NotSupportedException) { return false; }
    }

    private void ResetChromePage() { _chromePage = null; StopChromeCopy(); }

    private void StopChromeCopy(string status = "")
    {
        _chromeCopyStep = null;
        _chromeCopyTimer.Stop();
        ShowChromeCopyStatus(status);
    }

    private void ShowChromeCopyStatus(string status)
    {
        var watching = _chromeCopyStep is not null;
        _copyChromeImage.IsEnabled = !watching;
        _copyChromeCommon.IsVisible = _chromePage is not null && !string.IsNullOrWhiteSpace(Source.Text) &&
            !Source.Text.AsSpan().TrimStart().StartsWith("{",StringComparison.Ordinal);
        _copyChromeCommon.IsEnabled = !watching;
        _stopChromeCopy.IsVisible = watching;
        _chromeCopyStatus.Text = status.Length > 0 ? status : ImageCopyInstruction;
    }

    private void CheckLocalCopy()
    {
        CancelLocalCopyCheck();
        SetLocalCopyStatus("");
        if (_closed || !IsVisible || Mode.SelectedIndex != 0 || _hasLocalCopy is not { } check) return;

        ShadertoyLink link;
        try { link = ShadertoyLink.Parse(Link.Text ?? ""); }
        catch (FormatException) { return; }

        SetLocalCopyStatus("Checking for a local copy…");
        var cancellation = new CancellationTokenSource();
        _localCopyCancellation = cancellation;
        _localCopyCheck = FindLocalCopy(link,check,cancellation);
    }

    private async Task<bool> FindLocalCopy(ShadertoyLink link,Func<ShadertoyLink,CancellationToken,Task<bool>> check,CancellationTokenSource cancellation)
    {
        try
        {
            await Task.Delay(180,cancellation.Token);
            var found = await check(link,cancellation.Token);
            if (_localCopyCancellation != cancellation) return false;
            SetLocalCopyStatus(found ? "Local copy found. Import can reuse it offline." : "");
            return found;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return false; }
        catch (Exception)
        {
            if (_localCopyCancellation == cancellation) SetLocalCopyStatus("Could not check local copies. Paste or load the shader source.");
            return false;
        }
        finally
        {
            if (_localCopyCancellation == cancellation) _localCopyCancellation = null;
            cancellation.Dispose();
        }
    }

    private void CancelLocalCopyCheck()
    {
        var cancellation = _localCopyCancellation;
        _localCopyCheck = null;
        _localCopyCancellation = null;
        cancellation?.Cancel();
    }

    private void SetLocalCopyStatus(string message)
    {
        LocalCopyStatus.Text = message;
        UpdateLocalCopyVisibility();
    }

    private void UpdateLocalCopyVisibility() => LocalCopyStatus.IsVisible = !string.IsNullOrEmpty(LocalCopyStatus.Text) &&
        string.IsNullOrWhiteSpace(Source.Text) && string.IsNullOrWhiteSpace(Common.Text);

    private void ShowMessage(string message)
    {
        _message.Text = message;
        _messageViewport.IsVisible = message.Length > 0;
        _messageViewport.ScrollToHome();
    }

    private async Task OpenSourcePage()
    {
        ResetChromePage();
        try
        {
            // Only a normalized Shadertoy HTTPS view URL; never launch arbitrary pasted URIs or pass keys to the browser.
            var link = ShadertoyLink.Parse(Link.Text ?? "");
            if (!await Launcher.LaunchUriAsync(new Uri(link.Url))) ShowMessage("Could not open the browser. Open the link manually and copy its shader code.");
        }
        catch (Exception error) { ShowMessage(error.Message); }
    }
    private async Task LoadSource(TextBox target,bool allowJson)
    {
        StopChromeCopy();
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = allowJson ? "Load shader source or API JSON" : "Load Common GLSL",
                FileTypeFilter = [new FilePickerFileType("Shader source") { Patterns = allowJson ? ["*.frag","*.glsl","*.json"] : ["*.frag","*.glsl"] }]
            });
            if (files.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
            if (new FileInfo(path).Length > ShadertoyApiSource.MaximumBytes) throw new IOException("Source file exceeds 512 KB.");
            target.Text = await File.ReadAllTextAsync(path);
        }
        catch (Exception error) { ShowMessage(error.Message); }
    }
}
