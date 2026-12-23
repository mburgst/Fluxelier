using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyRetroPaletteLibrary(Dictionary<string, object> checks)
    {
        var fixture = Directory.CreateTempSubdirectory("Fluxelier-retro-transfer-");
        var source = new RetroPaletteStore(Path.Combine(fixture.FullName, "source.json"));
        var receiver = new RetroPaletteStore(Path.Combine(fixture.FullName, "receiver.json"));
        var singleFile = Path.Combine(fixture.FullName, "ink" + RetroPaletteStore.FileExtension);
        var packageFile = Path.Combine(fixture.FullName, "print" + RetroPaletteStore.PackageExtension);
        var history = _engine.UndoCount;
        var project = _engine.Project;
        var dirty = _dirty;

        void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException("Retro palette library: " + name);
            checks[name] = true;
        }

        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        static void Select(RetroPaletteWindow window, string name) =>
            window.SavedPalettes.SelectedItem = window.SavedPalettes.ItemsSource!.OfType<RetroPaletteData>().Single(p => p.Name == name);

        async Task WithWindow(RetroPaletteWindow window, Func<Task<RetroPaletteData?>, Task> verify)
        {
            var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Opened += (_, _) => opened.SetResult();
            var result = window.ShowDialog<RetroPaletteData?>(this);
            try
            {
                await opened.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await window.PendingOperation.WaitAsync(TimeSpan.FromSeconds(5));
                await verify(result);
            }
            finally
            {
                if (window.IsVisible) window.Close();
                await result.WaitAsync(TimeSpan.FromSeconds(5));
                await window.Cleanup.WaitAsync(TimeSpan.FromSeconds(5));
            }
        }

        static async Task<T> ActionDialog<T>(RetroPaletteWindow window) where T : Window
        {
            for (var attempt = 0; attempt < 250; attempt++)
            {
                if (window.ActionDialog is T { IsVisible: true } dialog) return dialog;
                await Task.Delay(20);
            }
            throw new TimeoutException("The palette action dialog did not open.");
        }

        try
        {
            await source.LoadAsync();
            await source.SaveAsync(new("Ink", [0x303035, 0xA39CA7]));
            await source.SaveAsync(new("Cool ramp", [0x092331, 0x9CC2D5]));
            await source.SaveAsync(new("Source only", [0xED6F25]));
            var manager = new RetroPaletteWindow(source, canApply: false);
            await WithWindow(manager, async _ =>
            {
                Check(!manager.ApplyButton.IsVisible && !manager.SaveAndApplyButton.IsVisible &&
                    manager.SavedPalettes.ItemCount == 3 && !manager.DeleteButton.IsEnabled,
                    "Standalone management lists saved palettes without an effect target");
                Select(manager, "Ink");
                manager.PaletteName.Text = "Ink revised";
                manager.ColorInput(0).Text = "#1A4863";
                Click(manager.SaveButton);
                await manager.PendingOperation.WaitAsync(TimeSpan.FromSeconds(5));
                Check(manager.IsVisible && source.Palettes.Any(p => p.Name == "Ink revised" && p.Colors[0] == 0x1A4863) &&
                    source.Palettes.All(p => p.Name != "Ink"), "Saving in the manager edits and renames a palette in place");

                manager.ColorInput(0).Text = "#ABCDEF";
                await manager.ExportPalette(singleFile).WaitAsync(TimeSpan.FromSeconds(5));
                Check(File.Exists(singleFile), "The selected saved palette exports as an individual file");
                var exporting = manager.ExportPackage(packageFile);
                var package = await ActionDialog<RetroPalettePackageWindow>(manager);
                Check(package.Choices.Count == 3 && package.Choices.Count(choice => choice.IsChecked == true) == 1,
                    "The package dialog opens with the current saved palette selected");
                Click(package.SelectAllButton);
                package.Choices.Single(choice => AutomationProperties.GetName(choice) == "Source only").IsChecked = false;
                Click(package.ExportButton);
                await exporting.WaitAsync(TimeSpan.FromSeconds(5));
                Check(File.Exists(packageFile), "The package dialog exports the checked palettes together");

                Click(manager.DeleteButton);
                var confirmation = await ActionDialog<RetroPaletteDeleteWindow>(manager);
                confirmation.Close(false);
                await manager.PendingOperation.WaitAsync(TimeSpan.FromSeconds(5));
                Check(source.Palettes.Length == 3, "Cancelling deletion preserves the saved palette");
                Click(manager.DeleteButton);
                confirmation = await ActionDialog<RetroPaletteDeleteWindow>(manager);
                Click(confirmation.ConfirmButton);
                await manager.PendingOperation.WaitAsync(TimeSpan.FromSeconds(5));
                Check(manager.SavedPalettes.ItemCount == 2 && source.Palettes.All(p => p.Name != "Ink revised"),
                    "Confirming deletion removes only the selected entry from the library");
            });

            await receiver.LoadAsync();
            await receiver.SaveAsync(new("INK REVISED", [0xFFFFFF]));
            var forEffect = new RetroPaletteWindow(receiver);
            await WithWindow(forEffect, async result =>
            {
                await forEffect.ImportPalettes(singleFile).WaitAsync(TimeSpan.FromSeconds(5));
                await forEffect.ImportPalettes(packageFile).WaitAsync(TimeSpan.FromSeconds(5));
                Check(receiver.Palettes.Select(p => p.Name).SequenceEqual(
                    new[] { "INK REVISED", "Ink revised (2)", "Cool ramp", "Ink revised (3)" }) &&
                    receiver.Palettes[0].Colors[0] == 0xFFFFFF,
                    "Individual and package imports preserve the receiver’s palettes and omit unchecked entries");
                Select(forEffect, "Ink revised (3)");
                Click(forEffect.ApplyButton);
                var applied = await result.WaitAsync(TimeSpan.FromSeconds(5));
                Check(applied is { Name: "Ink revised (3)" } && applied.Colors.SequenceEqual(new uint[] { 0x1A4863, 0xA39CA7 }),
                    "The effect editor applies imported saved colors independently of an uncommitted draft");
            });
            Check(ReferenceEquals(project, _engine.Project) && _engine.UndoCount == history && _dirty == dirty,
                "Palette management and file transfer leave the open set and its history intact");
        }
        finally
        {
            foreach (var file in fixture.GetFiles()) file.Delete();
            fixture.Delete();
        }
    }
}
