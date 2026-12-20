using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Media.Imaging;
using SuzuEmojy.Windows;
using Windows.Storage.Streams;

namespace SuzuEmojy.WinUI.Services;

// The shared runtime returns frozen WPF bitmap previews for external stickers.
// WinUI cannot consume BitmapSource directly, so encode the small preview once
// and hand the PNG bytes to a normal WinUI BitmapImage.
internal static class WpfImageBridge
{
    internal static async Task<BitmapImage?> FromWpfBitmapAsync(
        System.Windows.Media.Imaging.BitmapSource? source, int maxSide = 160)
    {
        if (source is null) return null;
        byte[] bytes;
        try
        {
            bytes = await Task.Run(() => Convert.FromBase64String(StickerPreviewMedia.Png(source, maxSide)))
                .ConfigureAwait(true);
        }
        catch
        {
            return null;
        }

        try
        {
            using var stream = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(bytes);
                await writer.StoreAsync();
                await writer.FlushAsync();
                writer.DetachStream();
            }
            stream.Seek(0);
            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(stream);
            return bitmap;
        }
        catch
        {
            return null;
        }
    }
}
