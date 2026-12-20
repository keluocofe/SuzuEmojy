using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SuzuEmojy.Windows;

namespace SuzuEmojy.WinUI.Services;

internal sealed partial class LibraryRecovery
{
    internal Task<string[]> RestoreAsync(string id, CancellationToken cancellation = default) =>
        LockedAsync(async () =>
        {
            var entry = Entries(cancellation).FirstOrDefault(e => e.Id == id)
                ?? throw new InvalidOperationException("记录已删除或已过期。");
            string folder = Folder(id);
            var snapshot = LibrarySnapshotReader.Read(_root, cancellation);
            var current = snapshot.Images.ToDictionary(i => i.Name, Names);
            var categories = snapshot.Categories.Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
            var add = new List<(string Group, string Path)>();
            var remove = new List<(string Group, string Path)>();
            var tags = new List<(string Value, string Path)>();
            var files = new List<Item>();
            var favorites = new List<string>();
            if (entry.Action == "remove_category" && entry.Category != null)
                add.AddRange(entry.Items.Where(i => !i.Backup && current.ContainsKey(i.Name))
                    .Select(i => (entry.Category, ImagePath(i.Name))));

            // Check every identity and backup before changing any files. A failed or
            // interrupted restore remains in the bin and can be retried idempotently.
            foreach (var item in entry.Items)
            {
                cancellation.ThrowIfCancellationRequested();
                string path = ImagePath(item.Name);
                current.TryGetValue(item.Name, out var existing);
                if (existing != null)
                {
                    if (Fingerprint(path, cancellation) != item.Hash)
                        throw new IOException($"同名文件内容不同，未覆盖：{item.Name}");
                }
                else if (item.Backup)
                {
                    if (Fingerprint(Path.Combine(folder, item.Name), cancellation) != item.Hash)
                        throw new InvalidDataException($"回收站副本校验失败：{item.Name}");
                    files.Add(item);
                }
                else if (entry.IsUndo) throw new IOException($"原图已不存在，无法撤销：{item.Name}");
                else continue;

                if (entry.IsUndo)
                {
                    if (item.AfterTags != null)
                    {
                        string value = UndoTags(item.Keywords, item.AfterTags, existing!.Keywords);
                        if (value != existing.Keywords) tags.Add((value, path));
                    }
                    if (item.AfterCategories != null)
                    {
                        foreach (string group in item.Categories.Except(item.AfterCategories))
                        {
                            if (!categories.Contains(group))
                                throw new IOException($"原分类夹已不存在，无法撤销：{group}");
                            if (!existing!.Categories.Contains(group)) add.Add((group, path));
                        }
                        foreach (string group in item.AfterCategories.Except(item.Categories))
                            if (existing!.Categories.Contains(group)) remove.Add((group, path));
                    }
                }
                else if (item.Backup)
                {
                    string value = string.IsNullOrEmpty(existing?.Keywords) ? item.Keywords :
                        string.Join(" ", Words(existing.Keywords).Union(Words(item.Keywords)));
                    if (value != (existing?.Keywords ?? "")) tags.Add((value, path));
                    foreach (string group in item.Categories)
                        if (existing?.Categories.Contains(group) != true) add.Add((group, path));
                    if (item.Favorite) favorites.Add(item.Name);
                }
            }

            // Cancellation is accepted until publication. After that point finish
            // the matching index writes, just as the shared deletion runtime does.
            cancellation.ThrowIfCancellationRequested();
            foreach (var item in files)
            {
                string temp = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    if (Fingerprint(Path.Combine(folder, item.Name), default, temp) != item.Hash)
                        throw new InvalidDataException($"回收站副本校验失败：{item.Name}");
                    File.Move(temp, ImagePath(item.Name), overwrite: false);
                }
                finally { RuntimePrimitives.DiscardTemporaryFile(temp); }
            }
            var required = add.Select(x => x.Group).ToHashSet(StringComparer.Ordinal);
            if (entry.Action == "remove_category" && entry.Category != null) required.Add(entry.Category);
            foreach (var group in required.Except(categories))
            {
                await Edit(new("create_category", Value: group));
                if (group == entry.Category && !string.IsNullOrEmpty(entry.Icon))
                    await Edit(new("category_icon", Category: group, Value: entry.Icon));
            }
            foreach (var group in tags.GroupBy(x => x.Value))
                await Edit(new("tags", group.Select(x => x.Path).ToArray(), Value: group.Key));
            foreach (var group in add.GroupBy(x => x.Group))
                await Edit(new("add", group.Select(x => x.Path).ToArray(), Value: group.Key));
            foreach (var group in remove.GroupBy(x => x.Group))
                await Edit(new("remove", group.Select(x => x.Path).ToArray(), Category: group.Key));

            if (favorites.Count > 0)
            {
                var preferences = PanelPreferencesStore.Read(_root);
                PanelPreferencesStore.Write(_root, preferences with
                {
                    Favorites = preferences.Favorites.Union(favorites, Names).ToArray()
                });
            }
            Remove(folder);
            return favorites.ToArray();
        }, cancellation);

    private async Task Edit(LibraryCommand command)
    {
        var outcome = await _runtime.RunAsync(command, false).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(outcome.Result.Error)) throw new IOException(outcome.Result.Error);
    }

    private static string[] Words(string text) => text.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static string UndoTags(string before, string after, string now)
    {
        if (after == now) return before;
        // Preserve later edits to unrelated tags on the same sticker.
        var prior = Words(before);
        var applied = Words(after);
        return string.Join(" ", Words(now).Except(applied.Except(prior)).Union(prior.Except(applied)));
    }
}
