using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SuzuEmojy.Windows;

namespace SuzuEmojy.WinUI.Services;

internal sealed record RecoveryEntry(string Id, DateTimeOffset Created, string Action, string[] Names,
    bool IsUndo, string? Category);

internal sealed partial class LibraryRecovery
{
    private sealed record Item(string Name, string Hash, string Keywords, string[] Categories,
        bool Favorite, bool Backup, string? AfterTags = null, string[]? AfterCategories = null);
    private sealed record Entry(string Id, DateTimeOffset Created, string Action, string? Category,
        Item[] Items, bool Pending, string? Icon)
    {
        public bool IsUndo => Action is "move" or "add_tags" or "remove_tags";
        internal RecoveryEntry Summary => new(Id, Created, Action, Items.Select(i => i.Name).ToArray(), IsUndo, Category);
    }

    private readonly string _root, _images, _bin;
    private readonly LibraryRuntimeService _runtime;
    private readonly TimeProvider _clock;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

    internal LibraryRecovery(string dataRoot, LibraryRuntimeService runtime, TimeProvider? clock = null)
    {
        _root = Path.GetFullPath(dataRoot);
        _images = Path.Combine(_root, "images");
        _bin = Path.Combine(_root, "winui-recovery");
        _runtime = runtime;
        _clock = clock ?? TimeProvider.System;
    }

    internal Task<(LibraryResult Result, LibrarySnapshot? Snapshot)> RunAsync(LibraryCommand command,
        IReadOnlyCollection<string> favorites, bool reload, CancellationToken cancellation = default,
        IProgress<LibraryProgress>? progress = null)
    {
        if (command.Action is not ("delete" or "move" or "add_tags" or "remove_tags") &&
            !(command.Action == "remove_category" && command.DeleteImages))
            return _runtime.RunAsync(command, reload, cancellation, progress);

        var saved = new HashSet<string>(favorites, Names);
        return LockedAsync(async () =>
        {
            var entry = Prepare(command, saved, cancellation);
            try
            {
                var result = await _runtime.RunAsync(command, reload, cancellation, progress);
                if (entry.IsUndo && result.Result.Error == null)
                    SaveUndo(entry, result.Snapshot ?? LibrarySnapshotReader.Read(_root, default));
                return result;
            }
            finally
            {
                // An interrupted batch can have committed a subset. Never discard those files.
                if (!entry.IsUndo) FinishDeletion(entry);
            }
        }, cancellation);
    }

    private Entry Prepare(LibraryCommand command, HashSet<string> favorites, CancellationToken token)
    {
        var snapshot = LibrarySnapshotReader.Read(_root, token);
        bool deleting = command.Action is "delete" or "remove_category";
        bool group = command.Action == "remove_category";
        var requested = group ? null : LibraryImagePaths.Validate(RuntimePrimitives.ExistingPath(_images),
            command.Paths ?? [], token).Select(Path.GetFileName).ToHashSet(Names);
        var selected = snapshot.Images.Where(s => group
            ? s.Categories.Contains(command.Category) : requested!.Contains(s.Name)).ToArray();
        if (requested != null && requested.Count != selected.Length)
            throw new IOException("待操作图片与当前图库不一致，请刷新后重试。");
        var category = group ? snapshot.Categories.Single(c => c.Name == command.Category) : null;
        var entry = new Entry(Guid.NewGuid().ToString("N"), _clock.GetUtcNow(), command.Action,
            command.Category, [], deleting, category?.Icon ?? category?.IconPath);
        string folder = Folder(entry.Id);
        if (deleting) Directory.CreateDirectory(folder);
        try
        {
            var items = new List<Item>();
            foreach (var sticker in selected)
            {
                token.ThrowIfCancellationRequested();
                var path = ImagePath(sticker.Name);
                bool backup = deleting && (!group || sticker.Categories.Length == 1);
                var hash = Fingerprint(path, token, backup ? Path.Combine(folder, sticker.Name) : null);
                items.Add(new(sticker.Name, hash, sticker.Keywords, sticker.Categories,
                    favorites.Contains(sticker.Name), backup));
            }
            entry = entry with { Items = items.ToArray() };
            if (deleting) Write(entry);
            return entry;
        }
        catch
        {
            if (deleting) Remove(folder);
            throw;
        }
    }

    private void SaveUndo(Entry entry, LibrarySnapshot after)
    {
        var images = after.Images.ToDictionary(i => i.Name, Names);
        var items = new List<Item>();
        foreach (var item in entry.Items)
        {
            if (!images.TryGetValue(item.Name, out var current)) continue;
            if (entry.Action == "move")
            {
                if (!item.Categories.SequenceEqual(current.Categories))
                    items.Add(item with { AfterCategories = current.Categories });
            }
            else if (current.Keywords != item.Keywords)
                items.Add(item with { AfterTags = current.Keywords });
        }
        if (items.Count == 0) return;
        Directory.CreateDirectory(Folder(entry.Id));
        Write(entry with { Items = items.ToArray() });
    }

