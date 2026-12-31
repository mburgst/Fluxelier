using Avalonia.Controls;
using Avalonia.Interactivity;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyCollectFolder(Dictionary<string, object> checks, string directory)
    {
        void Check(bool success, string label)
        {
            if (!success) throw new IOException("Collect folder · " + label);
            checks.Add("Collect folder · " + label, true);
        }
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        async Task<CollectFolderWindow> WaitForReview(Task job)
        {
            for (var i = 0; i < 800 && !job.IsCompleted && _collectReview?.IsVisible != true; i++) await Task.Delay(25);
            return _collectReview ?? throw new IOException("No collection review. " + _status.Text);
        }
        var root = Directory.CreateTempSubdirectory("Fluxelier-collect-test-").FullName;
        var original = _engine.Project;
        var state = (_dirty, _selectedLayer, _selectedSlot, _engine.PerformanceLocked, _projectPath);
        try
        {
            var seed = new MixerEngine();
            seed.Project.Name = "Waterfront show";
            var layer = seed.Project.Layers[0];
            seed.SetClip(layer.Id, 0, GeneratorClip(GeneratorCatalog.Contours));
            var paths = new[] { "Evening", "Lanterns", "Encore" }.Select(name => Path.Combine(root, name + ".frag")).ToArray();
            foreach (var path in paths) await File.WriteAllTextAsync(path, "void mainImage(out vec4 c,in vec2 p){c=vec4(0.1,0.3,0.5,1.0);}");
            var ids = seed.AddResources(paths.Select(MediaImport.FromFile)).ResourceIds;
            seed.PlaceResources(ids.Take(2), layer.Id, 1);
            _engine.SetPerformanceLocked(false);
            _engine.Load(seed.Project);
            Select(layer.Id, 0, true);
            _engine.ClearHistory();
            _dirty = true;
            var live = layer.ActiveClip;
            var revision = layer.PlaybackRevision;
            Check(live is not null && Commands().Any(c => c.Name == "Collect set folder…"), "The action is searchable during playback");
            var job = CollectSetFolder(root);
            var dialog = await WaitForReview(job);
            Check(dialog.Selection.Originals.Length == 3 && dialog.Collect.IsEnabled, "Whole library includes unplaced files");
            Click(dialog.Scope[1]);
            Check(dialog.Selection.Originals.Length == 2 && dialog.Collect.IsEnabled, "Used in set excludes an unplaced original");
            (dialog.Width, dialog.Height) = (dialog.MinWidth, dialog.MinHeight);
            await Task.Delay(160);
            Check(FitsIn(dialog.Scope, dialog) && FitsIn(dialog.Collect, dialog) && FitsIn(dialog.Cancel, dialog),
                "Both scopes and footer controls fit in the compact review");
            Click(dialog.Cancel);
            await job;
            Check(!Directory.EnumerateDirectories(root).Any() && !_importing && !_fileDialogOpen, "Cancel publishes nothing");

            File.Delete(paths[2]);
            job = CollectSetFolder(root);
            dialog = await WaitForReview(job);
            Check(!dialog.Collect.IsEnabled, "Missing unplaced original prevents full collection");
            Click(dialog.Scope[1]);
            Check(dialog.Collect.IsEnabled, "Used originals still permit a smaller collection");
            Click(dialog.Scope[0]);
            Check(!dialog.Collect.IsEnabled && dialog.Selection.Problems == 1, "Switching back restores the missing file warning");
            Click(dialog.Scope[1]);
            Click(dialog.Collect);
            await job;
            var collected = Directory.EnumerateFiles(root, "*.mix.json", SearchOption.AllDirectories).Single();
            var restored = await ProjectStorage.LoadAsync(collected, _engine.Limits);
            Check(restored.Resources.Count == 3 && restored.Layers[0].ActiveClip is null &&
                restored.Resources.Where(r => r.Kind.IsFileBacked()).All(r => File.Exists(r.Source) && !paths.Contains(r.Source)),
                "Reopened copy uses its own files and starts stopped");
            Check(ReferenceEquals(live, layer.ActiveClip) && revision == layer.PlaybackRevision &&
                _dirty && _projectPath == state._projectPath && _engine.UndoCount == 0, "Live set, path and Undo stay intact");

            // Document the real dialog with a representative transfer drive instead of a private test path.
            var example = await SessionPackage.ReviewFolderAsync(root, seed.Project, seed.Limits);
            var sample = new CollectFolderWindow(example with { Destination = @"D:\Tour\Fluxelier - Waterfront show", Free = 32L << 30 });
            var closed = sample.ShowToolDialog<SessionPackage.FolderContents?>(this);
            try
            {
                await AwaitGroupLayout(() => sample.IsVisible && sample.Collect.Bounds.Width > 0, "folder review example");
                await SmokeCapture(sample, Path.Combine(directory, "collect-folder.png"));
            }
            finally { sample.Close(); await closed; }
        }
        finally
        {
            _collectReview?.Close();
            _engine.SetPerformanceLocked(false);
            _engine.Load(original);
            if (_engine.Find(state._selectedLayer) is not null) Select(state._selectedLayer, state._selectedSlot, false);
            _engine.SetPerformanceLocked(state.PerformanceLocked);
            _dirty = state._dirty;
            Directory.Delete(root, true);
        }
    }
}
