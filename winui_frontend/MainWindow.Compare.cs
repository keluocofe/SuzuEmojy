using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SuzuEmojy.Windows;
using Windows.ApplicationModel.DataTransfer;
using Path = System.IO.Path;

namespace SuzuEmojy.WinUI;

public sealed partial class MainWindow
{
    private Task<LibraryResult> ReferenceMatchesAsync(string path,CancellationToken token) =>
        Task.Run(()=>LibrarySimilarity.TryRun(_store.DataRoot,new LibraryCommand("similarity",Threshold:10),
            token,new RuntimeProgressSink(OnOperationProgress),referencePath:path)!,token);

    private async Task SearchByImageAsync(Sticker? source)
    {
        if (_systemDialogOpen || _operationOpen || _closed) return;
        string? temp=null;
        try
        {
            string? path=source?.Path;
            if(path==null)
            {
                var data=await ReadClipboardImagesAsync(Clipboard.GetContent());
                temp=data.TempBitmap;
                path=temp ?? data.Paths.FirstOrDefault();
            }
            if(string.IsNullOrEmpty(path)) { ShowToast("请先复制一张图片或图片文件。"); return; }
            ShowOperation("以图搜图","正在本地匹配图片…");
            LibraryResult outcome;
            try { outcome=await ReferenceMatchesAsync(path,_operationCts!.Token); }
            finally { _operationRunning=false; CloseOperation(); }
            if(outcome.SimilarityGroups is not {Length:>0} groups)
            {
                ShowToast("没有找到相似版本。"+(outcome.Failed>0 ? $"有 {outcome.Failed} 张无法读取。" : ""));
                return;
            }
            await CompareGroupAsync(groups[0],source==null);
        }
        catch(OperationCanceledException) { ShowToast("已取消查找"); }
        catch(Exception ex) { ShowToast("查找失败 · "+ex.Message); }
        finally { if(temp!=null) { try { File.Delete(temp); } catch(IOException) {} } }
    }

    private static double DetailScore(string path)
    {
        // Measure local luminance contrast on a bounded preview. Show this separately
        // from resolution so a small high-contrast sticker is not called HD.
        var source=MediaThumbnail.Load(path,512);
        if(source==null) return 0;
        var gray=new System.Windows.Media.Imaging.FormatConvertedBitmap(source,
            System.Windows.Media.PixelFormats.Gray8,null,0);
        int width=gray.PixelWidth,height=gray.PixelHeight;
        if(width<3 || height<3) return 0;
        var pixels=new byte[checked(width*height)];
        gray.CopyPixels(pixels,width,0);
        double sum=0;
        for(int y=1;y<height-1;y++)
            for(int x=1;x<width-1;x++)
            {
                int i=y*width+x;
                double delta=4*pixels[i]-pixels[i-1]-pixels[i+1]-pixels[i-width]-pixels[i+width];
                sum+=delta*delta;
            }
        return Math.Round(Math.Sqrt(sum/((width-2d)*(height-2d))),1);
    }

    private static double Quality(SimilarityImage item,double detail) =>
        Math.Sqrt((double)item.Width*item.Height)*(1+Math.Min(detail,80)/160);

