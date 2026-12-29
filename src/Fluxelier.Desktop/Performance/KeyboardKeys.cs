using System.Globalization;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private static readonly PhysicalKey[] ColumnKeys = [PhysicalKey.Digit1, PhysicalKey.Digit2, PhysicalKey.Digit3, PhysicalKey.Digit4,
        PhysicalKey.Digit5, PhysicalKey.Digit6, PhysicalKey.Digit7, PhysicalKey.Digit8];
    // The row below the digits. The letters on it depend on the keyboard layout, the positions do not.
    private static readonly PhysicalKey[] ClipKeys = [PhysicalKey.Q, PhysicalKey.W, PhysicalKey.E, PhysicalKey.R,
        PhysicalKey.T, PhysicalKey.Y, PhysicalKey.U, PhysicalKey.I];
    // Fixed functions of the main window, and keys that move the focus or work inside a control.
    private static readonly HashSet<Key> ReservedKeys = [Key.None, Key.Escape, Key.Enter, Key.Space, Key.Tab, Key.Left, Key.Right, Key.Up, Key.Down,
        Key.Home, Key.End, Key.PageUp, Key.PageDown, Key.Back, Key.Delete, Key.Apps, Key.F1, Key.F2, Key.F8, Key.F9, Key.F10, Key.F11, Key.F12,
        Key.CapsLock, Key.NumLock, Key.Scroll];
    private const Key LastLearnedKey = Key.F24;
    private readonly Dictionary<Key, MidiMessage> _pressedKeys = [];

    internal static string KeyName(MidiControlKey binding)
    {
        var key = (Key)binding.Number;
        var name = key is >= Key.D0 and <= Key.D9 ? (key - Key.D0).ToString(CultureInfo.InvariantCulture)
            : key is >= Key.NumPad0 and <= Key.NumPad9 ? "Num " + (key - Key.NumPad0).ToString(CultureInfo.InvariantCulture) : key.ToString();
        return KeyboardControl.Describe(binding.Channel, name);
    }

    /// <summary>A learned key first, then the columns and clips that are in view.</summary>
    private bool PressKey(KeyEventArgs args)
    {
        if (ReservedKeys.Contains(args.Key) || args.Key > LastLearnedKey || _directGroupKind is not null || TakesText(FocusManager?.GetFocusedElement())) return false;
        var fixedFunction = IsFixedShortcut(args);
        if (args.KeyModifiers.HasFlag(KeyModifiers.Meta) || fixedFunction && (_learnTarget is null || args.KeyModifiers == KeyModifiers.Control && args.Key is Key.M or Key.Z or Key.Y)) return false;
        // The key repeats while it is down.
        if (_pressedKeys.ContainsKey(args.Key)) return args.Handled = true;
        var modifiers = args.KeyModifiers;
        var message = KeyboardControl.Message((int)args.Key, modifiers.HasFlag(KeyModifiers.Shift), modifiers.HasFlag(KeyModifiers.Control),
            modifiers.HasFlag(KeyModifiers.Alt), pressed: true);
        if (_learnTarget is not null || IsMapping)
        {
            if (fixedFunction)
            {
                SetStatus("This key already has a fixed function. Choose another one.");
                return args.Handled = true;
            }
        }
        else if (!_engine.Project.MidiBindings.Any(binding => MidiControlKey.From(binding) == MidiControlKey.From(message)))
        {
            if (DefaultTarget(args) is not { } target) return false;
            Press(target);
            return args.Handled = true;
        }
        Press(null);
        return args.Handled = true;

        void Press(ControlTarget? target)
        {
            _pressedKeys[args.Key] = message;
            if (_learnTarget is not null || IsMapping) HandleMidi(message);
            else _engine.ApplyMidi(message, target);
        }
    }

    private ControlTarget? DefaultTarget(KeyEventArgs args)
    {
        if (IsPresentationSet || args.KeyModifiers != KeyModifiers.None) return null;
        var column = Array.IndexOf(ColumnKeys, args.PhysicalKey);
        if (column >= 0 && _firstVisibleSlot + column < _engine.SlotCount) return new(ControlAction.LaunchColumn, Slot: _firstVisibleSlot + column);
        var clip = Array.IndexOf(ClipKeys, args.PhysicalKey);
        return clip >= 0 && _engine.Find(_selectedLayer)?.Clips.ElementAtOrDefault(_firstVisibleSlot + clip) is not null
            ? new(ControlAction.LaunchClip, _selectedLayer, _firstVisibleSlot + clip) : null;
    }

    private static bool IsFixedShortcut(KeyEventArgs args) => args.KeyModifiers switch
    {
        KeyModifiers.Control => args.Key is Key.S or Key.O or Key.N or Key.Z or Key.Y or Key.F or Key.K or Key.M or Key.I or Key.A or Key.X or Key.C or Key.V,
        KeyModifiers.Control | KeyModifiers.Shift => args.Key is Key.Z,
        KeyModifiers.Alt => args.Key is >= Key.D1 and <= Key.D8,
        _ => false
    };

    /// <summary>Letters and digits belong to a field that can take them.</summary>
    private static bool TakesText(IInputElement? focus) => focus is TextBox or ComboBox or ComboBoxItem or NumericUpDown
        or Menu or MenuItem or ListBox or ListBoxItem or TreeView or TreeViewItem or MediaGrid;

    private void ReleaseKey(KeyEventArgs args)
    {
        if (_pressedKeys.Remove(args.Key, out var message)) _engine.ApplyMappedMidi(message with { Value = 0 });
    }

    private void ReleaseKeys()
    {
        if (_pressedKeys.Count == 0) return;
        var pressed = _pressedKeys.Values.ToArray();
        _pressedKeys.Clear();
        foreach (var message in pressed) _engine.ApplyMappedMidi(message with { Value = 0 });
    }
}
