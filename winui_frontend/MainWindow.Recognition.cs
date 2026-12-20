using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SuzuEmojy.Windows;
using SuzuEmojy.WinUI.Services;

namespace SuzuEmojy.WinUI;

public sealed partial class MainWindow
{
    private readonly record struct ImageRevision(long Size,DateTime Modified)
    {
        internal static ImageRevision Read(string path)
        {
            var file=new FileInfo(path);
            return file.Exists ? new(file.Length,file.LastWriteTimeUtc) : new(-1,default);
        }
    }
    private sealed record TagProposal(string Path,string Text,string Source)
    {
        public ImageRevision Revision { get; init; }=ImageRevision.Read(Path);
    }
    private const string LocalExplanation="仅在本机运行。使用已标注的表情学习人物、动作和情绪等标签，只向外观相近的图片推荐已有标签。至少需要 3 张已标记的图片，陌生角色或没有足够相似样例时可能没有建议。";
    private async Task RecognizeTextAsync(Sticker item)
    {
        if(_operationOpen || _systemDialogOpen) return;
        try
        {
            ShowOperation("识别图中文字","使用 Windows 本地文字识别…");
            var original=ImageRevision.Read(item.Path);
            StickerOcrResult result;
            try { result=await StickerOcr.RecognizeAsync(item.Path,_operationCts!.Token); }
            finally { _operationRunning=false; CloseOperation(); }
            if(!string.IsNullOrEmpty(result.Error)) { ShowToast(result.Error); return; }
            if(result.Tags.Length==0) { ShowToast("没有识别到文字，标签保持不变。"); return; }
            await ReviewTagsAsync("图中文字",[new TagProposal(item.Path,string.Join(" ",result.Tags),"Windows OCR") { Revision=original }],
                "识别结果可编辑。确认后只追加下方选中的文字。");
        }
        catch(OperationCanceledException) { ShowToast("已取消文字识别"); }
        catch(Exception error) { ShowToast("文字识别失败 · "+error.Message); }
    }

    private async Task SuggestLocalTagsAsync()
    {
        if(_snapshot==null || _operationOpen || _systemDialogOpen) return;
        try
        {
            var choice=await PromptAsync("本地 AI 标签",Note(LocalExplanation+"\n\n仅检查没有标签的图片。分数代表相似程度，确认前不会修改图库。"),
                _browsing.LocalTagsEnabled?"生成建议":"启用并生成建议",_browsing.LocalTagsEnabled?"停用":"");
            if(choice==ContentDialogResult.None) return;
            _browsing.LocalTagsEnabled=choice==ContentDialogResult.Primary;
            _browsing.Save(_store.DataRoot);
            if(!_browsing.LocalTagsEnabled) { ShowToast("已停用本地 AI 标签"); return; }
            var images=_snapshot.Images;
            var untagged=images.Where(s=>string.IsNullOrWhiteSpace(s.Keywords)).ToArray();
            int start=0;
            if(untagged.Length>128)
            {
                var page=new ComboBox { Header="未标记图片 · 选择本次处理范围",HorizontalAlignment=HorizontalAlignment.Stretch };
                for(int i=0;i<untagged.Length;i+=128) page.Items.Add($"{i+1} – {Math.Min(i+128,untagged.Length)} / {untagged.Length}");
                page.SelectedIndex=0;
                if(await PromptAsync("分批检查",page,"开始")!=ContentDialogResult.Primary) return;
                start=page.SelectedIndex*128;
            }
            var batch=images.Where(s=>!string.IsNullOrWhiteSpace(s.Keywords)).Concat(untagged.Skip(start).Take(128)).ToArray();
            ShowOperation("本地 AI 标签","正在读取本地样例…");
            var revisions=batch.Where(i=>string.IsNullOrWhiteSpace(i.Keywords))
                .ToDictionary(i=>i.Path,i=>ImageRevision.Read(i.Path));
            LocalTagResult result;
            try
            {
                var progress=new Progress<int>(p=>{ if(_operationRunning) OperationMessage.Text=$"正在本地匹配 · {p}%"; });
                result=await LocalTagModel.SuggestAsync(batch,_operationCts!.Token,progress);
            }
            finally { _operationRunning=false; CloseOperation(); }
            string summary=$"参考 {result.TrainingCount} 张 · 检查 {result.Examined} 张 · 跳过 {result.Skipped} 张\n"+result.Note;
            if(result.Suggestions.Length==0) { await PromptAsync("没有可用建议",Note(summary),"","","关闭"); return; }
            await ReviewTagsAsync("核对标签建议",result.Suggestions.Select(s=>
                new TagProposal(s.Path,string.Join(" ",s.Tags),$"相似度 {s.Confidence:F2}") { Revision=revisions[s.Path] }).ToArray(),summary);
        }
        catch(OperationCanceledException) { ShowToast("已取消本地标签建议"); }
        catch(Exception error) { ShowToast("生成标签建议失败 · "+error.Message); }
    }

