using System.Diagnostics.CodeAnalysis;
using Dameview.Imaging;
using Vortice.Direct3D11;

namespace Dameview.Rendering;

internal interface IBitmapUploader
{
    /// <summary>Any thread. Copies a still image's pixels to the GPU.</summary>
    public IUploadedImage Upload(DecodedImageUpload image);
}

internal interface IUploadedImage : IDisposable
{
    /// <summary>
    /// Window thread. Fails when the device was switched since the upload, which makes the
    /// upload useless.
    /// </summary>
    public bool TryCreateImage([NotNullWhen(true)] out GpuImage? image);
}

// Copying a large image to the GPU takes long enough to drop frames, so a worker does it.
// Direct3D allows that from any thread and Direct2D does not, so the worker builds textures
// and the window thread only wraps them as an image, which is cheap.
internal sealed class BitmapUploader(D2DRenderer renderer) : IBitmapUploader
{
    public IUploadedImage Upload(DecodedImageUpload image)
    {
        ID3D11Device device = renderer.AcquireD3DDevice();
        try
        {
            return new UploadedImage(renderer, device, D2DBitmapFactory.CreateTextures(device, image));
        }
        catch
        {
            device.Dispose();
            throw;
        }
    }

    private sealed class UploadedImage(
        D2DRenderer renderer,
        ID3D11Device device,
        ID3D11Texture2D[] textures) : IUploadedImage
    {
        public bool TryCreateImage([NotNullWhen(true)] out GpuImage? image)
        {
            image = renderer.D3DDevice.NativePointer == device.NativePointer
                ? D2DBitmapFactory.Create(renderer.DeviceContext, textures)
                : null;
            return image is not null;
        }

        public void Dispose()
        {
            foreach (ID3D11Texture2D texture in textures)
            {
                texture.Dispose();
            }

            device.Dispose();
        }
    }
}
