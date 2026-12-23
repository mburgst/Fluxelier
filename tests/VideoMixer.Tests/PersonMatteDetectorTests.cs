using VideoMixer.Media;
using Xunit;

namespace VideoMixer.Tests;

public sealed class PersonMatteDetectorTests
{
    [Fact]
    public void BundledModelRejectsEmptyFrameAndHonorsCancellation()
    {
        using var detector = new PersonMatteDetector();
        const int width = 640;
        const int height = 360;
        var frame = new byte[width * height * 4];
        for (var pixel = 0; pixel < frame.Length; pixel += 4)
        {
            frame[pixel] = 136;
            frame[pixel + 1] = 148;
            frame[pixel + 2] = 96;
            frame[pixel + 3] = 255;
        }

        Assert.Null(detector.Detect(frame, width, height));
        Assert.Null(detector.Detect(frame, width, height));
        Assert.Throws<ArgumentException>(() => detector.Detect(frame, width, height - 1));
        Assert.Throws<OperationCanceledException>(() => detector.Detect(frame, width, height, new CancellationToken(true)));
    }
}
