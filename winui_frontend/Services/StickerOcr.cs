using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace SuzuEmojy.WinUI.Services;

internal sealed record StickerOcrResult(string Text, string[] Tags, string? Error);

internal static class StickerOcr
{
    private const string Unavailable = "Windows 未提供可用的中文或英文 OCR 语言包，请在系统语言选项中检查文字识别功能。";
    private static readonly SemaphoreSlim Slot = new(1, 1);

    internal static string[] AvailableLanguages
    {
        get
        {
            try
            {
                return OcrEngine.AvailableRecognizerLanguages.Select(language => language.LanguageTag)
                    .Where(tag => tag.StartsWith("zh-", StringComparison.OrdinalIgnoreCase) ||
                                  tag.StartsWith("en-", StringComparison.OrdinalIgnoreCase) ||
                                  tag is "zh" or "en")
                    .ToArray();
            }
            catch (Exception error)
            {
                System.Diagnostics.Trace.TraceWarning("OCR: {0}", error.Message);
                return [];
            }
        }
    }

    internal static Task<StickerOcrResult> RecognizeAsync(string path, CancellationToken cancellation = default) =>
        Task.Run(() => RecognizeWithLanguagesAsync(path, AvailableLanguages, cancellation), cancellation);

    internal static async Task<StickerOcrResult> RecognizeWithLanguagesAsync(string path, string[] languages,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (languages.Length == 0) return new("", [], Unavailable);
        await Slot.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (!Path.IsPathFullyQualified(path) || path.Length < 3 || path[1] != ':' ||
                new DriveInfo(path[..3]).DriveType == DriveType.Network)
                return new("", [], "仅支持本地图片。");
            var info = new FileInfo(path);
            if (!info.Exists || info.Length is <= 0 or > 32 * 1024 * 1024 ||
                (info.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline)) != 0)
                return new("", [], "请使用可读取的本地图片，文件大小不能超过 32 MB。");
            using var stream = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(await File.ReadAllBytesAsync(path, token).ConfigureAwait(false));
                await writer.StoreAsync().AsTask(token).ConfigureAwait(false);
                await writer.FlushAsync().AsTask(token).ConfigureAwait(false);
                writer.DetachStream();
            }
            stream.Seek(0);
            var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(token).ConfigureAwait(false);
            if (decoder.PixelWidth == 0 || decoder.PixelHeight == 0 ||
                (long)decoder.PixelWidth * decoder.PixelHeight > 32_000_000)
                return new("", [], "图片尺寸无效或超过本地文字识别上限。");
            double side = Math.Max(decoder.PixelWidth, decoder.PixelHeight);
            double scale = Math.Min(Math.Min(2048, OcrEngine.MaxImageDimension) / side, Math.Clamp(900 / side, 1, 3));
            var transform = new BitmapTransform
            {
                ScaledWidth = (uint)Math.Max(1, Math.Round(decoder.PixelWidth * scale)),
                ScaledHeight = (uint)Math.Max(1, Math.Round(decoder.PixelHeight * scale)),
                InterpolationMode = BitmapInterpolationMode.Fant
            };
            using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
                transform, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage)
                .AsTask(token).ConfigureAwait(false);

            bool ran = false;
            string best = "";
            // The Chinese model reads mixed Chinese/Latin text; prefer the English
            // model for Latin-only labels when both language resources are present.
            foreach (string prefix in new[] { "zh", "en" })
            {
                token.ThrowIfCancellationRequested();
                string? tag = languages.FirstOrDefault(value => value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
                if (tag == null) continue;
                var engine = OcrEngine.TryCreateFromLanguage(new Language(tag));
                if (engine == null) continue;
                var output = await engine.RecognizeAsync(bitmap).AsTask(token).ConfigureAwait(false);
                ran = true;
                string candidate = string.Join("\n", output.Lines.Select(LineText)).Trim();
                if (candidate.Length == 0) continue;
                best = candidate;
                if (candidate.Any(c => c is >= '\u3400' and <= '\u9fff')) break;
            }
            token.ThrowIfCancellationRequested();
            if (!ran) return new("", [], Unavailable);
            var tags = Regex.Matches(best, @"[\p{L}\p{N}]+").Select(m => m.Value)
                .Where(value => value.Length <= 64).Distinct(StringComparer.OrdinalIgnoreCase).Take(24).ToArray();
            return new(best, tags, null);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            token.ThrowIfCancellationRequested();
            System.Diagnostics.Trace.TraceWarning("OCR: {0}", error.Message);
            return new("", [], "本地文字识别失败，请检查图片格式或系统文字识别组件。");
        }
        finally { Slot.Release(); }
    }

    private static string LineText(OcrLine line)
    {
        // Windows often returns one word per Han character. Rejoin consecutive
        // characters while retaining a visibly wider gap between phrases.
        var text = new StringBuilder();
        OcrWord? previous = null;
        foreach (var word in line.Words)
        {
            if (word.Text.Length == 0) continue;
            if (previous != null)
            {
                var left = previous.BoundingRect;
                var right = word.BoundingRect;
                bool hanPair = previous.Text[^1] is >= '\u3400' and <= '\u9fff' &&
                               word.Text[0] is >= '\u3400' and <= '\u9fff';
                if (!hanPair || right.Left - left.Right > Math.Max(left.Height, right.Height) * 0.32)
                    text.Append(' ');
            }
            text.Append(word.Text);
            previous = word;
        }
        return text.ToString();
    }
}
