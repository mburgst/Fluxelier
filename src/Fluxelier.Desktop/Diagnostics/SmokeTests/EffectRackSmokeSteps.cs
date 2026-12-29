using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

/// <summary>Steps of a person in the effect rack that several smoke tests need.</summary>
public sealed partial class MainWindow
{
    /// <summary>Opens the list of effects, searches it and adds the match with Enter.</summary>
    private async Task AddEffectFromList(string search, EffectKind expected)
    {
        var list = (Flyout)_effectRack.CatalogButton.Flyout!;
        list.ShowAt(_effectRack.CatalogButton);
        await Task.Delay(60);
        var picker = _effectRack.Picker;
        picker.Search.Text = search;
        bool Found() => (picker.Results.SelectedItem as EffectDescriptor)?.Kind == expected;
        for (var attempt = 0; attempt < 100 && !Found(); attempt++) await Task.Delay(20);
        if (!Found()) throw new IOException($"The effect list does not find “{search}”.");
        picker.Search.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Enter });
        await Task.Delay(80);
        if (list.IsOpen) throw new IOException("The effect list stays open after adding an effect.");
    }

    /// <summary>Runs a command from the menu of a parameter.</summary>
    private void ChooseParameterCommand(string parameter, string command)
    {
        var menu = _effectRack.OpenParameterMenu(parameter) ?? throw new IOException($"No parameter named “{parameter}”.");
        menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, command)).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        menu.Hide();
    }

    /// <summary>The window that takes a color from the picture, opened over the color field of an effect.</summary>
    private async Task<EffectColorWindow> OpenPictureColor(string field)
    {
        Button? Find() => _effectRack.GetVisualDescendants().OfType<Button>().FirstOrDefault(button => AutomationProperties.GetName(button) == field && button.IsEffectivelyVisible);
        for (var attempt = 0; attempt < 100 && Find() is null; attempt++) await Task.Delay(20);
        _effectRack.PickFromPicture(field);
        for (var attempt = 0; attempt < 250 && OwnedWindows.OfType<EffectColorWindow>().All(window => window.Snapshot is null); attempt++) await Task.Delay(20);
        return OwnedWindows.OfType<EffectColorWindow>().Single();
    }
}
