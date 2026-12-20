using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SuzuEmojy.Windows;

namespace SuzuEmojy.WinUI.Services;

internal sealed record LocalTagSuggestion(string Path, string[] Tags, double Confidence);
internal sealed record LocalTagResult(int TrainingCount, int Examined, int Skipped,
    LocalTagSuggestion[] Suggestions, string Note);

// Ephemeral supervised k-nearest-neighbor classifier. Labels always originate in
// the caller's confirmed library text. No inference about unseen people or actions.
internal static class LocalTagModel
{
    private const int TrainingLimit = 512, QueryLimit = 128, MinimumExamples = 3;
    private const int Side = 32, Grid = 8, Channels = 6, CellCount = Grid * Grid;
    private const double Threshold = 0.58;
    private sealed record Example(float[] Features, string[] Tags);

    internal static Task<LocalTagResult> SuggestAsync(IReadOnlyList<Sticker> images,
        CancellationToken cancellation = default, IProgress<int>? progress = null) =>
        Task.Run(() => Suggest(images, cancellation, progress), cancellation);

    private static LocalTagResult Suggest(IReadOnlyList<Sticker> images, CancellationToken token, IProgress<int>? progress)
    {
        int labeled = 0;
        foreach (var image in images)
        {
            token.ThrowIfCancellationRequested();
            if (!string.IsNullOrWhiteSpace(image.Keywords)) labeled++;
        }
        int unlabeled = images.Count - labeled;
        int total = Math.Min(labeled, TrainingLimit) + Math.Min(unlabeled, QueryLimit);
        int examined = 0, skipped = 0, processed = 0, seen = 0;
        var training = new List<Example>(TrainingLimit);
        var suggestions = new List<LocalTagSuggestion>();
        var limits = labeled > TrainingLimit || unlabeled > QueryLimit
            ? $"本次最多抽取 {TrainingLimit} 张训练，检查前 {QueryLimit} 张未标记图片。" : "";
        LocalTagResult Finish(string note)
        {
            token.ThrowIfCancellationRequested();
            progress?.Report(100);
            return new(training.Count, examined, skipped, suggestions.ToArray(), note + limits);
        }
        void Step() => progress?.Report(++processed * 99 / Math.Max(1, total));
        progress?.Report(0);
        if (unlabeled == 0) return Finish("当前范围内没有未标记图片。");

        foreach (var image in images)
        {
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(image.Keywords)) continue;
            // Spread a bounded training set across the full library order.
            seen++;
            if (labeled > TrainingLimit && (long)(seen - 1) * TrainingLimit / labeled ==
                (long)seen * TrainingLimit / labeled) continue;
            var tags = image.Keywords.Length > 4096 ? [] :
                image.Keywords.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                    .Where(t => t.Length <= 64).Distinct(StringComparer.OrdinalIgnoreCase).Take(24).ToArray();
            if (tags.Length != 0 && Features(image.Path, token) is { } vector)
                training.Add(new(vector, tags));
            else skipped++;
            Step();
        }
        if (training.Count < MinimumExamples)
            return Finish($"至少需要 {MinimumExamples} 张有标签且可解码的本地图片。请先给相似图片标注人物、动作或情绪。");

        foreach (var image in images)
        {
            token.ThrowIfCancellationRequested();
            if (examined == QueryLimit) break;
            if (!string.IsNullOrWhiteSpace(image.Keywords)) continue;
            examined++;
            if (Features(image.Path, token) is { } vector)
            {
                var suggestion = Predict(image.Path, vector, training, token);
                if (suggestion != null) suggestions.Add(suggestion);
            }
            else skipped++;
            Step();
        }
        return Finish("只推荐视觉相近图片已有的标签。分数表示相似度与邻居投票支持度，请核对后再保存。"
            + (suggestions.Count == 0 ? "本次没有达到推荐分数的图片。" : ""));
    }

    private static LocalTagSuggestion? Predict(string path, float[] query, List<Example> training, CancellationToken token)
    {
        var neighbors = training.Select(sample => (sample.Tags, Distance: Distance(query, sample.Features)))
            .OrderBy(pair => pair.Distance).Take(5).ToArray();
        token.ThrowIfCancellationRequested();
        double nearest = neighbors[0].Distance;
        double similarity = Math.Exp(-5 * nearest);
        if (similarity < Threshold) return null;

        var votes = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        double mass = 0;
        foreach (var neighbor in neighbors)
        {
            double weight = Math.Exp(-40 * (neighbor.Distance - nearest));
            mass += weight;
            foreach (var tag in neighbor.Tags)
                votes[tag] = votes.GetValueOrDefault(tag) + weight;
        }
        var ranked = votes.Select(pair => (pair.Key, Score: similarity * pair.Value / mass))
            .Where(pair => pair.Score >= Threshold).OrderByDescending(pair => pair.Score).Take(6).ToArray();
        return ranked.Length == 0 ? null :
            new(path, ranked.Select(pair => pair.Key).ToArray(), Math.Min(1, ranked[^1].Score));
    }

    private static double Distance(float[] a, float[] b)
    {
        double sum = 0;
        for (int i = 0; i < a.Length; i++)
        {
            double delta = a[i] - b[i];
            sum += delta * delta;
        }
        return Math.Sqrt(sum / a.Length);
    }

    private static float[]? Features(string path, CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            // Only regular local drive paths. Skip UNC paths before any IO.
            if (!Path.IsPathFullyQualified(path) || path.Length < 3 || path[1] != ':' ||
                new DriveInfo(path[..3]).DriveType == DriveType.Network) return null;
            var info = new FileInfo(path);
            if (!info.Exists || info.Length is <= 0 or > 16 * 1024 * 1024 ||
                (info.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline)) != 0) return null;
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation |
                BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
            var first = decoder.Frames[0];
            int width = first.PixelWidth, height = first.PixelHeight;
            if (width <= 0 || height <= 0 || (long)width * height > 12_000_000) return null;
            token.ThrowIfCancellationRequested();
            var source = new FormatConvertedBitmap(first, PixelFormats.Pbgra32, null, 0);
            var sampled = new TransformedBitmap(source, new ScaleTransform((double)Side / width, (double)Side / height));
            if (sampled.PixelWidth != Side || sampled.PixelHeight != Side) return null;
            var pixels = new byte[Side * Side * 4];
            sampled.CopyPixels(pixels, Side * 4, 0);
            token.ThrowIfCancellationRequested();
            return Describe(pixels);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or
            NotSupportedException or ArgumentException or InvalidOperationException or ExternalException)
        {
            return null;
        }
    }

    // Spatial averages of premultiplied BGRA and horizontal/vertical edge magnitudes.
    private static float[]? Describe(byte[] pixels)
    {
        const int block = Side / Grid;
        const float unit = 1f / (255 * block * block);
        var vector = new float[CellCount * Channels];
        float edges = 0;
        for (int y = 0; y < Side; y++)
        for (int x = 0; x < Side; x++)
        {
            int p = (y * Side + x) * 4;
            int cell = (y / block * Grid + x / block) * Channels;
            for (int channel = 0; channel < 4; channel++)
            {
                int value = pixels[p + channel];
                vector[cell + channel] += value * unit;
                if (x != 0) vector[cell + 4] += Math.Abs(value - pixels[p + channel - 4]) * unit * 0.5f;
                if (y != 0) vector[cell + 5] += Math.Abs(value - pixels[p + channel - Side * 4]) * unit * 0.5f;
            }
        }
        for (int cell = 0; cell < vector.Length; cell += Channels)
            edges += vector[cell + 4] + vector[cell + 5];
        return edges < 0.1f ? null : vector;
    }
}
