using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private static async Task VerifyCompactOutputMappingLayout(OutputMappingWindow editor, Dictionary<string, object> checks, string directory)
    {
        void Check(bool success, string name)
        {
            if (!success) throw new IOException("Compact output dialog: " + name);
            checks[name] = true;
        }
        void Capture(string name)
        {
            using var image = new RenderTargetBitmap(new PixelSize((int)editor.Bounds.Width, (int)editor.Bounds.Height), new Vector(96, 96));
            image.Render(editor);
            image.Save(Path.Combine(directory, name), PngBitmapEncoderOptions.Default);
        }
        Button FindButton(string label) => editor.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, label));
        ScrollViewer TabScroll() => ((TabItem)editor.Tabs.SelectedItem!).Content is ScrollViewer scroll ? scroll :
            ((Control)((TabItem)editor.Tabs.SelectedItem!).Content!).GetVisualDescendants().OfType<ScrollViewer>()
                .Single(viewer => viewer.Classes.Contains("inspectorScroll"));

        var (width, height) = (editor.Width, editor.Height);
        var originalDraft = editor.Draft;
        var firstProfile = originalDraft.Profiles[0];
        var slices = firstProfile.Slices.AddRange(Enumerable.Range(firstProfile.Slices.Length + 1, 8 - firstProfile.Slices.Length)
            .Select(number => new OutputSlice { Name = $"Slice {number}" }));
        var profiles = originalDraft.Profiles.SetItem(0, firstProfile with { Slices = slices })
            .AddRange(Enumerable.Range(originalDraft.Profiles.Length + 1, 8 - originalDraft.Profiles.Length)
                .Select(number => new OutputProfile { Name = $"Screen {number}" }));
        try
        {
            editor.Width = 1100;
            editor.Height = 720;
            editor.SetDraft(originalDraft with { Profiles = profiles });
            await Task.Delay(100);
            var profileViewport = InspectorViewport(editor.Profiles.GetVisualDescendants().OfType<ScrollViewer>().First());
            editor.Profiles.SelectedIndex = 7;
            await Task.Delay(70);
            var profileRow = (Control)editor.Profiles.ContainerFromIndex(7)!;
            Check(FitsIn(profileRow, profileViewport) && FitsIn(FindButton("Copy"), editor) && FitsIn(editor.ApplyButton, editor),
                "Selecting the eighth output profile reveals it beside the fixed profile and Apply actions");
            editor.Profiles.SelectedIndex = 0;
            await Task.Delay(70);

            var scroll = TabScroll();
            var viewport = InspectorViewport(scroll);
            var selector = editor.GetVisualDescendants().OfType<ComboBox>().Single(combo => AutomationProperties.GetName(combo) == "Selected slice");
            var sliceActions = new Control[] { selector, FindButton("Add slice"), FindButton("↑"), FindButton("↓"), FindButton("Remove slice") };
            var applyPosition = editor.ApplyButton.TranslatePoint(default, editor);
            Check(editor.Bounds is { Width: 1100, Height: 720 } && editor.Warp.Bounds.Height >= 120 && selector.Items.Count == 8 &&
                sliceActions.All(control => control.Bounds.Height >= 40 && FitsIn(control, editor)) && FitsIn(editor.SliceFit, viewport) &&
                FitsIn(FindButton("Reset warp"), viewport) && editor.ApplyButton.Bounds.Height >= 44 && FitsIn(editor.ApplyButton, editor),
                "At 1100 by 720 the warp preview and slice controls show framing, reset and fixed Apply");
            Capture("output-mapping-1100.png");
            var selectorPosition = selector.TranslatePoint(default, editor);
            var corner = editor.GetVisualDescendants().OfType<NumericUpDown>().Single(control => AutomationProperties.GetName(control) == "Bottom left Y percent");
            var cornerText = corner.GetVisualDescendants().OfType<TextBox>().Single();
            Check(cornerText.Focus(NavigationMethod.Tab), "The last warp corner takes keyboard focus");
            await Task.Delay(70);
            Check(scroll.Offset.Y > 0 && FitsIn(corner, viewport) && selector.TranslatePoint(default, editor) == selectorPosition &&
                editor.ApplyButton.TranslatePoint(default, editor) == applyPosition,
                "The last corner scrolls fully into view while slice actions and Apply stay in place");
            Capture("output-corners-1100.png");
            scroll.Offset = default;

            editor.Tabs.SelectedIndex = 2;
            await Task.Delay(70);
            viewport = InspectorViewport(TabScroll());
            Check(new[] { "Refresh displays", "Open applied profile on display", "Grid on output", "Bars on output", "Safe area on output", "Test off" }
                .Select(FindButton).All(button => button.Bounds.Height >= 40 && FitsIn(button, viewport)),
                "Local display shows the opening and all test-pattern controls together");
            Capture("output-displays-1100.png");

            editor.Tabs.SelectedIndex = 3;
            await Task.Delay(70);
            viewport = InspectorViewport(TabScroll());
            Check(editor.EdgeWidths.Concat(editor.ColorGains).Append(editor.BlendGamma).Append(editor.ColorGamma)
                    .All(field => field.Bounds is { Width: >= 128, Height: >= 40 } && FitsIn(field, viewport)) &&
                FitsIn(FindButton("Reset screen matching"), viewport) && FitsIn(editor.ApplyButton, editor),
                "Screen matching shows all edge, gain and gamma fields with Reset and Apply in view");
            Capture("output-screen-matching-1100.png");
        }
        finally
        {
            editor.SetDraft(originalDraft);
            editor.Tabs.SelectedIndex = 0;
            editor.Width = width;
            editor.Height = height;
        }
    }
}
