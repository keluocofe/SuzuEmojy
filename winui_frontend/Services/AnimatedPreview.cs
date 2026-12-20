using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SuzuEmojy.Windows;
using SuzuEmojy.Windows.Controls;

namespace SuzuEmojy.WinUI.Services;

// Decode outside the dispatcher. Still images enter the thumbnail LRU, while
// converted animations are owned solely by the active hover request.
internal static class AnimatedPreview
{
    internal static async Task<byte[]> ReadAsync(string path, int size, bool motion, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is not (".webm" or ".tgs"))
            return await File.ReadAllBytesAsync(path, token).ConfigureAwait(false);

        using var source = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (ext == ".webm")
        {
            if (!StickerVideoConverter.IsWebm(source)) throw new InvalidDataException("无效的 WebM 贴纸");
            var ffmpeg = StickerVideoConverter.Find(AppContext.BaseDirectory) ??
                throw new FileNotFoundException("未找到 FFmpeg");
            var result = await StickerVideoConverter.Webm(ffmpeg, NativeWebp.Read(source, token),
                motion ? "gif" : "png", token, Math.Clamp(size, 32, 512)).ConfigureAwait(false);
            return result.Bytes;
        }

        if (!NativeLottie.Available || !NativeLottie.LooksCompressed(source))
            throw new InvalidDataException("无法读取 TGS 贴纸");
        var content = NativeWebp.Read(source, token);
        return motion ? NativeLottie.Gif(content, token)
            : StickerPreviewMedia.EncodePng(NativeLottie.FirstFrame(content, token));
    }

    internal static PreviewFrames? DecodeFrames(string path, int size, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!PreviewFrames.CanDecode(path, hasStill: true)) return null;
        using var source = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (Path.GetExtension(path).Equals(".webp", StringComparison.OrdinalIgnoreCase))
            return NativeWebp.Available ? NativeWebp.Preview(NativeWebp.Read(source, token), size, token) : null;
        return ApngDecoder.TryPreview(source, size, token, out var animation) ? animation?.Native : null;
    }
}
