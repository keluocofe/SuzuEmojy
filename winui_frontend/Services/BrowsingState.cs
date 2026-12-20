using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace SuzuEmojy.WinUI.Services;

// WinUI-only preferences live beside the library, never in the shared metadata tables.
internal sealed class BrowsingState
{
    public Dictionary<string,int> Counts { get; init; } = new();
    public bool LocalTagsEnabled { get; set; }
    public int RetentionDays { get; set; } = 30;
    public List<string> History { get; init; } = new();
    public List<string> Rules { get; init; } = new();
    public HashSet<string> Pins { get; init; } = new();
    internal bool ReadFailed { get; private init; }
    private const string FileName="winui-browsing.json";

    internal static BrowsingState Read(string directory)
    {
        try
        {
            var state=JsonSerializer.Deserialize<BrowsingState>(File.ReadAllBytes(Path.Combine(directory, FileName)));
            if (state is { Counts:not null, History:not null, Rules:not null, Pins:not null, RetentionDays:0 or 7 or 30 or 90 or 365 }) return state;
        }
        catch (FileNotFoundException) { return new(); }
        catch (DirectoryNotFoundException) { return new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        return new() { RetentionDays=0,ReadFailed=true };
    }

    internal void Save(string directory)
    {
        if (ReadFailed) throw new IOException("使用偏好未能读取，已保留原文件。");
        var path=Path.Combine(directory,FileName);
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using (var stream=new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
            {
                JsonSerializer.Serialize(stream,this);
                stream.Flush(true);
            }
            File.Move(temp,path,true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
