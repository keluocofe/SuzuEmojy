using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Automation;
using SuzuEmojy.WinUI.Services;
using SuzuEmojy.WinUI.Native;
using SuzuEmojy.Windows;
using Windows.Graphics;
using Windows.System;
using Windows.UI;

namespace SuzuEmojy.WinUI;

public sealed partial class MainWindow
{
    private TrayIcon? _tray;
    private BrowsingState _browsing = new();
    private readonly List<CardVisual> _miniCards = new();
    private List<Sticker> _miniItems = new();
    private bool _mini, _miniComposing;
    private RectInt32 _fullBounds;
    private string _miniScope="recent";
    private int _miniIndex, _miniColumns=4;
    private double _miniSide=80;
    private readonly SolidColorBrush _miniPink = new(Color.FromArgb(255,255,211,221));
    private bool CanWake => _tray?.IsAvailable==true || _hotkeyStates.Values.Any(state=>state.Registered);

    private void HandleTray(string action)
    {
        if (_closed || _systemDialogOpen) return;
        if (action=="pause" && _tray!=null)
        {
            if (_recordingHotkeyKey!=null) CancelHotkeyRecording();
            _tray.Paused=!_tray.Paused;
            if (_tray.Paused)
            {
                UnregisterConfiguredHotkeys();
                foreach (string key in HotkeyKeys)
                    if (_hotkeyStates.TryGetValue(key,out var state))
                        _hotkeyStates[key]=state with { Registered=false };
                RefreshHotkeyRecorderUi();
                UpdateManagerLabels();
            }
            else RegisterConfiguredHotkeys();
            return;
        }
        if (action=="exit" && !_operationOpen && !_sendingSticker) { Close(); return; }
        if (_operationOpen || DialogLayer.Visibility==Visibility.Visible || _sendingSticker)
        {
            ShowPanelCore();
            ShowToast("请先完成当前操作。");
            return;
        }
        ClearPasteSession();
        if (action=="recent") { ShowMini(); return; }
        LeaveMini();
        ShowPanelCore();
        if (action=="manager") OpenManagerScope(ManagerAllScope);
        if (action=="import") _ = ImportLocalImagesAsync(false);
    }

    // All coordinates are physical pixels, including on displays left of the primary display.
    private static RectInt32 MiniBounds(RectInt32 work,int x,int y,int width,int height)
    {
        width=Math.Min(width,work.Width);
        height=Math.Min(height,work.Height);
        if (x+width+10>work.X+work.Width) x-=width+20;
        if (y+height+10>work.Y+work.Height) y-=height+20;
        return new RectInt32(Math.Clamp(x+10,work.X,work.X+work.Width-width),
            Math.Clamp(y+10,work.Y,work.Y+work.Height-height),width,height);
    }

    private void ShowMini()
    {
        if (_operationOpen || DialogLayer.Visibility==Visibility.Visible) { ShowPanelCore(); return; }
        if (IsManagerOpen) CloseManager();
        HideStickerPreview();
        if (!_mini)
        {
            _fullBounds=new RectInt32(AppWindow.Position.X,AppWindow.Position.Y,AppWindow.Size.Width,AppWindow.Size.Height);
            _mini=true;
        }
        _miniScope="recent";
        MiniSearch.Text="";
        MiniPanel.Visibility=Visibility.Visible;
        PanelScale.Visibility=Visibility.Collapsed;
        PlaceMini();
        ShowPanelCore();
        RefreshMini();
        DispatcherQueue.TryEnqueue(() => { if (_mini && !_closed) { RefreshMini(); FocusSearchSink(); } });
    }

