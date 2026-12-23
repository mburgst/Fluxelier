using VideoMixer.Media;
using Xunit;

namespace VideoMixer.Tests;

public sealed class HandLandmarkDetectorTests
{
    [Fact]
    public void BundledModelsReturnNoLandmarksForAnEmptyCameraImage()
    {
        using var detector = new HandLandmarkDetector();
        const int width = 640;
        const int height = 360;
        var frame = new byte[width * height * 4];
        for (var pixel = 0; pixel < frame.Length; pixel += 4)
        {
            frame[pixel] = 160;
            frame[pixel + 1] = 108;
            frame[pixel + 2] = 88;
            frame[pixel + 3] = 255;
        }

        Assert.Null(detector.Detect(frame, width, height));
        Assert.Throws<ArgumentException>(() => detector.Detect(frame, width, height - 1));
        Assert.Throws<OperationCanceledException>(() => detector.Detect(frame, width, height, new CancellationToken(true)));
    }
}
