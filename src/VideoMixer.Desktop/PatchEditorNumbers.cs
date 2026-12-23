using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

internal sealed partial class PatchEditorWindow
{
    private Control NumberSlider(EffectParameterDescriptor parameter, double value, Action<double, object?> changed, bool mixInput = false)
    {
        var slider = new Slider { Minimum = 0, Maximum = 1, Value = value, Tag = parameter };
        Ui.ConfigureFader(slider, parameter.Label);
        object? gesture = null;
        slider.AddHandler(PointerPressedEvent, (_, _) => gesture = new object(), RoutingStrategies.Tunnel, handledEventsToo: true);
        slider.AddHandler(PointerReleasedEvent, (_, _) => gesture = null, RoutingStrategies.Bubble, handledEventsToo: true);
        slider.PointerCaptureLost += (_, _) => gesture = null;

        string Caption(double normalized) => $"{DisplayNumber(parameter, normalized):0.##}{parameter.Unit}";
        var number = new Button
        {
            Content = Caption(value), Tag = parameter, Padding = new(6, 2), MinHeight = 28, FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(number, $"Edit {parameter.Label} value");
        AutomationProperties.SetHelpText(number, Caption(value));
        ToolTip.SetTip(number, "Enter a value · F2 on the slider");
        number.Click += (_, _) => Edit();
        slider.KeyDown += (_, args) =>
        {
            if (args.Key != Key.F2 || args.KeyModifiers != KeyModifiers.None) return;
            Edit();
            args.Handled = true;
        };
        slider.DetachedFromVisualTree += (_, _) => FlyoutBase.GetAttachedFlyout(number)?.Hide();
        slider.PropertyChanged += (_, args) =>
        {
            if (args.Property != RangeBase.ValueProperty) return;
            FlyoutBase.GetAttachedFlyout(number)?.Hide();
            number.Content = Caption(slider.Value);
            AutomationProperties.SetHelpText(number, Caption(slider.Value));
            changed(slider.Value, gesture);
        };
        return mixInput ? Ui.Columns("Auto,*,64", Ui.Text("Level", 11, StudioColors.Muted), slider, number) :
            Ui.Stack(Ui.Columns("*,Auto", Ui.Text(parameter.Label, 12), number), slider);

        void Edit()
        {
            gesture = null;
            EditNumber(slider, number, parameter, mixInput);
        }
    }

    private static double DisplayNumber(EffectParameterDescriptor parameter, double normalized) =>
        parameter.Minimum + normalized * (parameter.Maximum - parameter.Minimum);

    private void EditNumber(Slider slider, Button number, EffectParameterDescriptor parameter, bool mixInput)
    {
        if (!number.IsEffectivelyEnabled || TopLevel.GetTopLevel(number) != this || !IsVisible ||
            FlyoutBase.GetAttachedFlyout(number)?.IsOpen == true) return;
        var original = slider.Value;
        var initialText = DisplayNumber(parameter, original).ToString("0.#########", CultureInfo.CurrentCulture);
        var initialDisplay = double.Parse(initialText, CultureInfo.CurrentCulture);
        var input = new TextBox { Text = initialText };
        AutomationProperties.SetName(input, parameter.Label);
        var range = Ui.Text($"{parameter.Minimum:g} … {parameter.Maximum:g}{parameter.Unit}", 12, StudioColors.Muted);
        AutomationProperties.SetHelpText(input, range.Text);
        var popup = new Flyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        var apply = Ui.Button("Set value", Apply, "primary");
        var reset = Ui.Button(mixInput ? "Full level" : "Default", () => Finish(parameter.Default));
        ToolTip.SetTip(reset, parameter.Format(parameter.Default));
        var form = Ui.Stack(Ui.Text(parameter.Label, 14, bold: true), input, range, Ui.Row(reset, Ui.Button("Cancel", popup.Hide), apply));
        form.Width = 260;
        popup.Content = form;

        bool Read(out double entered)
        {
            var text = input.Text?.Trim() ?? "";
            var unit = parameter.Unit.Trim();
            if (unit.Length > 0 && text.EndsWith(unit, StringComparison.OrdinalIgnoreCase))
                text = text[..^unit.Length].TrimEnd();
            if (text.StartsWith('−')) text = "-" + text[1..];
            var parsed = double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out entered) ||
                double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out entered);
            return parsed &&
                double.IsFinite(entered) && entered >= parameter.Minimum && entered <= parameter.Maximum;
        }
        void Finish(double normalized)
        {
            if (!popup.IsOpen || !number.IsEffectivelyEnabled || !IsVisible || TopLevel.GetTopLevel(number) != this ||
                slider.Value != original || FlyoutBase.GetAttachedFlyout(number) != popup) return;
            popup.Hide();
            slider.Value = normalized;
            slider.Focus(NavigationMethod.Directional);
        }
        void Apply()
        {
            if (Read(out var entered))
                Finish(entered == initialDisplay ? original : (entered - parameter.Minimum) / (parameter.Maximum - parameter.Minimum));
        }
        input.TextChanged += (_, _) =>
        {
            apply.IsEnabled = Read(out _);
            range.Foreground = Ui.Brush(apply.IsEnabled ? StudioColors.Muted : StudioColors.Danger);
        };
        form.AddHandler(KeyDownEvent, (_, args) =>
        {
            if (args.Key == Key.Escape) popup.Hide();
            else if (args.Key == Key.Enter && args.Source == input) Apply();
            else return;
            args.Handled = true;
        }, RoutingStrategies.Tunnel);
        void FocusInput()
        {
            if (!popup.IsOpen || input.Text != initialText) return;
            input.Focus();
            input.SelectAll();
        }
        popup.Opened += (_, _) =>
        {
            FocusInput();
            if (!input.IsFocused) Dispatcher.UIThread.Post(FocusInput, DispatcherPriority.Input);
        };
        popup.Closed += (_, _) =>
        {
            if (FlyoutBase.GetAttachedFlyout(number) == popup) FlyoutBase.SetAttachedFlyout(number, null);
        };
        FlyoutBase.SetAttachedFlyout(number, popup);
        popup.ShowAt(number);
    }
}
