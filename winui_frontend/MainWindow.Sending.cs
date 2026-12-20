using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SuzuEmojy.Windows;
using SuzuEmojy.Windows.Desktop;
using SuzuEmojy.WinUI.Native;
using SuzuEmojy.WinUI.Services;
using Windows.Graphics;
using Windows.UI;
using WinRT.Interop;
using Path = System.IO.Path;

namespace SuzuEmojy.WinUI;

public sealed partial class MainWindow
{
    [DllImport("user32.dll")] private static extern IntPtr GetClipboardOwner();
    private readonly AutoPaste _handoff = new(new WindowsInput(), TimeProvider.System);
    private PasteTarget? _pasteTarget;
    private bool _sendingSticker;
    private int _pasteGeneration;

    private void ClearPasteSession()
    {
        ++_pasteGeneration;
        _handoff.Cancel();
        _pasteTarget = null;
    }

    private void CapturePasteTarget()
    {
        ClearPasteSession();
        if (_options.EnablePaste && _handoff.CaptureForeground() is { FocusedControl: not 0 } target)
            _pasteTarget = target;
    }

    private async Task<string> SendPathAsync(Sticker sticker)
    {
        if (sticker.Animated || !ConfigFlag(ReadConfigDocument(), "convert_static_to_gif", true))
            return sticker.Path;
        var cache = Path.Combine(_store.DataRoot, "cache", "send");
        return await Task.Run(() =>
        {
            try
            {
                Directory.CreateDirectory(cache);
                return StaticGifCache.TryPrepare(sticker.Path, cache, CancellationToken.None) ?? sticker.Path;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
            {
                return sticker.Path;
            }
        });
    }

    private async Task InsertStickerAsync(Sticker? sticker)
    {
        if (_sendingSticker || _closed) return;
        if (sticker == null || !File.Exists(sticker.Path))
        {
            ShowToast(sticker is null ? "还没有可以发送的表情。" : "图片文件已经不存在。");
            return;
        }
        var generation = _pasteGeneration;
        var target = _pasteTarget;
        _sendingSticker = true;
        Task recording = Task.CompletedTask;
        try
        {
            var initial = FileClipboard.Sequence;
            var file = await SendPathAsync(sticker);
            if (_closed || generation != _pasteGeneration) return;
#if SUZU_TEST
            bool simulated=File.Exists(Path.Combine(_store.DataRoot,".isolated-test")) && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SUZU_UI_TEST"));
            var (ok,error)=simulated ? (true,(string?)null) : await StickerClipboard.SetImageAsync(_hwnd,file,initial);
#else
            var (ok, error) = await StickerClipboard.SetImageAsync(_hwnd, file, initial);
#endif
            if (!ok) { ShowToast(error ?? "复制失败，请重试"); return; }
            var sequence = FileClipboard.Sequence;
            RememberSearch(_mini ? MiniSearch.Text : IsManagerOpen ? _managerSearch : _query);
            recording=RecordUseAsync(sticker);
            if (_closed || generation != _pasteGeneration) return;
            bool own = GetClipboardOwner() == _hwnd && sequence != 0;
            if (_options.KeepOpen || !_preferences.HideAfterInsert)
            {
                ShowToast(own ? "已复制，按 Ctrl+V 粘贴到聊天窗口" : "剪贴板已改变，已取消粘贴");
                if (IsManagerOpen) FocusManagerPageStart();
                else FocusSearchSink();
                return;
            }
            _pasteTarget = null;
            bool armed = own && target is { } destination && NativeMethods.GetForegroundWindow() == _hwnd &&
                _handoff.Begin(destination, _hwnd, sequence);
            HidePanel();
            if (target is null && !_options.EnablePaste) return;
            var status = armed ? PasteStatus.Waiting : PasteStatus.Skipped;
            while (status == PasteStatus.Waiting)
            {
                await Task.Delay(16);
                if (generation != _pasteGeneration || _closed) return;
                status = _handoff.Tick();
            }
            if (status != PasteStatus.Pasted && !_closed)
                await PasteNoticeAsync(own && FileClipboard.Sequence == sequence ? "目标窗口已变化，表情已复制，请手动粘贴" : "剪贴板已变化，已取消自动粘贴");
        }
        catch (Exception ex) { ShowToast("发送失败：" + ex.Message); }
        finally
        {
            await recording;
            _sendingSticker = false;
            if (!_closed && !NativeMethods.IsWindowVisible(_hwnd) && !CanWake) Close();
        }
    }

    private async Task PasteNoticeAsync(string message)
    {
        // A nonactivating notification must not take focus away from the user's new window.
        var notice = new Window();
        try
        {
            notice.Content = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(255,255,241,243)),
                Child = new TextBlock { Text=message, HorizontalAlignment=HorizontalAlignment.Center,
                    VerticalAlignment=VerticalAlignment.Center, FontSize=16, Foreground = new SolidColorBrush(Color.FromArgb(255,94,49,65)) }
            };
            var handle = WindowNative.GetWindowHandle(notice);
            if (notice.AppWindow.Presenter is OverlappedPresenter p)
            {
                p.SetBorderAndTitleBar(false,false);
                p.IsAlwaysOnTop=true;
            }
            NativeMethods.MakeToolWindow(handle);
            var work = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
            double scale = NativeMethods.GetDpiForWindow(_hwnd) / 96d;
            var width=Math.Min(work.Width,(int)(430*scale));
            var height=(int)(64*scale);
            notice.AppWindow.MoveAndResize(new RectInt32(work.X+work.Width-width-20,work.Y+work.Height-height-20,width,height));
            notice.AppWindow.Show(false);
            await Task.Delay(2000);
        }
        finally { notice.Close(); }
    }
}
