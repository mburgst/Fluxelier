using System.Diagnostics;
using VideoMixer.Desktop.Rendering;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private static void VerifySharedUploadPacing(Dictionary<string, object> checks)
    {
        const int uploadBytes = 1920 * 1080 * 3;
        var now = Stopwatch.Frequency;
        var lastUpload = now - Stopwatch.Frequency / 30;
        var publishedAt = now - Stopwatch.Frequency / 200;
        var pacing = new SharedVideoUploadPacing();
        var batch = new object();
        long deferredBatch = 0;

        Check(!pacing.TryDefer(5, 6, lastUpload, publishedAt, now, uploadBytes, ref deferredBatch, out _),
            "Uploads run immediately outside an active batch");
        pacing.BeginBatch(batch);
        for (var layer = 0; layer < 4; layer++)
        {
            Check(!pacing.TryDefer(5, 6, lastUpload, publishedAt, now, uploadBytes, ref deferredBatch, out _),
                $"Upload {layer + 1} fits the byte budget at Full HD");
            pacing.RecordUpload(uploadBytes, 0);
        }
        Check(!pacing.TryDefer(5, 6, lastUpload, now - Stopwatch.Frequency / 50, now, uploadBytes, ref deferredBatch, out _),
            "An already waiting source version takes priority over a fresh one");
        Check(!pacing.TryDefer(5, 6, lastUpload, 0, now, uploadBytes, ref deferredBatch, out _),
            "A publication without a matching timestamp uploads directly");
        Check(pacing.TryDefer(5, 6, lastUpload, publishedAt, now, uploadBytes, ref deferredBatch, out var first) && first,
            "A new version can wait one batch when the byte budget is exhausted");
        pacing.BeginBatch(batch);
        Check(pacing.TryDefer(5, 6, lastUpload, publishedAt, now, uploadBytes, ref deferredBatch, out var second) && !second,
            "Both outputs can reuse the same version within their batch");
        Check(!pacing.TryDefer(5, 7, lastUpload, publishedAt, now, uploadBytes, ref deferredBatch, out _),
            "The reused texture can only be one source version behind");
        Check(!pacing.TryDefer(5, 6, lastUpload, publishedAt, now + Stopwatch.Frequency / 40, uploadBytes, ref deferredBatch, out _),
            "The age limit also applies to a second read in the same batch");

        pacing.BeginBatch(new object());
        pacing.RecordUpload(0, Stopwatch.Frequency / 100);
        Check(!pacing.TryDefer(5, 6, lastUpload, publishedAt, now, uploadBytes, ref deferredBatch, out _),
            "A deferred upload takes precedence in the next batch");
        long noTexture = 0;
        Check(!pacing.TryDefer(0, 1, 0, publishedAt, now, uploadBytes, ref noTexture, out _),
            "The first version always uploads immediately");
        for (var layer = 0; layer < SharedVideoUploadPacing.MaximumNewDeferrals; layer++)
        {
            long otherTexture = 0;
            Check(pacing.TryDefer(8, 9, lastUpload, publishedAt, now, uploadBytes, ref otherTexture, out var deferred) && deferred,
                $"Texture {layer + 1} can defer when CPU work exhausts the budget");
        }
        long extraTexture = 0;
        Check(!pacing.TryDefer(8, 9, lastUpload, publishedAt, now, uploadBytes, ref extraTexture, out _),
            "Deferrals per batch are bounded");
        pacing.Reset();
        Check(!pacing.TryDefer(8, 9, lastUpload, publishedAt, now, uploadBytes, ref extraTexture, out _),
            "A topology change clears the upload budget");

        pacing.BeginBatch(new object());
        long busyTexture = 0;
        Check(pacing.TryDefer(8, 9, lastUpload, publishedAt, now, uploadBytes, ref busyTexture, out _, stagingBusy: true),
            "Busy staging can retain a recent texture within an unused batch budget");
        pacing.BeginBatch(new object());
        Check(!pacing.TryDefer(8, 9, lastUpload, publishedAt, now, uploadBytes, ref busyTexture, out _, stagingBusy: true),
            "Busy staging still gives the next batch priority");

        var recovering = Stopwatch.Frequency / 10;
        Check(!pacing.TryKeepWhileRecovering(recovering) && pacing.TryKeepWhileRecovering(recovering),
            "An upload backlog admits the first recovery and spreads the others");
        Check(!pacing.TryKeepWhileRecovering(Stopwatch.Frequency / 8),
            "The recovery budget releases frames beyond the hard age limit");
        pacing.BeginBatch(new object());
        Check(!pacing.TryKeepWhileRecovering(recovering), "The next batch has its own recovery slot");

        var image = new D3d11UploadPreparation.Image();
        Check(image.TryBeginUpload(), "A free transfer image can be filled");
        image.Version = 1;
        image.Complete(now);
        Check(image.TryGetReady(out var firstReady, out _) && image.TryReplaceUnread(3),
            "The worker can replace a superseded image that has no reader");
        image.Version = 3;
        image.Complete(now);
        Check(!image.TryRead(firstReady) && !image.TryDiscardReady(firstReady),
            "An old readiness token cannot claim or discard the newly completed image");
        Check(image.TryGetReady(out var newer, out var readyVersion) && readyVersion == 3 && image.TryRead(newer) &&
            !image.TryReplaceUnread(6), "A leased image stays protected from new uploads");

        void Check(bool success, string name)
        {
            if (!success) throw new IOException("Shared video pacing: " + name);
            checks["Shared video pacing · " + name] = true;
        }
    }
}
