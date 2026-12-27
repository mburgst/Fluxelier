using System.Runtime.InteropServices;
using Fluxelier.Core;

namespace Fluxelier.Desktop.Rendering;

public sealed partial class MixerSurface
{
    private Func<string, nint>? _presentationResolver;
    private D3d11Interop? _presentationUploader;
    private (D3d11Texture Texture, int Width, int Height)? _sparePresentationTexture;
    private PresentationTextureScope? _presentationTextureScope;
    private readonly record struct PresentationTextureScope(MixerProject Project, Guid Feed, MediaResolution Resolution, bool Portrait);
    internal bool ForceGlPresentationUploads { get; init; }
    internal long DirectPresentationUploads { get; private set; }
    internal long DirectPresentationTextureAllocations { get; private set; }

    // Use the same D3D11 immediate context as the current ANGLE draw. The texture
    // belongs to this renderer, so it needs neither an export handle nor a cross-context fence.
    private bool TryUploadLocalVideo(TextureState state, int width, int height, byte[] pixels, ref bool changesStorage)
    {
        if (_presentationResolver is not { } resolve || Math.Max(width, height) > 1920 || Math.Min(width, height) > 1080) return false;
        // Keep a live preview texture through layer-count changes until it is retired.
        var reusePreviewTexture = OptimizeProgramPreview && state.Native is not null && !changesStorage;
        if (engine.Project.Mode != SetMode.Presentation && !_multiLayerPreview && !reusePreviewTexture) return false;
        try
        {
            var device = _presentationUploader ??= new(resolve, _gl!);
            if (state.Native is null || changesStorage)
            {
                ReleaseMediaTexture(state);
                var replacement = TakeSparePresentationTexture(width, height);
                changesStorage = replacement is null;
                if (replacement is null)
                {
                    replacement = device.CreateTexture((uint)width, (uint)height, shared: false);
                    DirectPresentationTextureAllocations++;
                }
                state.Native = replacement;
                state.Texture = replacement.Texture;
            }
            state.Native.Upload(pixels);
            BindInput(state.Texture);
            DirectPresentationUploads++;
            return true;
        }
        catch (Exception error) when (error is COMException or NotSupportedException or InvalidOperationException)
        {
            _presentationResolver = null;
            ReleaseSparePresentationTexture();
            AppLog.Write("Local video texture upload using OpenGL: " + error.Message);
            return false;
        }
    }

    private D3d11Texture? TakeSparePresentationTexture(int width, int height)
    {
        if (_sparePresentationTexture is not { } spare) return null;
        _sparePresentationTexture = null;
        if (spare.Width == width && spare.Height == height) return spare.Texture;
        spare.Texture.Dispose();
        return null;
    }

    private void ReleaseSparePresentationTexture()
    {
        _sparePresentationTexture?.Texture.Dispose();
        _sparePresentationTexture = null;
    }

    private void ReleaseMediaTexture(TextureState state, bool recyclePresentation = false)
    {
        if (state.Native is { } native)
        {
            if (recyclePresentation)
            {
                // This texture has no consumer after the switch. Retain only its storage
                // for the next full upload on this same GL/D3D11 context.
                ReleaseSparePresentationTexture();
                _sparePresentationTexture = (native, state.Width, state.Height);
            }
            else native.Dispose();
        }
        else if (state.Texture != 0) _gl!.DeleteTexture(state.Texture);
        state.Native = null;
        state.Texture = 0;
    }

    private void ResetPresentationUploads()
    {
        // On a lost context only release the D3D references.
        _sparePresentationTexture?.Texture.Abandon();
        _sparePresentationTexture = null;
        _presentationTextureScope = null;
        foreach (var texture in _textures.Values) texture.Native?.Abandon();
        _presentationUploader?.Dispose();
        _presentationUploader = null;
        _presentationResolver = null;
    }
}
