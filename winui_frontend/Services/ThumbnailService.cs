using System;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using SuzuEmojy.Windows;
using Windows.Storage.Streams;

namespace SuzuEmojy.WinUI.Services;

/// <summary>
/// Loads small previews off the visual tree and keeps them cached for page switches.
/// BitmapImage is created on the UI thread (the caller's synchronization context) while
/// decoding and file IO happen asynchronously.
/// </summary>
internal sealed class ThumbnailService
{
    private readonly record struct PreviewKey(string Path, int Width, long Size, DateTime Modified);
    private readonly ThumbnailCache<PreviewKey, BitmapImage> _cache = new(128);
    private readonly SemaphoreSlim _gate = new(4, 4);

    internal async Task<BitmapImage?> LoadAsync(string path, int decodeWidth, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists) return null;
            var key = new PreviewKey(path, decodeWidth, file.Length, file.LastWriteTimeUtc);
            return await _cache.GetAsync(key, LoadCoreAsync, cancellation);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private async Task<BitmapImage?> LoadCoreAsync(PreviewKey key, CancellationToken cancellation)
    {
        await _gate.WaitAsync(cancellation);
        try
        {
            // StorageFile.GetFileFromPathAsync rejects ordinary folders for this
            // unpackaged panel, so feed the decoder from plain file IO instead.
            if (Path.GetExtension(key.Path).Equals(".webp", StringComparison.OrdinalIgnoreCase) &&
                NativeWebp.Available)
            {
                var still = await Task.Run(() => MediaThumbnail.Load(key.Path, key.Width, cancellation), cancellation);
                cancellation.ThrowIfCancellationRequested();
                return await WpfImageBridge.FromWpfBitmapAsync(still, key.Width);
            }
            var bytes = await Task.Run(() => AnimatedPreview.ReadAsync(key.Path, key.Width, false, cancellation), cancellation);
            return await DecodeAsync(bytes, key.Width, cancellation);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Corrupt or disappearing images retain their placeholder, and can be retried.
            return null;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static async Task<BitmapImage> DecodeAsync(byte[] bytes, int width, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(bytes);
            await writer.StoreAsync();
            await writer.FlushAsync();
            writer.DetachStream();
        }
        stream.Seek(0);
        token.ThrowIfCancellationRequested();
        var bitmap = new BitmapImage { AutoPlay = false, DecodePixelWidth = width };
        await bitmap.SetSourceAsync(stream);
        token.ThrowIfCancellationRequested();
        return bitmap;
    }

    internal async Task PlayPreviewAsync(Image target, string path, int size, CancellationToken token)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is ".gif" or ".webm" or ".tgs")
        {
            var bytes = await Task.Run(() => AnimatedPreview.ReadAsync(path, size, true, token), token);
            var animation = await DecodeAsync(bytes, size, token);
            if (!animation.IsAnimatedBitmap || token.IsCancellationRequested) return;
            target.Source = animation;
            animation.Play();
            try { await Task.Delay(Timeout.Infinite, token); }
            finally { animation.Stop(); }
            return;
        }

        if (ext is not (".webp" or ".png" or ".apng")) return;
        var frames = await Task.Run(() => AnimatedPreview.DecodeFrames(path, size, token), token);
        if (frames is not { HasMotion: true }) return;
        // Retain a single writable surface, even when an animation loops indefinitely.
        WriteableBitmap? surface = null;
        byte[] pixels = Array.Empty<byte>();
        do
        {
            token.ThrowIfCancellationRequested();
            var frame = (System.Windows.Media.Imaging.BitmapSource)frames.Current;
            if (surface == null || surface.PixelWidth != frame.PixelWidth || surface.PixelHeight != frame.PixelHeight)
            {
                surface = new WriteableBitmap(frame.PixelWidth, frame.PixelHeight);
                pixels = new byte[checked(frame.PixelWidth * frame.PixelHeight * 4)];
                target.Source = surface;
            }
            var format = System.Windows.Media.PixelFormats.Pbgra32;
            if (frame.Format != format)
                frame = new System.Windows.Media.Imaging.FormatConvertedBitmap(frame, format, null, 0);
            frame.CopyPixels(pixels, frame.PixelWidth * 4, 0);
            using (var output = surface.PixelBuffer.AsStream()) output.Write(pixels);
            surface.Invalidate();
            await Task.Delay(frames.Delay, token);
        } while (frames.Advance());
    }
}
