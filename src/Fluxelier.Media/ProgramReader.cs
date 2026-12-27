namespace Fluxelier.Media;

/// <summary>Takes copies of Program at a rate of its own. The GL callback fills rented buffers, the owner uses them on another thread.</summary>
internal interface IProgramReader
{
    int Width { get; }
    int Height { get; }
    /// <summary>True once per frame. The single caller then captures an image for that time.</summary>
    bool IsDue(long now);
    bool TryRent(out byte[] pixels);
    void Return(byte[] pixels);
    /// <summary>Takes ownership of a rented bottom-up RGBA frame.</summary>
    void Submit(byte[] pixels, long timestamp);
    void CountMissed();
}
