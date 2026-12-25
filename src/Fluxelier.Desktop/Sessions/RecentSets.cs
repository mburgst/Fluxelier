using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    // Smoke runs keep their choices in memory and never touch the user's own file.
    private readonly UserSettings _settings = UserSettings.Load(Program.SmokeReport is null ? AppDataPaths.For("settings.json") : null);
    private readonly MenuFlyout _openMenu = new();

    private void SaveSettings()
    {
        if (!_settings.Save()) AppLog.Write("Settings could not be saved.");
    }

    private Button OpenMenuButton()
    {
        RefreshOpenMenu();
        var button = new Button { Content = "Open ▾", Flyout = _openMenu, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(button, "Open a set or package, continue with a recent one or start a new set");
        return button;
    }

    private void RefreshOpenMenu()
    {
        _openMenu.Items.Clear();
        var open = Ui.MenuAction("Open set or package…", () => _ = LoadProject());
        open.InputGesture = new KeyGesture(Key.O, KeyModifiers.Control);
        _openMenu.Items.Add(open);
        if (_settings.RecentSets.Count > 0)
        {
            _openMenu.Items.Add(new Separator());
            foreach (var path in _settings.RecentSets)
            {
                // A string header would read an underscore in the file name as an access key.
                var item = new MenuItem { Header = new TextBlock { Text = SetName(path), MaxWidth = 320, TextTrimming = TextTrimming.CharacterEllipsis } };
                ToolTip.SetTip(item, path);
                item.Click += (_, _) => _ = OpenRecentSet(path);
                _openMenu.Items.Add(item);
            }
            _openMenu.Items.Add(Ui.MenuAction("Clear recent sets", () =>
            {
                _settings.RecentSets.Clear();
                SaveSettings();
                RefreshOpenMenu();
            }));
        }
        _openMenu.Items.Add(new Separator());
        var empty = Ui.MenuAction("New empty set", () => _ = OpenNewSet(demo: false));
        empty.InputGesture = new KeyGesture(Key.N, KeyModifiers.Control);
        ToolTip.SetTip(empty, "Starts without clips, effects and MIDI mappings. Unsaved changes can be saved first.");
        _openMenu.Items.Add(empty);
        _openMenu.Items.Add(Ui.MenuAction("Demo set", () => _ = OpenNewSet(demo: true)));
    }

    private static string SetName(string path)
    {
        var name = Path.GetFileName(path);
        return name.EndsWith(".mix.json", StringComparison.OrdinalIgnoreCase) ? name[..^".mix.json".Length] : name;
    }

    private void RememberSet(string path)
    {
        _settings.AddRecentSet(path);
        SaveSettings();
        RefreshOpenMenu();
    }

    private async Task OpenRecentSet(string path)
    {
        if (!CanReplaceSession()) return;
        try { await OpenSessionPath(path, PackageCacheDirectory); }
        // The folder can be on a drive that is not connected right now, so the entry stays.
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { SetStatus("Not found · " + path); }
        catch (Exception error) { ShowError(error); }
    }

    private async Task OpenNewSet(bool demo)
    {
        if (!CanReplaceSession()) return;
        var editRevision = _engine.PerformanceLockRevision;
        try
        {
            MixerProject project;
            if (!demo) project = new MixerEngine().Project;
            else if (DemoLibrary.FindDirectory() is { } directory) project = DemoLibrary.CreateStarterProject(directory);
            else
            {
                SetStatus("Demo files missing · run scripts/Generate-Demos.ps1 to add the media pack");
                return;
            }
            if (await ReplaceSession(project, null, editRevision)) SetStatus(demo ? "Demo set opened" : "New empty set · drop media onto the matrix or use Import media");
        }
        catch (Exception error) { ShowError(error); }
        finally { _confirmingClose = false; }
    }

    private bool CanReplaceSession()
    {
        if (_fileDialogOpen || _confirmingClose || !CanEdit()) return false;
        if (!_importing) return true;
        LibraryStatus("Finish or cancel the current media operation before opening a session.");
        return false;
    }
}
