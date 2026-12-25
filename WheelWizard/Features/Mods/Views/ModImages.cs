using Avalonia.Media.Imaging;
using WheelWizard.Mods.GameBanana;

namespace WheelWizard.Mods.Views;

internal static class ModImages
{
    /// <summary>Smaller while it is read: a screenshot of a whole screen would take 8 MB for a tile.</summary>
    public static async Task<Bitmap?> LoadAsync(IModPictures pictures, string url, int width, CancellationToken cancellationToken = default)
    {
        try
        {
            var content = await pictures.GetAsync(url, cancellationToken);
            return content is null ? null : await Task.Run(() => Decode(content, width), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    public static Bitmap? Decode(byte[] content, int width)
    {
        try
        {
            return Bitmap.DecodeToWidth(new MemoryStream(content), width);
        }
        catch (Exception)
        {
            // Not a picture, or a broken one: the page shows a sign in its place.
            return null;
        }
    }
}
