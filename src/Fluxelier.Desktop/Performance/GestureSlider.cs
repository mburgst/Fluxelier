using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

internal static class GestureSlider
{
    /// <summary>Connects a fader with a performance value. One drag or key press is one undo step.</summary>
    /// <param name="paused">True while the interface writes values into the fader.</param>
    /// <returns>Ends a gesture that is still running.</returns>
    public static Action Connect(MixerEngine engine, Slider slider, Func<ControlTarget?> target, Func<bool> paused, string label = "Adjust performance control")
    {
        MixerEngine.ControlGesture? edit = null;
        void Start() { if (edit is null && target() is { } value) edit = engine.BeginControlGesture([value]); }
        void Finish() { edit?.Commit(label); edit = null; }
        slider.AddHandler(InputElement.PointerPressedEvent, (_, _) => Start(), RoutingStrategies.Tunnel, handledEventsToo: true);
        slider.AddHandler(InputElement.PointerReleasedEvent, (_, _) => Finish(), RoutingStrategies.Bubble, handledEventsToo: true);
        slider.PointerCaptureLost += (_, _) => Finish();
        slider.AddHandler(InputElement.KeyDownEvent, (_, _) => Start(), RoutingStrategies.Tunnel, handledEventsToo: true);
        slider.AddHandler(InputElement.KeyUpEvent, (_, _) => Finish(), RoutingStrategies.Bubble, handledEventsToo: true);
        slider.PropertyChanged += (_, args) =>
        {
            if (paused() || args.Property != Slider.ValueProperty || target() is not { } value) return;
            if (edit is not null) edit.Update(new LookValue(value, slider.Value));
            else engine.EditPerformanceValue(value, slider.Value);
        };
        return Finish;
    }
}
