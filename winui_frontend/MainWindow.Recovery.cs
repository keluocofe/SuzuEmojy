using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SuzuEmojy.WinUI.Services;

namespace SuzuEmojy.WinUI;

public sealed partial class MainWindow
{
    private LibraryRecovery? _recovery;
    private LibraryRecovery Recovery => _recovery ??= new(_store.DataRoot,Runtime);

    private async Task ExpireRecoveryAsync()
    {
        try
        {
            if (!_browsing.ReadFailed && _browsing.RetentionDays is >0 and <=3650)
                await Recovery.ExpireAsync(_browsing.RetentionDays);
        }
        catch(Exception error) { ShowToast("无法整理过期记录 · "+error.Message); }
    }

    private async Task<ContentDialogResult> PromptAsync(string title,UIElement body,string primary,
        string secondary="",string close="取消")
    {
        if(_systemDialogOpen || _closed) return ContentDialogResult.None;
        var dialog=new ContentDialog
        {
            XamlRoot=Root.XamlRoot,Title=title,Content=body,RequestedTheme=Root.ActualTheme,
            PrimaryButtonText=primary,SecondaryButtonText=secondary,CloseButtonText=close,
            DefaultButton=ContentDialogButton.Close
        };
        HideStickerPreview();
#if SUZU_TEST
        if (_cancelTestDialog)
            dialog.Opened += async (_,_) => { ++_dialogsShown; await Task.Delay(180); dialog.Hide(); };
#endif
        _systemDialogOpen=true;
        try { return await dialog.ShowAsync(); }
        finally { _systemDialogOpen=false; }
    }

    private static TextBlock Note(string value) => new() { Text=value,TextWrapping=TextWrapping.Wrap };
    private async Task RestoreRecoveryAsync(string id)
    {
        var restored=await Recovery.RestoreAsync(id);
        _favorites.UnionWith(restored);
        await ReloadLibraryAsync(false,null,null,false);
        if(_managerSimilarityOpen) RefreshSimilarityGroupsAfterDelete();
    }

    private static string ActionName(RecoveryEntry entry) => entry.Action switch
    {
        "move"=>"移动分类","add_tags"=>"添加标签","remove_tags"=>"移除标签",
        "remove_category"=>"删除分类夹 "+entry.Category,_=>"删除图片"
    };

    private async Task OpenRecoveryAsync()
    {
        if(_systemDialogOpen || _operationOpen) return;
        try
        {
            await ExpireRecoveryAsync();
            while(!_closed)
            {
                var rows=await Recovery.ListAsync();
                var body=new StackPanel { Spacing=12 };
                var days=new ComboBox { Header="保留期限 · 从管理记录中应用", HorizontalAlignment=HorizontalAlignment.Stretch };
                int[] choices=[7,30,90,365,0];
                foreach(var n in choices) days.Items.Add(n==0 ? "永久保留" : n+" 天");
                days.SelectedIndex=Array.IndexOf(choices,_browsing.RetentionDays);
                body.Children.Add(days);
                var list=new ListView { SelectionMode=ListViewSelectionMode.Single, MaxHeight=230 };
                foreach(var row in rows)
                {
                    string names=string.Join("、",row.Names.Take(3))+(row.Names.Length>3?"…":"");
                    var item=new ListViewItem { Content=Note($"{row.Created.LocalDateTime:MM-dd HH:mm}   {ActionName(row)} · {row.Names.Length} 张\n{names}") };
                    ToolTipService.SetToolTip(item,string.Join("\n",row.Names.Take(20)));
                    list.Items.Add(item);
                }
                if(rows.Length>0) { list.SelectedIndex=0; body.Children.Add(list); }
                else body.Children.Add(Note("暂无可恢复的图片或可撤销的批量操作。"));
                body.Children.Add(Note("选中一条记录可恢复图片或撤销操作。删除记录会同时清除对应备份。"));
                var answer=await PromptAsync("回收站与撤销",body,rows.Length==0?"":"恢复 / 撤销","管理记录","关闭");
                if(answer==ContentDialogResult.None) return;
                int index=list.SelectedIndex;
                if(answer==ContentDialogResult.Primary)
                {
                    if(index<0) continue;
                    await RestoreRecoveryAsync(rows[index].Id);
                    ShowToast(rows[index].IsUndo ? "已撤销" : "已从回收站恢复");
                    return;
                }
                var actions=new StackPanel { Spacing=10 };
                var options=new ComboBox { Header="选择操作", HorizontalAlignment=HorizontalAlignment.Stretch };
                options.Items.Add("应用保留期限 · "+days.SelectedItem);
                if(index>=0) options.Items.Add("永久删除所选记录和备份");
                if(rows.Length>0) options.Items.Add("清空全部记录和备份");
                options.SelectedIndex=0;
                actions.Children.Add(options);
                actions.Children.Add(Note("应用期限会立即清除超过新期限的备份。永久清除后无法恢复。"));
                if(await PromptAsync("管理回收站",actions,"确认应用")!=ContentDialogResult.Primary) continue;
                if(options.SelectedIndex==0 && days.SelectedIndex>=0)
                {
                    _browsing.RetentionDays=choices[days.SelectedIndex];
                    _browsing.Save(_store.DataRoot);
                    await ExpireRecoveryAsync();
                }
                else if(options.SelectedIndex==1 && index>=0) await Recovery.PurgeAsync(rows[index].Id);
                else if(options.SelectedIndex>0) await Recovery.PurgeAsync();
            }
        }
        catch(Exception error) { ShowToast("无法处理这条记录 · "+error.Message); }
    }
}
