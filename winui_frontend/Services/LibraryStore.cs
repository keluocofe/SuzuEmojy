using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SuzuEmojy.Windows;

namespace SuzuEmojy.WinUI.Services;

// Library writes, including clipboard images, belong to the shared command runtime.
internal sealed class LibraryStore
{
    internal string DataRoot { get; }
    private string? InitializationError { get; }

    internal LibraryStore(string dataRoot)
    {
        DataRoot = Path.GetFullPath(dataRoot);
        var imagesRoot = Path.Combine(DataRoot, "images");
        try
        {
            Directory.CreateDirectory(DataRoot);
            Directory.CreateDirectory(imagesRoot);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            InitializationError = error.Message;
        }
    }

    internal async Task<LibrarySnapshot> LoadAsync(CancellationToken cancellation = default)
    {
        if (InitializationError is not null)
            throw new IOException("无法打开图库目录：" + InitializationError);
        var snapshot=await LibrarySnapshot.ReadAsync(DataRoot, cancellation).ConfigureAwait(false);
        // Legacy libraries may contain unconverted Telegram animations.
        for (int i=0;i<snapshot.Images.Length;i++)
        {
            var sticker=snapshot.Images[i];
            if (Path.GetExtension(sticker.Name).ToLowerInvariant() is ".webm" or ".tgs")
                snapshot.Images[i]=sticker with { Animated=true };
        }
        return snapshot;
    }
}