    private Entry? FinishDeletion(Entry entry)
    {
        string folder = Folder(entry.Id);
        bool removedGroup = entry.Action == "remove_category" &&
            !LibrarySnapshotReader.Read(_root, default).Categories.Any(c => c.Name == entry.Category);
        var changed = new List<Item>();
        foreach (var item in entry.Items)
        {
            // A new file may have appeared under the same name after interruption.
            // Retain the original backup unless the current bytes are verified identical.
            bool retain=false;
            if (item.Backup)
            {
                string path=ImagePath(item.Name);
                try { retain=!File.Exists(path) || Fingerprint(path,default)!=item.Hash; }
                catch(Exception e) when(e is IOException or UnauthorizedAccessException) { retain=true; }
            }
            if (retain) changed.Add(item);
            else if (removedGroup) changed.Add(item with { Backup = false });
        }
        if (!removedGroup && changed.Count == 0)
        {
            Remove(folder);
            return null;
        }
        var final = entry with { Items = changed.ToArray(), Pending = false };
        Write(final);
        var retained = changed.Where(i => i.Backup).Select(i => i.Name).ToHashSet(Names);
        foreach (var item in entry.Items.Where(i => i.Backup && !retained.Contains(i.Name)))
            File.Delete(Path.Combine(folder, item.Name));
        return final;
    }

    internal Task<RecoveryEntry[]> ListAsync(CancellationToken cancellation = default) =>
        LockedAsync(() => Task.FromResult(Entries(cancellation).Select(e => e.Summary)
            .OrderByDescending(e => e.Created).ToArray()), cancellation);

    internal Task<int> PurgeAsync(string? id = null, CancellationToken cancellation = default) =>
        LockedAsync(() => Task.FromResult(Purge(e => id == null || e.Id == id, cancellation)), cancellation);

    internal Task<int> ExpireAsync(int days, CancellationToken cancellation = default)
    {
        if (days <= 0) return Task.FromResult(0);
        return LockedAsync(() => Task.FromResult(Purge(e => (_clock.GetUtcNow() - e.Created).TotalDays >= days,
            cancellation)), cancellation);
    }

    private int Purge(Func<Entry, bool> matches, CancellationToken token)
    {
        int count = 0;
        foreach (var entry in Entries(token).Where(matches).ToArray())
        {
            token.ThrowIfCancellationRequested();
            Remove(Folder(entry.Id));
            count++;
        }
        return count;
    }

    private IEnumerable<Entry> Entries(CancellationToken token)
    {
        if (!Directory.Exists(_bin)) yield break;
        foreach (var folder in Directory.GetDirectories(_bin))
        {
            token.ThrowIfCancellationRequested();
            var id = Path.GetFileName(folder);
            if (!Guid.TryParseExact(id, "N", out _)) continue;
            var file = Path.Combine(Folder(id), "manifest.json");
            RuntimePrimitives.EnsureNotReparse(file);
            if (!File.Exists(file)) continue;
            var entry = JsonSerializer.Deserialize<Entry>(File.ReadAllBytes(file));
            if (entry == null || entry.Id != id || entry.Items == null)
                throw new InvalidDataException("回收站清单无效：" + id);
            foreach (var item in entry.Items) ImagePath(item.Name);
            if (entry.Pending) entry = FinishDeletion(entry);
            if (entry != null) yield return entry;
        }
    }

    private void Write(Entry entry)
    {
        var folder = Folder(entry.Id);
        string path = Path.Combine(folder, "manifest.json");
        var temp = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, entry);
                stream.Flush(true);
            }
            File.Move(temp, path, true);
        }
        finally { RuntimePrimitives.DiscardTemporaryFile(temp); }
    }

    private string Folder(string id)
    {
        if (!Guid.TryParseExact(id, "N", out _)) throw new InvalidDataException("回收站编号无效。");
        var folder = Path.Combine(_bin, id);
        RuntimePrimitives.EnsureNotReparse(folder);
        return folder;
    }

    private string ImagePath(string name)
    {
        if (string.IsNullOrEmpty(name) || Path.GetFileName(name) != name ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || !LibrarySnapshotReader.IsImageName(name))
            throw new InvalidDataException("回收站图片名无效。");
        var path = Path.Combine(_images, name);
        RuntimePrimitives.EnsureNotReparse(path);
        return path;
    }

    private static string Fingerprint(string path, CancellationToken token, string? copyTo = null)
    {
        RuntimePrimitives.EnsureNotReparse(path);
        using var input = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var output = copyTo == null ? null : File.Open(copyTo, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[81920];
        int read;
        while ((read = input.Read(buffer)) != 0)
        {
            token.ThrowIfCancellationRequested();
            output?.Write(buffer, 0, read);
            sha.AppendData(buffer, 0, read);
        }
        output?.Flush(true);
        return Convert.ToHexString(sha.GetHashAndReset());
    }

    private static void Remove(string folder)
    {
        RuntimePrimitives.EnsureNotReparse(folder);
        foreach (var file in Directory.GetFiles(folder))
        {
            RuntimePrimitives.EnsureNotReparse(file);
            File.Delete(file);
        }
        Directory.Delete(folder);
    }

    private async Task<T> LockedAsync<T>(Func<Task<T>> action, CancellationToken token)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                RuntimePrimitives.EnsureNotReparse(_bin);
                RuntimePrimitives.EnsureNotReparse(_images);
                return action();
            }, token).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }
}