    private async Task ReviewTagsAsync(string title,TagProposal[] proposals,string summary)
    {
        var rows=new StackPanel { Spacing=10 };
        var fields=new List<(CheckBox Include,TextBox Input,TagProposal Proposal)>();
        foreach(var proposal in proposals)
        {
            var row=new StackPanel { Orientation=Orientation.Horizontal,Spacing=8 };
            var check=new CheckBox { IsChecked=true,MinWidth=28,Width=28 };
            var image=new Image { Width=68,Height=64,Stretch=Stretch.Uniform };
            var label=Path.GetFileName(proposal.Path);
            var edit=new TextBox { Width=286,Header=proposal.Source+" · "+label,Text=proposal.Text,TextWrapping=TextWrapping.Wrap };
            fields.Add((check,edit,proposal));
            row.Children.Add(check);
            row.Children.Add(image);
            row.Children.Add(edit);
            rows.Children.Add(row);
            image.Source=await _thumbnails.LoadAsync(proposal.Path,120);
        }
        var content=new StackPanel { Spacing=10 };
        content.Children.Add(Note(summary));
        content.Children.Add(new ScrollViewer { Content=rows,MaxHeight=Math.Max(100,Math.Min(320,PanelHost.ActualHeight-300)) });
        var result=await PromptAsync(title,content,"追加选中标签");
        var selected=fields.Where(f=>f.Include.IsChecked==true && !string.IsNullOrWhiteSpace(f.Input.Text))
            .Select(f=>f.Proposal with { Text=f.Input.Text.Trim() }).ToArray();
        await ApplySuggestionsAsync(selected,result==ContentDialogResult.Primary);
    }

    private async Task ApplySuggestionsAsync(TagProposal[] proposals,bool confirmed)
    {
        if(!confirmed || proposals.Length==0) return;
        var previous=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        int skipped=0;
        ShowOperation("追加标签","保留已有标签…");
        var token=_operationCts!.Token;
        string status="";
        try
        {
            var before=(await _store.LoadAsync(token)).Images.ToDictionary(i=>i.Path,StringComparer.OrdinalIgnoreCase);
            foreach(var batch in proposals.GroupBy(p=>p.Text))
            {
                token.ThrowIfCancellationRequested();
                var paths=new List<string>();
                var handles=new List<FileStream>();
                try
                {
                    foreach(var p in batch)
                    {
                        if(!before.TryGetValue(p.Path,out var item) || ImageRevision.Read(p.Path)!=p.Revision)
                        { skipped++; continue; }
                        handles.Add(File.Open(p.Path,FileMode.Open,FileAccess.Read,FileShare.Read));
                        if(ImageRevision.Read(p.Path)!=p.Revision) { skipped++; continue; }
                        paths.Add(p.Path);
                        previous[p.Path]=item.Keywords;
                    }
                    if(paths.Count==0) continue;
                    var command=new LibraryCommand("add_tags",Paths:paths.ToArray(),Value:batch.Key);
                    var (result,_)=await Recovery.RunAsync(command,_favorites,false,token);
                    if(result.Error!=null || result.Failed>0) throw new IOException(result.Error ?? "部分标签写入失败");
                }
                finally { foreach(var handle in handles) handle.Dispose(); }
            }
        }
        catch(OperationCanceledException) { status="已停止。"; }
        catch(Exception error) { status="写入失败 · "+error.Message; }
        finally { _operationRunning=false; CloseOperation(); }
        await ReloadLibraryAsync(false,null,null,false);
        int changed=_snapshot?.Images.Count(s=>previous.TryGetValue(s.Path,out var old) && s.Keywords!=old) ?? 0;
        ShowToast($"已更新 {changed} 张。"+(skipped>0 ? $"跳过已变化的 {skipped} 张。":"")+status);
    }
}
