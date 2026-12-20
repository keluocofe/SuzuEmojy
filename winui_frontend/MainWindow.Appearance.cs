using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SuzuEmojy.Windows;
using SuzuEmojy.WinUI.Native;
using Windows.Foundation;
using Windows.UI;

namespace SuzuEmojy.WinUI;

public sealed partial class MainWindow
{
    private bool _pinWindow, _disableAnimations, _sidebarTips;
    private int _thumbnailSize, _previewSize, _previewDelay;
    private CancellationTokenSource? _hover;
    private Border? _zoomPreview;

    private void ReadRuntimeOptions(Dictionary<string, JsonElement> source)
    {
        _iconsOnly=ConfigFlag(source,"sidebar_is_grid_mode",false);
        _pinWindow = ConfigFlag(source, "always_on_top", true);
        _disableAnimations = ConfigFlag(source, "disable_animations", false);
        _sidebarTips = ConfigFlag(source, "show_sidebar_tooltip", true);
        _thumbnailSize = Math.Clamp(ConfigNumber(source,"thumbnail_size",120),40,300);
        _previewSize = Math.Clamp(ConfigNumber(source,"preview_size",320),80,800);
        _previewDelay = Math.Clamp(ConfigNumber(source,"preview_delay",500),0,5000);
        _fontFamily = ConfigFlag(source,"use_system_font",false) ? new FontFamily("Segoe UI Variable") : UiFontFamily;
        Root.RequestedTheme = ConfigString(source,"appearance_mode","system") switch
        {
            "light" => ElementTheme.Light, "dark" => ElementTheme.Dark, _ => ElementTheme.Default
        };
    }

    private void ApplyPinning()
    {
        if (_hwnd == IntPtr.Zero || _closed) return;
        if (AppWindow.Presenter is OverlappedPresenter p && p.IsAlwaysOnTop != _pinWindow)
            p.IsAlwaysOnTop = _pinWindow;
        NativeMethods.SetWindowPos(_hwnd,new IntPtr(_pinWindow ? -1 : -2),0,0,0,0,
            NativeMethods.SwpNoMove | NativeMethods.SwpNoSize | NativeMethods.SwpNoActivate);
    }

    private void ApplyVisualOptions()
    {
        bool dark = Root.ActualTheme == ElementTheme.Dark;
        if (Root.Resources["BodyInkBrush"] is SolidColorBrush body)
            body.Color = dark ? Color.FromArgb(255,255,234,240) : Color.FromArgb(255,90,60,66);
        if (Root.Resources["MutedRoseBrush"] is SolidColorBrush muted)
            muted.Color = dark ? Color.FromArgb(255,229,188,200) : Color.FromArgb(255,178,124,133);
        void Apply(DependencyObject item)
        {
            static bool Label(FontFamily? font) => font?.Source is "Microsoft YaHei UI" or "Segoe UI Variable";
            if (item is TextBlock label && Label(label.FontFamily)) label.FontFamily = _fontFamily;
            if (item is Control control && Label(control.FontFamily)) control.FontFamily = _fontFamily;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(item);i++) Apply(VisualTreeHelper.GetChild(item,i));
        }
        Apply(Root);
    }

    private void AttachStickerPreview(FrameworkElement card, Sticker item)
    {
        CancellationTokenSource? request = null;
        void Leave()
        {
            if (request is null || request != _hover) return;
            HideStickerPreview();
            request = null;
        }
        card.PointerEntered += async (_,e) =>
        {
            if (e.GetCurrentPoint(card).Properties.IsLeftButtonPressed || _operationOpen ||
                _menuOpen || _managerMultiSelect || _managerCategorySelect) return;
            HideStickerPreview();
            request = _hover = new CancellationTokenSource();
            await PreviewCardAsync(card, item, request.Token);
        };
        card.PointerExited += (_,_)=>Leave();
        card.PointerPressed += (_,_)=>Leave();
        card.Unloaded += (_,_)=>Leave();
    }

    private void HideStickerPreview()
    {
        _hover?.Cancel();
        _hover?.Dispose();
        _hover=null;
        if (_zoomPreview is not null) Root.Children.Remove(_zoomPreview);
        _zoomPreview=null;
    }

    private async Task PreviewCardAsync(FrameworkElement card, Sticker item, CancellationToken token)
    {
        try
        {
            await Task.Delay(_previewDelay,token);
            if (!card.IsLoaded || _menuOpen || _closed) return;
            var bitmap=await _thumbnails.LoadAsync(item.Path,_previewSize*2,token);
            if (bitmap==null || token.IsCancellationRequested || !card.IsLoaded || _menuOpen || _closed) return;
            var origin=card.TransformToVisual(Root).TransformPoint(new Point(0,0));
            double size=Math.Min(_previewSize,Root.ActualHeight-24);
            double x=origin.X+card.ActualWidth+10;
            if(x+size>Root.ActualWidth-10) x=origin.X-size-10;
            var surface=new Border
            {
                IsHitTestVisible=false,Width=size,Height=size,CornerRadius=new CornerRadius(16),Padding=new Thickness(10),
                BorderThickness=new Thickness(2),BorderBrush=_accentBrush,
                Background=new SolidColorBrush(Color.FromArgb(255,255,248,249)),
                HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,
                Margin=new Thickness(Math.Clamp(x,10,Root.ActualWidth-size-10),
                    Math.Clamp(origin.Y+(card.ActualHeight-size)/2,10,Root.ActualHeight-size-10),0,0),
                Child=new Image{Source=bitmap,Stretch=Stretch.Uniform}
            };
            Grid.SetColumnSpan(surface,2);
            Root.Children.Add(surface);
            _zoomPreview=surface;
            if (!_disableAnimations && item.Animated && token.CanBeCanceled)
                await _thumbnails.PlayPreviewAsync((Image)surface.Child,item.Path,_previewSize,token);
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { System.Diagnostics.Trace.TraceWarning("Preview: {0}",error.Message); }
    }
}
