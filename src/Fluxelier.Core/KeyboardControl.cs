namespace Fluxelier.Core;

/// <summary>
/// The computer keyboard as a controller. A key is stored like a note of a MIDI device with this name, so it has the same targets,
/// the same mapping list and the same undo. Until a key is learned, it can have the meaning the application gives it.
/// </summary>
public static class KeyboardControl
{
    public const string Device = "Keyboard";
    private const int Shift = 1, Control = 2, Alt = 4;

    /// <param name="key">The number of the key in the application's own key list.</param>
    public static MidiMessage Message(int key, bool shift, bool control, bool alt, bool pressed) =>
        new(Device, MidiMessageKind.Note, (shift ? Shift : 0) | (control ? Control : 0) | (alt ? Alt : 0), key, pressed ? 127 : 0);

    /// <summary>A readable name such as "Ctrl+Shift+K".</summary>
    public static string Describe(int channel, string key) =>
        ((channel & Control) != 0 ? "Ctrl+" : "") + ((channel & Alt) != 0 ? "Alt+" : "") + ((channel & Shift) != 0 ? "Shift+" : "") + key;
}