    private void PlaceMini()
    {
        var settings=ReadConfigDocument();
        NativeMethods.GetCursorPos(out var cursor);
        var area=DisplayArea.GetFromPoint(new PointInt32(cursor.X,cursor.Y), DisplayAreaFallback.Primary);
        double scale=NativeMethods.GetDpiForWindow(_hwnd)/96d;
        int width=Math.Clamp(ConfigNumber(settings,"quick_panel_width",360),250,800);
        int height=Math.Clamp(ConfigNumber(settings,"quick_panel_height",480),150,1000);
        AppWindow.MoveAndResize(MiniBounds(area.WorkArea,cursor.X,cursor.Y,(int)Math.Round(width*scale),(int)Math.Round(height*scale)));
        MiniSearch.FontFamily=_fontFamily;
    }

    private void LeaveMini()
    {
        if (!_mini) return;
        _mini=false;
        _miniComposing=false;
        ClearCards(MiniHost,_miniCards);
        MiniPanel.Visibility=Visibility.Collapsed;
        PanelScale.Visibility=Visibility.Visible;
        AppWindow.MoveAndResize(_fullBounds);
    }

    private void MiniExpand(object sender,RoutedEventArgs args) { LeaveMini(); ShowPanelCore(); }
    private void MiniCompositionStarted(TextBox sender, TextCompositionStartedEventArgs args) => _miniComposing=true;
    private void MiniCompositionEnded(TextBox sender, TextCompositionEndedEventArgs args)
    {
        _miniComposing=false;
        RefreshMini();
    }
    private void MiniSearchChanged(object sender,TextChangedEventArgs args) { if (!_miniComposing) RefreshMini(); }
    private void MiniTab(object sender,RoutedEventArgs args)
    {
        _miniScope=(string)((Button)sender).Tag;
        MiniSearch.Text="";
        RefreshMini();
        FocusSearchSink();
    }

    private IEnumerable<Sticker> RecentItems()
    {
        if (_snapshot==null) return [];
        var items=_snapshot.Images.ToDictionary(s=>s.Name,StringComparer.OrdinalIgnoreCase);
        return _snapshot.Recent.Take(_snapshot.RecentLimit).Where(items.ContainsKey).Select(name=>items[name]);
    }

