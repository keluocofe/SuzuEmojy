using System;
using System.IO;
using System.Linq;

namespace SuzuEmojy.WinUI.Services;

internal enum StickerSizeMode
{
    Standard,
    ImageFirst,
    TextFirst,
}

internal sealed record LaunchOptions(
    string DataRoot,
    bool KeepOpen,
    bool EnablePaste,
    string? InitialQuery,
    string? InitialTab,
    StickerSizeMode SizeMode,
    string? DpiOption = null,
    bool Autostart = false)
{
    internal const string DefaultHotkeyText = "Ctrl+Shift+E";

    internal static LaunchOptions Parse(string[] args)
    {
        string? data = null;
        string? query = null;
        string? tab = null;
        string? dpi = null;
        bool keepOpen = false;
        bool enablePaste = true;
        bool autostart = false;
        var mode = StickerSizeMode.Standard;

        for (int i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "--autostart":
                    autostart = true;
                    break;
                case "--keep-open":
                    keepOpen = true;
                    break;
                case "--no-paste":
                    enablePaste = false;
                    break;
                case "--data":
                    data = NextValue(args, ref i);
                    break;
                case "--query":
                    query = args.Length > i + 1 ? args[++i] : "";
                    break;
                case "--tab":
                    tab = args.Length > i + 1 ? args[++i] : "";
                    break;
                case "--ratio":
                    mode = ParseMode(NextValue(args, ref i));
                    break;
                case "--dpi":
                    dpi = NextValue(args, ref i);
                    break;
                default:
                    if (arg.StartsWith("--data=", StringComparison.Ordinal))
                        data = arg["--data=".Length..];
                    else if (arg.StartsWith("--query=", StringComparison.Ordinal))
                        query = arg["--query=".Length..];
                    else if (arg.StartsWith("--tab=", StringComparison.Ordinal))
                        tab = arg["--tab=".Length..];
                    else if (arg.StartsWith("--ratio=", StringComparison.Ordinal))
                        mode = ParseMode(arg["--ratio=".Length..]);
                    else if (arg.StartsWith("--dpi=", StringComparison.Ordinal))
                        dpi = arg["--dpi=".Length..];
                    break;
            }
        }

        var root = string.IsNullOrWhiteSpace(data)
            ? Path.Combine(AppContext.BaseDirectory, "data")
            : Path.GetFullPath(data);
        return new LaunchOptions(root, keepOpen, enablePaste, query, tab, mode, dpi, autostart);
    }

    private static string NextValue(string[] args, ref int index)
    {
        if (index + 1 >= args.Length)
            throw new ArgumentException($"选项 {args[index]} 需要一个值。");
        return args[++index];
    }

    private static StickerSizeMode ParseMode(string value) => value.Trim().ToLowerInvariant() switch
    {
        "image" or "large-image" or "big-image" => StickerSizeMode.ImageFirst,
        "text" or "large-text" or "big-text" => StickerSizeMode.TextFirst,
        _ => StickerSizeMode.Standard,
    };
}