    private async Task CompareGroupAsync(SimilarityImage[] group,bool external)
    {
        if(_systemDialogOpen || _operationOpen || group.Length<2) return;
        try
        {
            int first=0,second=1;
            while(!_closed)
            {
                var left=group[first]; var right=group[second];
                var metrics=await Task.Run(()=>(a:DetailScore(left.Path),b:DetailScore(right.Path)));
                bool keepRight=Quality(right,metrics.b)>Quality(left,metrics.a);
                var stack=new StackPanel { Spacing=8 };
                var row=new StackPanel { Orientation=Orientation.Horizontal,Spacing=10 };
                async Task<StackPanel> Side(SimilarityImage file,double detail,string name)
                {
                    var side=new StackPanel { Width=210,Spacing=6 };
                    var bitmap=await _thumbnails.LoadAsync(file.Path,800);
                    var pic=new Image { Source=bitmap,Stretch=Stretch.Uniform,Height=184,Width=206 };
                    var zoom=new ScrollViewer { Content=pic,ZoomMode=ZoomMode.Enabled,Height=188,MaxZoomFactor=4,
                        HorizontalScrollMode=ScrollMode.Enabled,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto };
                    pic.DoubleTapped+=(_,_)=>zoom.ChangeView(0,0,zoom.ZoomFactor>1 ? 1 : 2,true);
                    side.Children.Add(zoom);
                    side.Children.Add(Note($"{name}   {file.Width} × {file.Height}\n清晰度 {detail:F1}   ·   {file.Size/1024d:F1} KB"));
                    return side;
                }
                row.Children.Add(await Side(left,metrics.a,external?"参考图":"左图"));
                row.Children.Add(await Side(right,metrics.b,"右图"));
                stack.Children.Add(row);
                stack.Children.Add(Note($"建议保留{(keepRight?"右":"左")}图 · 综合像素和边缘清晰度估算，双击放大"));
                var choose=new StackPanel { Orientation=Orientation.Horizontal,Spacing=8 };
                ComboBox Choices(int index)
                {
                    var box=new ComboBox { Width=210 };
                    for(int i=0;i<group.Length;i++) box.Items.Add(i==0 && external ? "剪贴板" : Path.GetFileName(group[i].Path));
                    box.SelectedIndex=index;
                    return box;
                }
                var a=Choices(first); var b=Choices(second);
                a.IsEnabled=!external;
                choose.Children.Add(a); choose.Children.Add(b);
                stack.Children.Add(choose);
                if(group.Length>2) stack.Children.Add(Note("选择其他文件后点更新对比。"));
                var result=await PromptAsync($"相似版本 · {group.Length-1} 个候选",stack,
                    external ? "在图库中查看" : "选择保留版本",group.Length>2 ? "更新对比" : "");
                if(result==ContentDialogResult.None) return;
                if(a.SelectedIndex==b.SelectedIndex) { ShowToast("请选两个不同的版本"); continue; }
                if(a.SelectedIndex!=first || b.SelectedIndex!=second || result==ContentDialogResult.Secondary)
                { first=a.SelectedIndex; second=b.SelectedIndex; continue; }
                if(external)
                {
                    if(!IsManagerOpen) OpenManagerScope(ManagerAllScope);
                    GlobalSearch_Click(this,new RoutedEventArgs());
                    SetSearch(Path.GetFileName(right.Path));
                    return;
                }
                var options=new StackPanel { Spacing=10 };
                var winner=new ComboBox { Header="保留版本",HorizontalAlignment=HorizontalAlignment.Stretch };
                winner.Items.Add("左图 · "+Path.GetFileName(left.Path));
                winner.Items.Add("右图 · "+Path.GetFileName(right.Path));
                winner.SelectedIndex=keepRight?1:0;
                options.Children.Add(winner);
                var merge=new CheckBox { Content="合并另一张的标签、分类与收藏",IsChecked=true };
                var remove=new CheckBox { Content="将另一张移至回收站",IsChecked=false };
                options.Children.Add(merge);
                options.Children.Add(remove);
                options.Children.Add(Note("只处理这两张图片。未勾选移至回收站时保留两张。"));
                if(await PromptAsync("确认处理",options,"确认")!=ContentDialogResult.Primary) return;
                if(merge.IsChecked!=true && remove.IsChecked!=true) return;
                await MergeVersionsAsync(group[winner.SelectedIndex==1?second:first].Path,
                    group[winner.SelectedIndex==1?first:second].Path,merge.IsChecked==true,remove.IsChecked==true);
                return;
            }
        }
        catch(Exception e) { ShowToast("对比失败 · "+e.Message); }
    }

    private async Task MergeVersionsAsync(string keepPath,string otherPath,bool merge,bool remove)
    {
        if(_operationOpen || keepPath.Equals(otherPath,StringComparison.OrdinalIgnoreCase)) return;
        var snapshot=await _store.LoadAsync();
        var keep=snapshot.Images.Single(i=>i.Path==keepPath);
        var other=snapshot.Images.Single(i=>i.Path==otherPath);
        if(merge)
        {
            if(!string.IsNullOrWhiteSpace(other.Keywords))
                await RunLibraryEditAsync(new LibraryCommand("add_tags",Paths:[keep.Path],Value:other.Keywords));
            foreach(var category in other.Categories.Except(keep.Categories))
                await RunLibraryEditAsync(new LibraryCommand("add",Paths:[keep.Path],Value:category));
            if(_favorites.Contains(other.Name) && _favorites.Add(keep.Name) && SavePreferences() is string error)
                throw new IOException(error);
        }
        if(remove)
        {
            await DeleteSingleStickerAsync(other);
            if(File.Exists(other.Path)) return;
            if(_managerSimilarityOpen) RefreshSimilarityGroupsAfterDelete();
        }
        else await ReloadLibraryAsync(false,keep.Path,null,false);
        ShowToast(remove ? "已保留所选版本，另一张已移至回收站" : "已合并，原图均已保留");
    }
}
