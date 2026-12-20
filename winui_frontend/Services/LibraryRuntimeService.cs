using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SuzuEmojy.Windows;

namespace SuzuEmojy.WinUI.Services;

// Thin WinUI-facing adapter over the shared upstream command runtime. The
// runtime owns library transactions and data-format compatibility; WinUI owns
// windowing, pickers, progress presentation, and platform interactions.
internal sealed class LibraryRuntimeService
{
    private readonly LibraryCommands _commands;

    internal LibraryRuntimeService(string dataRoot)
    {
        _commands = new LibraryCommands(AppContext.BaseDirectory, dataRoot);
    }

    internal Task<(LibraryResult Result, LibrarySnapshot? Snapshot)> RunAsync(
        LibraryCommand command,
        bool reload,
        CancellationToken cancellation = default,
        IProgress<LibraryProgress>? progress = null) =>
        _commands.Run(command, reload, cancellation, progress);

    internal Task ReleaseAsync() => _commands.ReleaseWeChat();

    internal Task Synchronize(Stream stream, Action<string> status, CancellationToken token, bool streaming = false) =>
        _commands.Synchronize(stream, status, token, streaming);

    internal Task<LibrarySnapshot> ReadForLanSync() => _commands.ReadForLanSync();

    internal Task<Dictionary<string, JsonElement>> SaveSettingsAsync(IReadOnlyDictionary<string, object> changes,
        CancellationToken cancellation = default) => _commands.SaveSettings(changes, cancellation);
}
