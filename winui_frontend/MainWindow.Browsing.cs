using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using SuzuEmojy.Windows;
using SuzuEmojy.WinUI.Services;
using Windows.System;

namespace SuzuEmojy.WinUI;

public sealed partial class MainWindow
{
    private readonly StickerSearch _search=new();
    private const string SmartPrefix="\u001f智能/";
    private static readonly string[] BuiltInFolders=["最近使用","最近添加","高频使用","未分类","无标签","动图"];
    private bool _iconsOnly;
    private Grid? _categoryIcons;
    private string ScopeTitle => _managerScope.StartsWith(SmartPrefix,StringComparison.Ordinal)
        ? _managerScope[SmartPrefix.Length..] : _managerScope;

    private IEnumerable<Sticker> SearchItems(IEnumerable<Sticker> source,string query,bool fileNames)
    {
        if(string.IsNullOrWhiteSpace(query)) return source;
        var order=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        if (_snapshot!=null)
            foreach(var name in _snapshot.Recent.Take(_snapshot.RecentLimit)) order.TryAdd(name,order.Count);
        return source.Where(s=>_search.Matches(s.Keywords,query,fileNames ? s.Name : null))
            .OrderByDescending(Uses).ThenBy(s=>order.GetValueOrDefault(s.Name,int.MaxValue));
    }

