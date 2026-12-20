using System;
using System.IO;
using System.Threading;
using Microsoft.UI.Xaml;
using SuzuEmojy.WinUI.Services;
using SuzuEmojy.Windows;

namespace SuzuEmojy.WinUI;

public partial class App : Application
{
    private const string InstanceMutexName = @"Local\SuzuEmojy.WinUI.Panel.Instance";
    private const string ShowEventName = @"Local\SuzuEmojy.WinUI.Panel.Show";

    private Mutex? _instanceMutex;
    private EventWaitHandle? _showEvent;
    private FileStream? _libraryLease;
    private MainWindow? _window;

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _instanceMutex = new Mutex(initiallyOwned: true, InstanceMutexName, out bool isFirstInstance);
        if (!isFirstInstance)
        {
            SignalRunningInstance();
            _instanceMutex.Dispose();
            _instanceMutex = null;
            Environment.Exit(0);
            return;
        }

        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        var options = ParseOptions();
        try
        {
            _libraryLease = LibraryRootLease.Acquire(options.DataRoot);
            try
            {
                IndexEditRecovery.Recover(options.DataRoot);
            }
            catch (Exception error)
            {
                throw new IOException("图库索引恢复失败：" + error.Message +
                    "\n请保留整个图库和恢复日志，不要用旧版程序打开。" +
                    "\n退出后可在资源管理器中将原始图片目录复制到图库外的安全位置：" +
                    "\n" + Path.Combine(options.DataRoot, "images"), error);
            }
            StartupLibraryRefurbish.Recover(options.DataRoot);
            LanSyncWindowsLibrary.RecoverPending(options.DataRoot, CancellationToken.None);
            _window = new MainWindow(options);
            _window.Closed += (_, _) =>
            {
                _libraryLease?.Dispose();
                _libraryLease = null;
            };
            if (options.Autostart && _window.CanStartHidden)
            {
                StartShowListener();
#if SUZU_TEST
                _window.VerifyHiddenStart();
#endif
            }
            else
            {
                _window.ShowPanelFromExternal(captureTarget: false);
                StartShowListener();
            }
        }
        catch (Exception error)
        {
            _libraryLease?.Dispose();
            _libraryLease = null;
            Native.NativeMethods.MessageBoxW(IntPtr.Zero,
                "SuzuEmojy 无法启动。\n\n" + error.Message + "\n\n图库目录：" + options.DataRoot,
                "SuzuEmojy", 0x00000010);
            Environment.Exit(1);
        }
    }

    private static LaunchOptions ParseOptions()
    {
        try
        {
            return LaunchOptions.Parse(Environment.GetCommandLineArgs()[1..]);
        }
        catch
        {
            var fallback = new LaunchOptions(Path.Combine(AppContext.BaseDirectory, "data"), false, true, null, null,
                StickerSizeMode.Standard, null);
            return fallback;
        }
    }

    private static void SignalRunningInstance()
    {
        for (int attempt = 0; attempt < 20; attempt++)
        {
            try
            {
                using var show = EventWaitHandle.OpenExisting(ShowEventName);
                show.Set();
                return;
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                Thread.Sleep(60);
            }
        }
    }

    private void StartShowListener()
    {
        var window = _window;
        var showEvent = _showEvent;
        if (window is null || showEvent is null) return;

        var thread = new Thread(() =>
        {
            try
            {
                while (showEvent.WaitOne())
                    window.DispatcherQueue.TryEnqueue(() => window.ShowPanelFromExternal());
            }
            catch (ObjectDisposedException) { }
        })
        {
            IsBackground = true,
            Name = "SuzuEmojy.ShowListener",
        };
        thread.Start();
    }
}