    private int Uses(Sticker sticker) => _browsing.Counts.GetValueOrDefault(sticker.Name);
    private void SaveBrowsing()
    {
        try { _browsing.Save(_store.DataRoot); }
        catch(Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { ShowToast("未能保存使用偏好 · "+ex.Message); }
    }

    private async Task RecordUseAsync(Sticker item)
    {
        try
        {
            var (result,_) = await Runtime.RunAsync(new LibraryCommand("recent",Paths:[item.Path],Limit:_snapshot?.RecentLimit ?? 30),false);
            if (_snapshot!=null && result.Recent!=null) _snapshot=_snapshot with { Recent=result.Recent };
            _browsing.Counts[item.Name]=Math.Min(Uses(item),int.MaxValue-1)+1;
            SaveBrowsing();
            if (_mini && !_closed) RefreshMini();
        }
        catch (Exception error) { if (!_closed) ShowToast("最近使用记录保存失败 · "+error.Message); }
    }

    private void RefreshMini()
    {
        if (!_mini || _snapshot==null || _closed) return;
        var query=MiniSearch.Text.Trim();
        IEnumerable<Sticker> all=_snapshot.Images;
        var recent=RecentItems().ToArray();
        _miniItems=(query.Length>0
            ? SearchItems(all,query,true)
            : _miniScope switch
            {
                "favorite"=>all.Where(s=>_favorites.Contains(s.Name)),
                "popular"=>all.Where(s=>Uses(s)>0).OrderByDescending(Uses).Take(_snapshot.RecentLimit),
                _=>recent.Length>0 ? recent : all.Take(_snapshot.RecentLimit)
            }).ToList();
        foreach(var tab in MiniTabs.Children.OfType<Button>())
            tab.Background=query.Length==0 && (string)tab.Tag==_miniScope ? _miniPink : _transparentBrush;
        MiniCount.Text=(query.Length>0 ? "全库 " : _miniScope=="recent" && recent.Length==0 ? "推荐 " : "")+_miniItems.Count;
        MiniEmpty.Text=query.Length>0 ? "没有找到匹配的表情" :
            _miniScope=="favorite" ? "右键表情加入收藏" : "发送后会显示在这里";
        MiniEmpty.Visibility=_miniItems.Count==0 ? Visibility.Visible : Visibility.Collapsed;
        ClearCards(MiniHost,_miniCards);
        var width=MiniScroll.ActualWidth>0 ? MiniScroll.ActualWidth : Math.Max(210,AppWindow.Size.Width*96d/NativeMethods.GetDpiForWindow(_hwnd)-24);
        _miniColumns=width>=410 ? 5 : 4;
        _miniSide=Math.Max(32,Math.Floor((width-5)/_miniColumns));
        MiniHost.Width=_miniSide*_miniColumns;
        MiniHost.Height=Math.Ceiling((double)_miniItems.Count/_miniColumns)*_miniSide;
        _miniIndex=0;
        MiniScroll.ChangeView(null,0,null,true);
        RefreshMiniViewport();
    }

    private void MiniScrolled(object sender, ScrollViewerViewChangedEventArgs args) => RefreshMiniViewport();
    private void RefreshMiniViewport()
    {
        if (!_mini || _closed) return;
        RealizeCards(MiniScroll,MiniHost,_miniCards,_miniItems.Count,_miniColumns,_miniSide,_miniSide,CreateMiniCard,LoadCardThumbnailAsync);
        foreach(var card in _miniCards)
            card.Outline.BorderBrush=card.Index==_miniIndex ? _accentBrush : _transparentBrush;
    }

    private CardVisual CreateMiniCard(int index)
    {
        var sticker=_miniItems[index];
        var image=new Image { Stretch=Stretch.Uniform };
        var root=new Grid{ Width=_miniSide-4,Height=_miniSide-4, Background=_transparentBrush };
        var outline=new Border{ CornerRadius=new CornerRadius(9),BorderThickness=new Thickness(2),
            Padding=new Thickness(3),Background=_whiteBrush,Child=image };
        root.Children.Add(outline);
        AutomationProperties.SetName(root,string.IsNullOrWhiteSpace(sticker.Keywords) ? sticker.Name : sticker.Keywords);
        ToolTipService.SetToolTip(root,sticker.Keywords);
        root.Tapped+=async (_,e)=>{ e.Handled=true; await InsertStickerAsync(sticker); };
        return new CardVisual(index,sticker,root,outline,image,new Viewbox());
    }

    private async void Mini_KeyDown(object sender,KeyRoutedEventArgs args)
    {
        if (_miniComposing || !_mini) return;
        if (args.Key is VirtualKey.Escape or VirtualKey.Enter or VirtualKey.Left or VirtualKey.Right or VirtualKey.Up or VirtualKey.Down)
        {
            if (MiniSearch.Text.Length>0 && args.Key is VirtualKey.Left or VirtualKey.Right) return;
            args.Handled=true;
            await MiniKeyAsync(args.Key);
        }
    }

    private async Task MiniKeyAsync(VirtualKey key)
    {
        if (key==VirtualKey.Escape) { HidePanel(); return; }
        if (_miniItems.Count==0) return;
        if (key==VirtualKey.Enter) { await InsertStickerAsync(_miniItems[_miniIndex]); return; }
        int delta=key switch { VirtualKey.Left=>-1,VirtualKey.Right=>1,VirtualKey.Up=>-_miniColumns,_=>_miniColumns };
        _miniIndex=Math.Clamp(_miniIndex+delta,0,_miniItems.Count-1);
        var top=_miniIndex/_miniColumns*_miniSide;
        if(top<MiniScroll.VerticalOffset) MiniScroll.ChangeView(null,top,null,true);
        else if(top+_miniSide>MiniScroll.VerticalOffset+MiniScroll.ViewportHeight)
            MiniScroll.ChangeView(null,top+_miniSide-MiniScroll.ViewportHeight,null,true);
        RefreshMiniViewport();
    }
}
