using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyVideoDecoding(Dictionary<string, object> checks, string directory)
    {
        void Check(bool success, string name)
        {
            if (!success) throw new IOException("Video decoding: " + name);
            checks["Video decoding · " + name] = true;
        }

        static bool Shows(Window window, string label) =>
            window.GetVisualDescendants().OfType<TextBlock>().Any(text => text.IsEffectivelyVisible && text.Text == label);

        var prefer = _settings.PreferHardwareDecoding;
        var start = (_revision, _dirty, _engine.UndoCount);
        VideoDecodingWindow? fixture = null;
        try
        {
            OpenCommandSearch();
            _commandSearch.Query.Text = "d3d11";
            Check(_commandSearch.Shown.FirstOrDefault()?.Name == "Video decoding…", "Find hardware decoding in command search");
            SmokeKey(_commandSearch.Query, Key.Enter);
            await AwaitGroupLayout(() => _videoDecoding?.IsVisible == true, "video decoding");
            var actual = _videoDecoding!;
            OpenVideoDecoding();
            Check(ReferenceEquals(actual, _videoDecoding) && actual.Prefer.IsChecked == prefer &&
                _media.PreferHardwareDecoding == prefer, "Opening twice shares one window and preserves the machine setting");

            // Smoke settings have no backing file. Restore synchronously before another control tick can launch a clip.
            actual.Prefer.IsChecked = !prefer;
            Check(_media.PreferHardwareDecoding != prefer && _settings.PreferHardwareDecoding != prefer,
                "The preference reaches new decoders");
            actual.Prefer.IsChecked = prefer;
            Check(_media.PreferHardwareDecoding == prefer && start == (_revision, _dirty, _engine.UndoCount),
                "The setting leaves the set and Undo untouched");
            SmokeKey(actual, Key.Escape);
            Check(_videoDecoding is null, "Escape closes the decoding window");

            // The status examples are synthetic. No GPU decoder or physical input is opened here.
            DecoderDiagnostic[] rows =
            [
                new("Back wall", "Night crossing", 82, 0, 360, false, false, null) { Decoder = "D3D11", DecodeNote = "8 bit · NV12" },
                new("Textures", "Amber waves", 54, 0, 128, true, false, null) { Decoder = "Hap textures" },
                new("Accents", "City lights", 211, 0, 34, false, false, null)
                    { Decoder = "CPU fallback", DecodeNote = "D3D11 could not deliver a frame. Using software for this clip." }
            ];
            fixture = new(() => rows, true, true, _ => false);
            var view = fixture;
            view.ShowTool(this);
            await AwaitGroupLayout(() => Shows(view, "CPU fallback"), "decoder rows");
            Check(Shows(view, "D3D11") && Shows(view, "Paused") && Shows(view, "82 ms") && Shows(view, rows[2].DecodeNote!),
                "The path, timing, pause and fallback reason are visible together");
            await SmokeCapture(view, Path.Combine(directory, "video-decoding.png"));
            checks["video-decoding.png"] = "video-decoding.png";
            view.Issues.IsChecked = true;
            Check(Shows(view, "City lights") && !Shows(view, "Night crossing") && !Shows(view, "Amber waves"),
                "Only fallbacks and errors pass the review filter");
            view.Width = view.MinWidth;
            view.Height = view.MinHeight;
            rows = [rows[0] with { Error = "Media unavailable." }];
            await AwaitGroupLayout(() => Shows(view, "Media unavailable.") && view.ClientSize.Width <= view.MinWidth + 1,
                "updated diagnostics in the narrow window");
            Check(!Shows(view, "City lights") && Shows(view, "Error") && SmokeButton(view, "Close").Bounds.Height > 0,
                "A live update replaces the previous fallback at minimum width");
            rows = [rows[0] with { Error = null }];
            await AwaitGroupLayout(() => Shows(view, "No fallbacks or errors."), "a recovered decoder");
            view.Prefer.IsChecked = false;
            Check(Shows(view, "Could not save · this session only"), "A failed settings write stays visible");
            rows = [];
            await AwaitGroupLayout(() => Shows(view, "Play a file to see its decoder and first frame time."), "the empty decoder list");
            SmokeClick(SmokeButton(view, "Close"));
            Check(!view.IsVisible, "The Close button dismisses the window");
        }
        finally
        {
            if (fixture?.IsVisible == true) fixture.Close();
            _videoDecoding?.Close();
            _media.PreferHardwareDecoding = _settings.PreferHardwareDecoding = prefer;
        }
    }
}