    private void RememberSearch(string? query)
    {
        string value=query?.Trim() ?? "";
        if(value.Length is 0 or > 120 || _browsing.History.FirstOrDefault()==value) return;
        _browsing.History.Remove(value);
        _browsing.History.Insert(0,value);
        if(_browsing.History.Count>12) _browsing.History.RemoveRange(12,_browsing.History.Count-12);
        SaveBrowsing();
    }
    private void ManagerSearch_LostFocus(object sender,RoutedEventArgs args)
    {
        if(!_managerSearchComposing) RememberSearch(_managerSearch);
    }
    private IEnumerable<string> Completions(string query)
    {
        var term=query.Split(' ',StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
        if(string.IsNullOrWhiteSpace(term) || _snapshot==null) return [];
        return _snapshot.Images.SelectMany(s=>s.Keywords.Split([' ','，',',','\t'],StringSplitOptions.RemoveEmptyEntries))
            .Distinct(StringComparer.OrdinalIgnoreCase).Where(t=>t!=term && _search.Matches(t,term)).Take(6);
    }
    private void SetSearch(string value)
    {
        ManagerSearchBox.Text=value;
        ManagerSearchBox.SelectionStart=value.Length;
        ManagerSearchBox.Focus(FocusState.Programmatic);
    }
    private void Suggestions_Click(object sender,RoutedEventArgs args)
    {
        if(_managerSearchComposing) return;
        var menu=CreateMenu();
        string prefix=_managerSearch[..(_managerSearch.LastIndexOf(' ')+1)];
        foreach(string match in Completions(_managerSearch))
            menu.Items.Add(CreateMenuItem("补全 · "+match,()=>SetSearch(prefix+match)));
        if(menu.Items.Count>0) menu.Items.Add(new MenuFlyoutSeparator());
        foreach(var previous in _browsing.History.Take(8))
            menu.Items.Add(CreateMenuItem(previous,()=>SetSearch(previous)));
        if(_browsing.History.Count>0)
            menu.Items.Add(CreateMenuItem("清空搜索历史",()=>{_browsing.History.Clear(); SaveBrowsing();}));
        if(menu.Items.Count==0) menu.Items.Add(new MenuFlyoutItem { Text="输入标签可查看补全建议",IsEnabled=false });
        menu.ShowAt(SuggestButton);
    }
    private void GlobalSearch_Click(object sender,RoutedEventArgs args)
    {
        _managerFilter=ManagerFilter.All;
        SelectManagerScope(ManagerAllScope);
    }

    private static string[] RuleTerms(string rule) =>
        rule.Split(['或','|',' ','，',','],StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    private IEnumerable<Sticker> SmartItems(string rule,IEnumerable<Sticker> all)
    {
        var terms=RuleTerms(rule);
        return rule switch
        {
            "最近使用"=>RecentItems(),
            "最近添加"=>all.OrderByDescending(s=>File.GetCreationTimeUtc(s.Path)).Take(30),
            "高频使用"=>all.Where(s=>Uses(s)>0).OrderByDescending(Uses).Take(30),
            "未分类"=>all.Where(s=>s.Categories.Length==0),
            "无标签"=>all.Where(s=>string.IsNullOrWhiteSpace(s.Keywords)),
            "动图"=>all.Where(s=>s.Animated),
            _=>all.Where(s=>terms.Any(t=>_search.Matches(s.Keywords,t)))
        };
    }
    private void OpenSmartFolder(string rule)
    {
        ManagerSearchBox.Text="";
        _managerSearch="";
        _managerFilter=ManagerFilter.All;
        SelectManagerScope(SmartPrefix+rule);
    }
    private void AddRule(string text)
    {
        var terms=RuleTerms(text);
        if(terms.Length==0 || text.Length>80) { ShowToast("请输入不超过 80 字的标签，例如 开心或大笑"); return; }
        string rule=string.Join("或",terms);
        if(!BuiltInFolders.Contains(rule) && !_browsing.Rules.Contains(rule))
        { _browsing.Rules.Add(rule); SaveBrowsing(); }
        OpenSmartFolder(rule);
    }
    private void SmartFolders_Click(object sender,RoutedEventArgs args)
    {
        var menu=CreateMenu();
        foreach(var rule in BuiltInFolders.Concat(_browsing.Rules))
            menu.Items.Add(CreateMenuItem(rule,()=>OpenSmartFolder(rule)));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(CreateMenuItem("用搜索词新建规则 · 任一标签",()=>AddRule(_managerSearch)));
        if(_browsing.Rules.Count>0)
        {
            var remove=new MenuFlyoutSubItem { Text="移除自定义规则" };
            foreach(var rule in _browsing.Rules)
                remove.Items.Add(CreateMenuItem(rule,()=>{
                    _browsing.Rules.Remove(rule); SaveBrowsing();
                    if(_managerScope==SmartPrefix+rule) SelectManagerScope(ManagerAllScope);
                }));
            menu.Items.Add(remove);
        }
        menu.ShowAt(SmartButton);
    }

    private void UpdateScopeSummary()
    {
        GallerySummary.Text=$"{ScopeTitle}   ·   {_managerItems.Count} 张" +
            (_managerFilter==ManagerFilter.All ? "" : "   ·   "+FilterLabel(_managerFilter))+
            (_managerSearch.Length>0 ? "   ·   搜索中" : "");
        ToolTipService.SetToolTip(GallerySummary,GallerySummary.Text);
        SuggestButton.Content=_managerSearch.Length==0 ? "搜索历史" : "标签补全";
        GlobalSearchButton.Visibility=_managerItems.Count==0 && (_managerScope!=ManagerAllScope || _managerFilter!=ManagerFilter.All)
            ? Visibility.Visible : Visibility.Collapsed;
    }
    private IEnumerable<Category> OrderedCategories() => (_snapshot?.Categories ?? [])
        .OrderByDescending(c=>_browsing.Pins.Contains(c.Name));
    private void TogglePin(string name)
    {
        if(!_browsing.Pins.Remove(name)) _browsing.Pins.Add(name);
        SaveBrowsing();
        _tabNames.Clear();
        _tabNames.AddRange(OrderedCategories().Select(c=>c.Name).Where(n=>n!="全部"));
        _tabNames.Add("全部");
        BuildTabs();
        RefreshManagerSidebar();
    }
    private async void SidebarMode_Click(object sender,RoutedEventArgs args) =>
        await SaveRuntimeSettingsAsync(new() { ["sidebar_is_grid_mode"]=!_iconsOnly });

    private void AddSidebarIcon(Border item,FrameworkElement icon)
    {
        var panel=_categoryIcons!;
        int n=panel.Children.Count;
        if(n%3==0) panel.RowDefinitions.Add(new RowDefinition { Height=new GridLength(48) });
        Grid.SetColumn(item,n%3);
        Grid.SetRow(item,n/3);
        item.Padding=new Thickness(2);
        item.Margin=new Thickness(2);
        if(item.Child is Grid old) old.Children.Remove(icon);
        icon.HorizontalAlignment=HorizontalAlignment.Center;
        item.Child=icon;
        panel.Children.Add(item);
    }

    private void ScrollSettings_Click(object sender,RoutedEventArgs args)
    {
        var target=(string)((Button)sender).Tag switch
        {
            "General"=>GeneralSection,"Style"=>StyleSection,"Hotkeys"=>HotkeysSection,"Import"=>ImportSection,_=>LibrarySection
        };
        target.StartBringIntoView(new BringIntoViewOptions { AnimationDesired=!_disableAnimations,VerticalAlignmentRatio=0 });
    }

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _zoomSave;
    private void ZoomGallery(object sender,PointerRoutedEventArgs args)
    {
        if(!IsKeyDown(VirtualKey.Control) || _operationOpen) return;
        args.Handled=true;
        int delta=args.GetCurrentPoint(ManagerGalleryScroll).Properties.MouseWheelDelta;
        ResizeThumbnails(Math.Sign(delta));
    }
    private void ResizeThumbnails(int steps)
    {
        _thumbnailSize=Math.Clamp(_thumbnailSize+steps*16,40,300);
        _managerGridView=true;
        HideStickerPreview();
        RefreshManagerGallery(false);
        UpdateManagerToolbar();
        SettingsThumbnailSizeBox.Text=_thumbnailSize.ToString();
        if(_zoomSave==null)
        {
            _zoomSave=DispatcherQueue.CreateTimer();
            _zoomSave.Interval=TimeSpan.FromMilliseconds(250);
            _zoomSave.IsRepeating=false;
            _zoomSave.Tick+=async (_,_)=>await SaveRuntimeSettingsAsync(new() { ["thumbnail_size"]=_thumbnailSize });
        }
        _zoomSave.Stop();
        _zoomSave.Start();
    }
}
