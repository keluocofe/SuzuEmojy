using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.Win32;
using QRCoder;
using SuzuEmojy.WinUI.Native;
using SuzuEmojy.WinUI.Services;
using SuzuEmojy.Windows;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Windows.UI;
using WinRT.Interop;
using Path = System.IO.Path;
using CoreVirtualKeyStates = Windows.UI.Core.CoreVirtualKeyStates;
using VirtualKey = Windows.System.VirtualKey;

namespace SuzuEmojy.WinUI;

public sealed partial class MainWindow : Window
{
    private const double PanelWidth = 1060;
    private const double PanelHeight = 824;
    private const double QuickSidebarWidth = 165;
    private const double SidebarTabHeight = 59;
    private const double SidebarSelectedTabHeight = 71;
    private const double SidebarSelectedTabGap = 8;
    private const double SidebarFadeWidth = 23;
    private const double TileWidth = 179;
    private const int Columns = 5;
    private const int HotkeyId = 1;
    private const string GlobalHotkeyKey = "global_hotkey";
    private const string QuickPanelHotkeyKey = "quick_panel_hotkey";
    private const string DefaultGlobalHotkey = "ctrl+shift+e";
    private const string DefaultQuickPanelHotkey = "alt+2";
    private static readonly string[] HotkeyKeys = [GlobalHotkeyKey, QuickPanelHotkeyKey];
    private static readonly Color HotkeyIdleSurface = Color.FromArgb(255, 255, 253, 253);
    private static readonly Color HotkeyIdleBorder = Color.FromArgb(255, 241, 213, 218);
    private static readonly Color HotkeyListeningSurface = Color.FromArgb(255, 255, 228, 233);
    private static readonly Color HotkeyErrorInk = Color.FromArgb(255, 189, 62, 81);
    private static readonly Color HotkeyStatusInk = Color.FromArgb(255, 166, 116, 125);
    private static readonly Color HotkeyDeepRoseInk = Color.FromArgb(255, 124, 63, 76);
    private static readonly FontFamily UiFontFamily = new("Microsoft YaHei UI");
    private static readonly FontFamily KeyFontFamily = new("Consolas");
    private static readonly int[] DpiPresets = { 48, 72, 96, 120, 144, 168, 192, 216, 240 };
    private const string ManagerAllScope = "全部表情";
    private const string ManagerFavoritesScope = "收藏";
    private int ManagerColumns => Math.Clamp((int)Math.Round(ManagerListWidth / (_thumbnailSize + 64d)), 2, 8);
    private double ManagerColumnWidth => ManagerListWidth / ManagerColumns;
    private double ManagerTileWidth => ManagerColumnWidth - 4;
    private double ManagerTileHeight => _thumbnailSize + 30;
    private const double ManagerListWidth = 736;
    private const string GalleryDragKey = "SuzuEmojyGalleryPath";
    private const string CategoryDragKey = "SuzuEmojyCategoryName";
    private static readonly FontFamily EmojiFont = new("Segoe UI Emoji");
    private static readonly Regex HtmlImageTagPattern = new(@"<img\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(120));
    private static readonly Regex HtmlSrcAttributePattern = new(@"\bsrc\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(120));
    private static readonly HashSet<string> ImportableExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".png", ".apng", ".jpg", ".jpeg", ".gif", ".webp", ".webm", ".tgs" };

    private static readonly Color PanelPink = Color.FromArgb(255, 252, 189, 194);
    private static readonly Color AccentPink = Color.FromArgb(255, 217, 113, 128);
    private static readonly Color PalePink = Color.FromArgb(255, 255, 237, 241);
    private static readonly Color SidebarTabText = Color.FromArgb(255, 252, 192, 193);
    private static readonly Color SelectedFrame = Color.FromArgb(255, 255, 242, 232);

    private readonly LaunchOptions _options;
    private readonly LibraryStore _store;
    private readonly ThumbnailService _thumbnails = new();
    private FontFamily _fontFamily = new("Microsoft YaHei UI");
    private readonly List<string> _tabNames = new() { "全部" };
    private readonly List<CardVisual> _cards = new();
    private readonly HashSet<Grid> _cardRoots = new();
    private readonly List<TileTab> _tabVisuals = new();
    private readonly List<CardVisual> _managerCards = new();
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _toastTimer;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _mouseLeaveTimer;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _focusHideTimer;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _dragTimer;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _operationProgressTimer;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _galleryDragScrollTimer;
    private readonly object _operationProgressLock = new();
    private readonly string? _requestedInitialTab;
    private readonly HashSet<string> _favorites = new(StringComparer.OrdinalIgnoreCase);

    private LibrarySnapshot? _snapshot;
    private List<Sticker> _items = new();
    private string _tab = "全部";
    private string _query;
    private StickerSizeMode _sizeMode;
    private int _selectedIndex = -1;
    private bool _suppressSearchChange;
    private bool _searchComposing;
    private bool _dialogComposing;
    private bool _menuOpen;
    private bool _initialLoadStarted;
    private bool _rootLoaded;
    private bool _loading = true;
    private bool _loaded;
    private bool _importing;
    private bool _operationOpen;
    private bool _operationRunning;
    private bool _operationCanceling;
    private bool _closed;

    private CancellationTokenSource? _operationCts;
    private LibraryProgress? _operationProgressLatest;
    private LibraryRuntimeService? _runtime;
    private MenuFlyout _blankMenu = null!;
    private DialogKind _dialogKind;
    private Sticker? _dialogSticker;
    private List<Sticker> _managerItems = new();
    private string _managerScope = ManagerAllScope;
    private string _managerSearch = "";
    private ManagerFilter _managerFilter;
    private bool _managerGridView = true;
    private bool _managerSettingsOpen;
    private bool _managerQqOpen;
    private bool _managerSimilarityOpen;
    private bool _managerExchangeOpen;
    private bool _managerTelegramOpen;
    private bool _managerWechatOpen;
    private bool _managerAboutOpen;
    private AvailableRelease? _aboutRelease;
    private CancellationTokenSource? _aboutCheckCts;
    private bool _wechatUpdating;
    private bool _wechatDiscovering;
    private int _wechatGeneration;
    private ExternalAccount[] _wechatSources = [];
    private readonly List<QqStickerRow> _wechatRows = new();
    private string? _wechatDirectory;
    private string? _wechatAccount;
    private string? _wechatKind;
    private CancellationTokenSource? _wechatPreviewCts;
    private string? _exchangePickerMode;
    private LanSyncHost? _lanHost;
    private TaskCompletionSource<bool>? _lanDecision;
    private bool _lanClosed;
    private readonly List<QqStickerRow> _telegramRows = new();
    private string? _telegramPackName;
    private string? _telegramPackTitle;
    private string? _telegramPackUrl;
    private CancellationTokenSource? _telegramPreviewCts;
    private string? _telegramPackageId;
    private string? _telegramPackageFolder;
    private bool _qqDiscovering;
    private bool _qqUpdating;
    private int _qqGeneration;
    private bool _managerSearchComposing;
    private bool _settingsInitializing;
    private bool _systemDialogOpen;
    private bool _pointerWasInside;
    private int _managerSelectedIndex = -1;
    private bool _managerMultiSelect;
    private readonly HashSet<string> _managerSelectedNames = new(StringComparer.OrdinalIgnoreCase);
    private int _managerSelectionAnchor = -1;
    private string[]? _managerBatchDeletePaths;
    private string[]? _managerBatchTagPaths;
    private bool _managerCategorySelect;
    private readonly HashSet<string> _managerSelectedCategories = new(StringComparer.Ordinal);
    private string? _dialogCategoryName;
    private string[]? _dialogCategoryNames;
    private CancellationTokenSource _sidebarCts = new();
    private string? _dragGalleryPath;
    private string? _dragOutCacheDir;
    private string? _dragCategoryName;
    private bool _galleryDragPointerInside;
    private Point _galleryDragViewport;
    private int _galleryDragAnchorIndex = -1;
    private bool _galleryDragAnchorAfter;
    private string? _sidebarDragOrderName;
    private int _sidebarDragTargetIndex = -1;
    private bool _sidebarDragAfter;
    private Border? _sidebarInsertLine;
    private Border? _sidebarDropHighlight;
    private string? _sidebarDropHoverCategory;
    private ExternalAccount[] _qqSources = [];
    private readonly List<QqStickerRow> _qqRows = new();
    private string? _qqDirectory;
    private string? _qqAccount;
    private string? _qqKind;
    private CancellationTokenSource? _qqPreviewCts;
    private CancellationTokenSource? _qqDetailCts;
    private DispatcherQueueTimer? _qqDetailTimer;
    private SuzuEmojy.Windows.Controls.PreviewFrames? _qqDetailFrames;
    private ExternalSticker[]? _qqRecycleItems;
    private SimilarityImage[][] _similarityGroups = [];
    private readonly HashSet<string> _similaritySelected = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<CheckBox> _similarityCheckBoxes = new();
    private CancellationTokenSource? _similarityThumbCts;
    private string[]? _similarityDeletePaths;
    private sealed record SimilarityEntry(SimilarityImage Image, int GroupNumber, int IndexInGroup);
    private SimilarityEntry[] _similarityEntries = [];
    private int _similarityViewerIndex = -1;
    private bool _similarityViewerOpen;
    private bool _similarityMarkSyncing;
    private bool _similarityHasScanned;
    private bool _similarityPopulating;
    private DispatcherQueueTimer? _managerSearchTimer;
    private DispatcherQueueTimer? _similarityRematchTimer;
    private CancellationTokenSource? _similarityRematchCts;
    private CancellationTokenSource? _similarityViewerCts;

    private IntPtr _hwnd;
    private IntPtr _oldWindowProc;
    private WndProcDelegate? _windowProc;
    private readonly Dictionary<string, HotkeyState> _hotkeyStates = new(StringComparer.Ordinal);
    private string? _recordingHotkeyKey;
    private uint _recordingHotkeyModifiers;
    private int _systemDpi = 96;
    private int? _dpiOverride;
    private PanelPreferences _preferences = PanelPreferences.Default;
    private bool _isDraggingWindow;
    private uint _dragPointerId;
    private int _dragStartCursorX;
    private int _dragStartCursorY;
    private PointInt32 _dragStartWindow;
    private bool _dragMoved;
    private long _lastBlankClickTick;
    private double _lastBlankClickX;
    private double _lastBlankClickY;
    private bool _lastBlankClickPlaceholder;
    private bool _lastBlankClickValid;
    private double _pendingClickX;
    private double _pendingClickY;
    private bool _pendingClickPlaceholder;

    private readonly SolidColorBrush _transparentBrush = new(Microsoft.UI.Colors.Transparent);
    private readonly SolidColorBrush _whiteBrush = new(Microsoft.UI.Colors.White);
    private readonly SolidColorBrush _panelPinkBrush = new(PanelPink);
    private readonly SolidColorBrush _accentBrush = new(AccentPink);
    private readonly SolidColorBrush _palePinkBrush = new(PalePink);
    private readonly SolidColorBrush _sidebarTabBrush = new(SidebarTabText);
    private readonly SolidColorBrush _selectedFrameBrush = new(SelectedFrame);
    private readonly SolidColorBrush _hotkeyIdleBrush = new(HotkeyIdleSurface);
    private readonly SolidColorBrush _hotkeyIdleBorderBrush = new(HotkeyIdleBorder);
    private readonly SolidColorBrush _hotkeyListeningBrush = new(HotkeyListeningSurface);
    private readonly SolidColorBrush _hotkeyErrorBrush = new(HotkeyErrorInk);
    private readonly SolidColorBrush _hotkeyStatusBrush = new(HotkeyStatusInk);
    private readonly SolidColorBrush _deepRoseBrush = new(HotkeyDeepRoseInk);

    private sealed record HotkeyState(string Chord, bool Registered, string? Error);
    private readonly SolidColorBrush _sidebarCardBrush = new(Color.FromArgb(255, 255, 253, 253));
    private readonly SolidColorBrush _sidebarBorderBrush = new(Color.FromArgb(255, 243, 205, 211));
    private readonly SolidColorBrush _sidebarTextBrush = new(Color.FromArgb(255, 124, 63, 76));
    private readonly SolidColorBrush _sidebarMutedBrush = new(Color.FromArgb(255, 156, 106, 116));

    private enum DialogKind
    {
        None,
        Tags,
        Category,
        Delete,
        QqRecycle,
        SimilarityDelete,
        BatchDelete,
        BatchTagsAdd,
        BatchTagsRemove,
        RenameCategory,
        CategoryIcon,
        DeleteCategory,
        DeleteCategories,
        TelegramPackageId,
        TelegramOverwrite,
    }

    private readonly record struct GalleryDragSlot(int AnchorIndex, bool After, double Left, double Top, double Width, double Height);

    private sealed class ExternalDropData
    {
        public List<string> Paths { get; } = new();
        public List<string> Links { get; } = new();
        public string? TempBitmap { get; set; }
    }

    private sealed record CardVisual(
        int Index,
        Sticker Item,
        Grid Root,
        Border Outline,
        Image Image,
        Viewbox Placeholder)
    {
        internal CancellationTokenSource Lifetime { get; } = new();
    }

    private sealed record TileTab(string Name, Border Visual, bool Selected);

    private enum ManagerFilter
    {
        All,
        Uncategorized,
        Tagged,
        Untagged,
        Animated,
        Still,
    }

    internal MainWindow(LaunchOptions options)
    {
        _options = options;
        _store = new LibraryStore(options.DataRoot);
        _browsing = BrowsingState.Read(_store.DataRoot);
        _sizeMode = options.SizeMode;
        _requestedInitialTab = options.InitialTab;
        _query = options.InitialQuery?.Trim() ?? "";
        _preferences = PanelPreferencesStore.Read(options.DataRoot);
        _dpiOverride = ResolveDpiPreference(options, _preferences.Dpi);
        foreach (var favorite in _preferences.Favorites)
            _favorites.Add(favorite);
        InitializeComponent();
        ReadRuntimeOptions(ReadConfigDocument());
        MiniScroll.SizeChanged += (_,_) => RefreshMini();
        StickerScroll.SizeChanged += (_, _) => UpdateQuickViewport();
        ManagerGalleryScroll.SizeChanged += (_, _) => UpdateManagerViewport();

        // ScrollViewer marks mouse presses on its blank surface as handled. Listen
        // for handled presses too so the borderless panel can be dragged from any
        // part of the pink background that is not a sticker or bottom bar.
        Root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(Root_PointerPressed), true);
        Root.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(Root_PointerMoved), true);
        Root.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(Root_PointerReleased), true);
        Root.AddHandler(UIElement.PointerCanceledEvent, new PointerEventHandler(Root_PointerCanceled), true);
        Root.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler(Root_PointerCaptureLost), true);

        _suppressSearchChange = true;
        SearchSink.Text = _query;
        _suppressSearchChange = false;

        _toastTimer = DispatcherQueue.CreateTimer();
        _toastTimer.Interval = TimeSpan.FromMilliseconds(2600);
        _toastTimer.IsRepeating = false;
        _toastTimer.Tick += (_, _) => Toast.Visibility = MiniToast.Visibility = Visibility.Collapsed;

        _mouseLeaveTimer = DispatcherQueue.CreateTimer();
        _mouseLeaveTimer.Interval = TimeSpan.FromMilliseconds(220);
        _mouseLeaveTimer.IsRepeating = true;
        _mouseLeaveTimer.Tick += (_, _) => MaybeHideAfterMouseLeave();
        if (_preferences.HideOnMouseLeave) _mouseLeaveTimer.Start();

        _focusHideTimer = DispatcherQueue.CreateTimer();
        _focusHideTimer.Interval = TimeSpan.FromMilliseconds(90);
        _focusHideTimer.IsRepeating = false;
        _focusHideTimer.Tick += (_, _) => MaybeHideAfterFocusLoss();

        _dragTimer = DispatcherQueue.CreateTimer();
        _dragTimer.Interval = TimeSpan.FromMilliseconds(15);
        _dragTimer.IsRepeating = true;
        _dragTimer.Tick += (_, _) => DragTimer_Tick();

        _operationProgressTimer = DispatcherQueue.CreateTimer();
        _operationProgressTimer.Interval = TimeSpan.FromMilliseconds(80);
        _operationProgressTimer.IsRepeating = true;
        _operationProgressTimer.Tick += (_, _) => FlushOperationProgress();

        _galleryDragScrollTimer = DispatcherQueue.CreateTimer();
        _galleryDragScrollTimer.Interval = TimeSpan.FromMilliseconds(16);
        _galleryDragScrollTimer.IsRepeating = true;
        _galleryDragScrollTimer.Tick += (_, _) => GalleryDragScrollTimer_Tick();

        ManagerGalleryPage.AllowDrop = true;
        ManagerGalleryScroll.AllowDrop = true;
        ManagerGalleryHost.AllowDrop = true;
        ManagerGalleryScroll.AddHandler(UIElement.PointerWheelChangedEvent,new PointerEventHandler(ZoomGallery),true);
        SearchChip.Tapped += (_,e) => { if (_items.Count==0) { e.Handled=true; SwitchTab("全部"); } };
        ManagerGalleryPage.AddHandler(UIElement.DragOverEvent, new DragEventHandler(ManagerGalleryPage_DragOver), true);
        ManagerGalleryPage.AddHandler(UIElement.DropEvent, new DragEventHandler(ManagerGalleryPage_Drop), true);
        ManagerGalleryPage.AddHandler(UIElement.DragLeaveEvent, new DragEventHandler(ManagerGalleryPage_DragLeave), true);

        ApplyWindowChrome();
        InstallBlankMenu();
        InstallManageMenu();
        HookWindowLifecycle();
        Root.Loaded += (_, _) => { if (!_mini) RestoreWindowPlacement(); };
        AppWindow.Closing += (_, _) => SaveWindowPlacement();
    }

    private Sticker? CurrentSticker =>
        _selectedIndex >= 0 && _selectedIndex < _items.Count ? _items[_selectedIndex] : null;

    private bool IsOverlayOpen =>
        ManagerLayer.Visibility == Visibility.Visible || DialogLayer.Visibility == Visibility.Visible ||
        OperationLayer.Visibility == Visibility.Visible;

    private bool IsManagerOpen => ManagerLayer.Visibility == Visibility.Visible;

    private LibraryRuntimeService Runtime => _runtime ??= new LibraryRuntimeService(_store.DataRoot);

    private double SidebarTabFontSize => _sizeMode switch
    {
        StickerSizeMode.ImageFirst => 30,
        StickerSizeMode.TextFirst => 38,
        _ => 33,
    };

    // Measured against the reference mock-up (1149 px panel scaled to 1060 px):
    // tile pitch 179, selected frame 179x184, picture placeholder 136x90 centred inside it.
    private (double ImageWidth, double ImageHeight, double ImageTop, double OutlineHeight, double TileHeight) TileMetrics =>
        _sizeMode switch
        {
            StickerSizeMode.ImageFirst => (172, 114, 35, 184, 190),
            StickerSizeMode.TextFirst => (124, 84, 50, 184, 190),
            _ => (136, 90, 47, 184, 190),
        };

    private string SizeModeName => _sizeMode switch
    {
        StickerSizeMode.ImageFirst => "大图模式",
        StickerSizeMode.TextFirst => "大字号模式",
        _ => "标准比例",
    };

    private static StickerSizeMode NextSizeMode(StickerSizeMode mode) => mode switch
    {
        StickerSizeMode.Standard => StickerSizeMode.ImageFirst,
        StickerSizeMode.ImageFirst => StickerSizeMode.TextFirst,
        _ => StickerSizeMode.Standard,
    };

    // ---------------------------------------------------------------- window lifecycle

    private void ApplyWindowChrome()
    {
        _hwnd = WindowNative.GetWindowHandle(this);
        var appWindow = AppWindow;
        appWindow.Title = "SuzuEmojy";
        try
        {
            var icon = Path.Combine(AppContext.BaseDirectory, "ico.ico");
            if (File.Exists(icon)) appWindow.SetIcon(icon);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
        }

        if (appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsMinimizable = false;
            presenter.IsMaximizable = false;
            presenter.IsAlwaysOnTop = _pinWindow;
        }

        _systemDpi = NormalizeDpi((int)NativeMethods.GetDpiForWindow(_hwnd));
        var display = DisplayArea.GetFromWindowId(appWindow.Id, DisplayAreaFallback.Primary);
        var target = GetPanelTarget(display);

        _windowProc = WindowProc;
        _oldWindowProc = NativeMethods.SubclassWindow(_hwnd, _windowProc);
        NativeMethods.MakeToolWindow(_hwnd);
        ApplyPinning();
        NativeMethods.ApplyWindowCorners(_hwnd, _preferences.RoundCorners);
        ResizePanelWindow(target.Width, target.Height);
        CenterWindowInWorkArea(display);

        if (_oldWindowProc != IntPtr.Zero)
        {
            _tray = new TrayIcon(_hwnd, action => DispatcherQueue.TryEnqueue(() => HandleTray(action)));
            RegisterConfiguredHotkeys();
        }
    }

    private static string HotkeyDefault(string key) => key == GlobalHotkeyKey ? DefaultGlobalHotkey : DefaultQuickPanelHotkey;

    private static string HotkeyLabel(string key) => key == GlobalHotkeyKey ? "唤醒快捷键" : "快速面板快捷键";

    private static int HotkeyIdFor(string key) => key == GlobalHotkeyKey ? HotkeyId : HotkeyId + 1;

    private static string HotkeyOther(string key) => key == GlobalHotkeyKey ? QuickPanelHotkeyKey : GlobalHotkeyKey;

    private void RegisterConfiguredHotkeys()
    {
        if (_oldWindowProc == IntPtr.Zero) return;
        var config = ReadConfigDocument();
        foreach (string key in HotkeyKeys)
            RegisterConfiguredHotkey(key, ConfigString(config, key, HotkeyDefault(key)));
        RefreshHotkeyRecorderUi();
        UpdateManagerLabels();
    }

    private void RegisterConfiguredHotkey(string key, string configured)
    {
        NativeMethods.UnregisterHotKey(_hwnd, HotkeyIdFor(key));
        string chord = (configured ?? "").Trim().ToLowerInvariant();
        if (chord.Length == 0)
        {
            _hotkeyStates[key] = new HotkeyState("", false, null);
            return;
        }
        if (!HotkeyChord.TryParse(chord, out var parsed))
        {
            _hotkeyStates[key] = new HotkeyState(chord, false, "格式不支持，请重新录入");
            return;
        }
        if (_tray?.Paused == true)
        {
            _hotkeyStates[key] = new HotkeyState(chord,false,null);
            return;
        }
        _hotkeyStates[key] = NativeMethods.RegisterHotKey(_hwnd, HotkeyIdFor(key),
            parsed.Modifiers | NativeMethods.ModNoRepeat, parsed.VirtualKey)
            ? new HotkeyState(chord, true, null)
            : new HotkeyState(chord, false, "已被系统或其他程序占用");
    }

    private void UnregisterConfiguredHotkeys()
    {
        if (_hwnd == IntPtr.Zero) return;
        foreach (string key in HotkeyKeys)
            NativeMethods.UnregisterHotKey(_hwnd, HotkeyIdFor(key));
    }

    // ---------------------------------------------------------------- hotkey recorder (keyboard listening mode)

    private Button RecorderButtonFor(string key) =>
        key == GlobalHotkeyKey ? GlobalHotkeyRecorderButton : QuickPanelHotkeyRecorderButton;

    private void RefreshHotkeyRecorderUi()
    {
        ApplyHotkeyRecorder(GlobalHotkeyKey, GlobalHotkeyRecorderButton, GlobalHotkeyRecorderText, GlobalHotkeyStatus, GlobalHotkeyResetButton);
        ApplyHotkeyRecorder(QuickPanelHotkeyKey, QuickPanelHotkeyRecorderButton, QuickPanelHotkeyRecorderText, QuickPanelHotkeyStatus, QuickPanelHotkeyResetButton);
        bool listening = _recordingHotkeyKey is not null;
        HotkeyRecordHint.Text = listening
            ? $"键盘监听中（{HotkeyLabel(_recordingHotkeyKey!)}）：请直接按下新的组合键，需包含 Ctrl / Alt / Win（或 Shift + F1~F24）；Esc 取消，Backspace 清除并停用。"
            : "点击快捷键框进入键盘监听模式，直接按下新的组合键即可。组合键需包含 Ctrl / Alt / Win（或 Shift + F1~F24）；监听时按 Esc 取消，按 Backspace 清除并停用该快捷键。";
        HotkeyRecordHint.Foreground = listening ? _accentBrush : _hotkeyStatusBrush;
    }

    private void ApplyHotkeyRecorder(string key, Button button, TextBlock text, TextBlock status, Button reset)
    {
        _hotkeyStates.TryGetValue(key, out var state);
        string chord = state?.Chord ?? "";
        reset.IsEnabled = !string.Equals(chord, HotkeyDefault(key), StringComparison.OrdinalIgnoreCase);
        if (_recordingHotkeyKey == key)
        {
            text.Text = _recordingHotkeyModifiers == 0
                ? "请按下快捷键…"
                : HotkeyChord.FormatModifierPreview(_recordingHotkeyModifiers) + " + …";
            text.FontFamily = _recordingHotkeyModifiers == 0 ? UiFontFamily : KeyFontFamily;
            text.Foreground = _deepRoseBrush;
            button.Background = _hotkeyListeningBrush;
            button.BorderBrush = _accentBrush;
            status.Text = "监听中：请按键…（Esc 取消 · Backspace 清除）";
            status.Foreground = _accentBrush;
            return;
        }
        bool error = state?.Error is not null;
        text.Text = chord.Length == 0 ? "未设置（点击录入）" : HotkeyChord.FormatDisplay(chord);
        text.FontFamily = chord.Length == 0 || error ? UiFontFamily : KeyFontFamily;
        text.Foreground = error ? _hotkeyErrorBrush : _deepRoseBrush;
        button.Background = _hotkeyIdleBrush;
        button.BorderBrush = error ? _hotkeyErrorBrush : _hotkeyIdleBorderBrush;
        status.Text = _tray?.Paused == true ? "已从托盘暂停" : chord.Length == 0
            ? "未设置：此快捷键当前不会触发任何操作"
            : state is { Registered: true }
                ? "已生效：点击快捷键框可重新录入"
                : state?.Error ?? "未生效";
        status.Foreground = error ? _hotkeyErrorBrush : _hotkeyStatusBrush;
    }

    private void HotkeyRecorder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string key } && Array.IndexOf(HotkeyKeys, key) >= 0)
            BeginHotkeyRecording(key);
    }

    private async void HotkeyReset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string key } || Array.IndexOf(HotkeyKeys, key) < 0) return;
        _recordingHotkeyKey = null;
        _recordingHotkeyModifiers = 0;
        await ApplyHotkeyChangeAsync(key, HotkeyDefault(key));
    }

    private void BeginHotkeyRecording(string key)
    {
        if (_recordingHotkeyKey == key)
        {
            CancelHotkeyRecording();
            return;
        }
        // Release both global hotkeys while listening so pressing them is captured
        // as key presses instead of toggling the panel (and so bindings can be swapped).
        UnregisterConfiguredHotkeys();
        _recordingHotkeyKey = key;
        _recordingHotkeyModifiers = 0;
        RefreshHotkeyRecorderUi();
        RecorderButtonFor(key).Focus(FocusState.Programmatic);
        ShowToast($"正在监听「{HotkeyLabel(key)}」：请按下新的组合键");
    }

    private void CancelHotkeyRecording()
    {
        if (_recordingHotkeyKey is null) return;
        _recordingHotkeyKey = null;
        _recordingHotkeyModifiers = 0;
        RegisterConfiguredHotkeys();
    }

    private static bool IsModifierVirtualKey(VirtualKey key) =>
        key is VirtualKey.Control or VirtualKey.Shift or VirtualKey.Menu or
            VirtualKey.LeftWindows or VirtualKey.RightWindows;

    private static uint CurrentHotkeyModifiers()
    {
        uint modifiers = 0;
        if (IsKeyDown(VirtualKey.Control)) modifiers |= NativeMethods.ModControl;
        if (IsKeyDown(VirtualKey.Menu)) modifiers |= NativeMethods.ModAlt;
        if (IsKeyDown(VirtualKey.Shift)) modifiers |= NativeMethods.ModShift;
        if (IsKeyDown(VirtualKey.LeftWindows) || IsKeyDown(VirtualKey.RightWindows)) modifiers |= NativeMethods.ModWin;
        return modifiers;
    }

    private void HandleHotkeyRecordingKey(KeyRoutedEventArgs e)
    {
        var key = e.Key;
        bool repeat = e.KeyStatus.WasKeyDown;
        uint modifiers = CurrentHotkeyModifiers();
        if (IsModifierVirtualKey(key))
        {
            e.Handled = true;
            if (!repeat)
            {
                _recordingHotkeyModifiers = modifiers;
                RefreshHotkeyRecorderUi();
            }
            return;
        }
        if (key == VirtualKey.Tab && modifiers == 0)
        {
            // Let Tab move focus away and stop listening.
            CancelHotkeyRecording();
            return;
        }
        e.Handled = true;
        if (repeat) return;
        if (key == VirtualKey.Escape && modifiers == 0)
        {
            CancelHotkeyRecording();
            ShowToast("已取消快捷键录入");
            return;
        }
        if ((key == VirtualKey.Back || key == VirtualKey.Delete) && modifiers == 0)
        {
            _ = CommitHotkeyRecordingAsync("");
            return;
        }
        if (key == VirtualKey.Escape)
        {
            ShowToast("Esc 不能作为组合键的按键，请换一个按键");
            return;
        }
        if (HotkeyChord.TryFormat(modifiers, (uint)key, out _, out string chord))
        {
            _ = CommitHotkeyRecordingAsync(chord);
            return;
        }
        ShowToast(modifiers == 0
            ? "请按住 Ctrl、Alt 或 Win 再按一个按键（或 Shift + F1~F24）"
            : "这个按键不能用作快捷键，请换一个按键");
        _recordingHotkeyModifiers = modifiers;
        RefreshHotkeyRecorderUi();
    }

    private async Task CommitHotkeyRecordingAsync(string chord)
    {
        if (_recordingHotkeyKey is not { } key) return;
        _recordingHotkeyKey = null;
        _recordingHotkeyModifiers = 0;
        await ApplyHotkeyChangeAsync(key, chord).ConfigureAwait(true);
    }

    private async Task ApplyHotkeyChangeAsync(string key, string chord)
    {
        chord = (chord ?? "").Trim().ToLowerInvariant();
        string previous = _hotkeyStates.TryGetValue(key, out var current) ? current.Chord : "";
        UnregisterConfiguredHotkeys();
        if (chord == previous)
        {
            RegisterConfiguredHotkeys();
            return;
        }
        if (chord.Length > 0)
        {
            if (!HotkeyChord.TryParse(chord, out var parsed))
            {
                ShowToast("不支持的快捷键：" + HotkeyChord.FormatDisplay(chord));
                RegisterConfiguredHotkeys();
                return;
            }
            string otherKey = HotkeyOther(key);
            if (_hotkeyStates.TryGetValue(otherKey, out var other) && other.Chord.Length > 0 &&
                HotkeyChord.TryParse(other.Chord, out var otherChord) && otherChord == parsed)
            {
                ShowToast($"与「{HotkeyLabel(otherKey)}」冲突：{HotkeyChord.FormatDisplay(chord)} 已被使用，未保存");
                RegisterConfiguredHotkeys();
                return;
            }
            if (!NativeMethods.RegisterHotKey(_hwnd, HotkeyIdFor(key),
                    parsed.Modifiers | NativeMethods.ModNoRepeat, parsed.VirtualKey))
            {
                ShowToast($"{HotkeyChord.FormatDisplay(chord)} 已被系统或其他程序占用，未保存");
                RegisterConfiguredHotkeys();
                return;
            }
            NativeMethods.UnregisterHotKey(_hwnd, HotkeyIdFor(key));
        }
        try
        {
            await Runtime.SaveSettingsAsync(new Dictionary<string, object> { [key] = chord }).ConfigureAwait(true);
        }
        catch (Exception error)
        {
            ShowToast("保存快捷键失败：" + error.Message);
            RegisterConfiguredHotkeys();
            return;
        }
        RegisterConfiguredHotkeys();
        ShowToast(chord.Length == 0
            ? $"已清除「{HotkeyLabel(key)}」"
            : $"「{HotkeyLabel(key)}」已设为 {HotkeyChord.FormatDisplay(chord)}");
    }

    private void ResizePanelWindow(int width, int height)
    {
        if (_oldWindowProc != IntPtr.Zero)
            AppWindow.Resize(new SizeInt32(width, height));
        else
            AppWindow.ResizeClient(new SizeInt32(width, height));
    }

    private static int? ResolveDpiPreference(LaunchOptions options, int? storedDpi)
    {
        if (options.DpiOption is not null)
        {
            var value = options.DpiOption.Trim();
            if (value.Equals("auto", StringComparison.OrdinalIgnoreCase)) return null;
            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int dpi)
                ? Math.Clamp(dpi, 48, 480)
                : null;
        }
        return storedDpi;
    }

    private static int NormalizeDpi(int dpi) => dpi is >= 48 and <= 480 ? dpi : 96;

    private static int MaxFittingDpi(RectInt32 workArea)
    {
        if (workArea.Width <= 0 || workArea.Height <= 0) return 96;
        int byWidth = workArea.Width * 96 / (int)PanelWidth;
        int byHeight = workArea.Height * 96 / (int)PanelHeight;
        return Math.Max(48, Math.Min(byWidth, byHeight));
    }

    private (int Width, int Height, int EffectiveDpi) GetPanelTarget(DisplayArea display)
    {
        var workArea = display.WorkArea;
        int maxDpi = MaxFittingDpi(workArea);
        int requested = _dpiOverride ?? _systemDpi;
        int effective = Math.Clamp(Math.Min(requested, maxDpi), 48, 480);
        int width = (int)Math.Round(PanelWidth * effective / 96.0);
        int height = (int)Math.Round(PanelHeight * effective / 96.0);
        if (workArea.Width > 0) width = Math.Min(width, workArea.Width);
        if (workArea.Height > 0) height = Math.Min(height, workArea.Height);
        return (Math.Max(1, width), Math.Max(1, height), effective);
    }

    private void CenterWindowInWorkArea(DisplayArea display)
    {
        if (!NativeMethods.GetWindowRect(_hwnd, out var bounds)) return;
        int width = bounds.Right - bounds.Left;
        int height = bounds.Bottom - bounds.Top;
        var workArea = display.WorkArea;
        int x = workArea.X + Math.Max(0, (workArea.Width - width) / 2);
        int y = workArea.Y + Math.Max(0, (workArea.Height - height) / 2);
        AppWindow.Move(new PointInt32(x, y));
    }

    private static string DpiPercent(int dpi) =>
        ((int)Math.Round(dpi * 100.0 / 96.0)).ToString(CultureInfo.InvariantCulture) + "%";

    private string DpiSummary()
    {
        var display = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
        var target = GetPanelTarget(display);
        int effective = target.EffectiveDpi;
        if (_dpiOverride is null)
        {
            return effective == _systemDpi
                ? $"跟随系统（{DpiPercent(effective)}）"
                : $"跟随系统 · 屏幕限制（{DpiPercent(effective)}）";
        }
        return $"{DpiPercent(effective)}（{effective} DPI）" +
               (effective == _dpiOverride ? "" : " · 屏幕限制");
    }

    private string DpiButtonLabel()
    {
        var display = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
        int effective = GetPanelTarget(display).EffectiveDpi;
        return _dpiOverride is null
            ? $"面板 DPI：跟随系统（{DpiPercent(effective)}）"
            : $"面板 DPI：{effective} DPI（{DpiPercent(effective)}）";
    }

    private string? SavePreferences()
    {
        try
        {
            _preferences = _preferences with { Favorites = _favorites.ToArray() };
            PanelPreferencesStore.Write(_store.DataRoot, _preferences);
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException)
        {
            return error.Message;
        }
    }

    private void ApplyPanelDpi(bool keepCenter)
    {
        if (_closed || _hwnd == IntPtr.Zero) return;
        _systemDpi = NormalizeDpi((int)NativeMethods.GetDpiForWindow(_hwnd));
        var appWindow = AppWindow;
        var display = DisplayArea.GetFromWindowId(appWindow.Id, DisplayAreaFallback.Primary);
        var target = GetPanelTarget(display);

        bool hadBounds = NativeMethods.GetWindowRect(_hwnd, out var before);
        int centerX = (before.Left + before.Right) / 2;
        int centerY = (before.Top + before.Bottom) / 2;
        ResizePanelWindow(target.Width, target.Height);

        if (keepCenter && hadBounds && NativeMethods.GetWindowRect(_hwnd, out var after))
        {
            int width = after.Right - after.Left;
            int height = after.Bottom - after.Top;
            var workArea = display.WorkArea;
            int x = centerX - width / 2;
            int y = centerY - height / 2;
            int maxX = Math.Max(workArea.X, workArea.X + workArea.Width - width);
            int maxY = Math.Max(workArea.Y, workArea.Y + workArea.Height - height);
            appWindow.Move(new PointInt32(Math.Clamp(x, workArea.X, maxX), Math.Clamp(y, workArea.Y, maxY)));
        }

        UpdateManagerLabels();
    }

    private void HookWindowLifecycle()
    {
        Root.Loaded += Root_Loaded;
        Activated += MainWindow_Activated;
        Closed += MainWindow_Closed;
    }

    private async void Root_Loaded(object sender, RoutedEventArgs e)
    {
        _rootLoaded = true;
        Root.ActualThemeChanged += (_,_) => ApplyVisualOptions();
        ApplyVisualOptions();
        ApplyPinning();
        if (_initialLoadStarted) return;
        _initialLoadStarted = true;
        if (_browsing.ReadFailed) ShowToast("使用偏好读取失败，已暂停自动清理并保护原文件。");
        else await ExpireRecoveryAsync();
        await ReloadLibraryAsync(initial: true, selectPath: null, preferredTab: null, resetScroll: true);
        LoadManagerSettings();
#if SUZU_TEST
        await VerifyWinUIAsync();
#endif
        if (_hotkeyStates.TryGetValue(GlobalHotkeyKey, out var mainHotkey) && mainHotkey.Error is not null)
            ShowToast($"{HotkeyLabel(GlobalHotkeyKey)} {HotkeyChord.FormatDisplay(mainHotkey.Chord)} 未生效（{mainHotkey.Error}），可在「设置 → 快捷键」重新录入。");
        DispatcherQueue.TryEnqueue(FocusSearchSink);
    }

    private void MainWindow_Activated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated)
        {
            // A visible panel can be reactivated after a visit to a different app.
            // Only the foreground captured for the current activation may receive a paste.
            if (_pasteTarget!=null)
            {
                NativeMethods.GetWindowThreadProcessId(NativeMethods.GetForegroundWindow(),out uint foregroundProcess);
                if (foregroundProcess!=Environment.ProcessId) ClearPasteSession();
            }
            if (!_sendingSticker && _preferences.HideOnFocusLost && _rootLoaded && !_closed && !_systemDialogOpen &&
                NativeMethods.IsWindowVisible(_hwnd))
                _focusHideTimer.Start();
            return;
        }
        _focusHideTimer.Stop();
        ApplyPinning();
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (!_closed && NativeMethods.IsWindowVisible(_hwnd))
                ApplyPinning();
        });
        if (!_rootLoaded) return;
        if (IsOverlayOpen) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_closed && !IsOverlayOpen) FocusSearchSink();
        });
    }

    private void MainWindow_Closed(object sender, WindowEventArgs args)
    {
        _closed = true;
        HideStickerPreview();
        ClearPasteSession();
        _zoomSave?.Stop();
        _managerSearchTimer?.Stop();
        _tray?.Dispose();
        ClearCards(MiniHost,_miniCards);
        ClearCards(StickerHost, _cards);
        ClearCards(ManagerGalleryHost, _managerCards);
        _toastTimer.Stop();
        _mouseLeaveTimer.Stop();
        _focusHideTimer.Stop();
        _dragTimer.Stop();
        if (_hwnd != IntPtr.Zero && _oldWindowProc != IntPtr.Zero)
        {
            UnregisterConfiguredHotkeys();
            NativeMethods.RestoreWindowProc(_hwnd, _oldWindowProc);
        }
    }

    private IntPtr WindowProc(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (_tray?.HandleMessage(message,wParam,lParam)==true) return IntPtr.Zero;
        if (message == NativeMethods.WmHotkey && wParam.ToInt32() is int hotkey && (hotkey == HotkeyId || hotkey == HotkeyId + 1))
        {
            if (_recordingHotkeyKey is null && _tray?.Paused != true)
                DispatcherQueue.TryEnqueue(() => ShowPanelFromHotkey(hotkey == HotkeyId + 1));
            return IntPtr.Zero;
        }
        if (message == NativeMethods.WmNcCalcSize && wParam != IntPtr.Zero)
        {
            // The panel has no title bar, resize frame or system menu. Let the XAML
            // surface cover the whole window so the classic 3 px non-client frame
            // (which DWM otherwise paints as a light border) is not visible.
            return IntPtr.Zero;
        }
        if (message == NativeMethods.WmDpiChanged)
        {
            var result = NativeMethods.CallWindowProc(_oldWindowProc, hWnd, message, wParam, lParam);
            if (_rootLoaded && !_closed)
                DispatcherQueue.TryEnqueue(() => { if (_mini) PlaceMini(); else ApplyPanelDpi(keepCenter: true); });
            return result;
        }
        return NativeMethods.CallWindowProc(_oldWindowProc, hWnd, message, wParam, lParam);
    }

    private void ShowPanelFromHotkey(bool mini=false)
    {
        if (_closed || _systemDialogOpen || _operationOpen || _sendingSticker || _tray?.Paused==true) return;
        if (!NativeMethods.IsWindowVisible(_hwnd) || NativeMethods.GetForegroundWindow()!=_hwnd)
            CapturePasteTarget();
        if (mini) { ShowMini(); return; }
        LeaveMini();
        ShowPanelCore();
    }

    internal bool CanStartHidden => CanWake;

    internal void ShowPanelFromExternal(bool captureTarget = true)
    {
        if (_closed) return;
        LeaveMini();
        if (!NativeMethods.IsWindowVisible(_hwnd) && captureTarget)
            CapturePasteTarget();
        ShowPanelCore();
    }

    private void ShowPanelCore()
    {
        if (!NativeMethods.IsWindowVisible(_hwnd))
            AppWindow.Show();
        _pointerWasInside = false;
        ApplyPinning();
        Activate();
        ApplyPinning();
        NativeMethods.SetForegroundWindow(_hwnd);
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (_rootLoaded && !_closed && !IsOverlayOpen) FocusSearchSink();
        });
    }

    // ---------------------------------------------------------------- menu / overlay plumbing

    private void InstallBlankMenu()
    {
        var menu = CreateMenu();
        var paste = CreateMenuItem("从剪贴板添加图片", () => _ = TryImportClipboardAsync(explicitRequest: true));
        var addCategory = CreateMenuItem("新建分类…", () => OpenCategoryDialog());
        var ratio = CreateMenuItem(RatioMenuLabel(), () => ChangeSizeMode(NextSizeMode(_sizeMode)));
        var quit = CreateMenuItem("退出 SuzuEmojy", Close);

        menu.Items.Add(paste);
        menu.Items.Add(CreateMenuItem("用剪贴板图片搜索…", () => _ = SearchByImageAsync(null)));
        menu.Items.Add(addCategory);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(ratio);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(quit);
        menu.Opening += (_, _) => _ = TryImportClipboardAsync(explicitRequest: false);
        _blankMenu = menu;
        UpdateRootMenuAvailability();
    }

    private string RatioMenuLabel() => $"切换图文比例（当前：{SizeModeName}）";

    private MenuFlyout CreateMenu()
    {
        var menu = new MenuFlyout
        {
            MenuFlyoutPresenterStyle = (Style)Root.Resources["PinkMenuFlyoutPresenterStyle"],
        };
        menu.Opening += (_, _) =>
        {
            _menuOpen = true;
            SearchSink.IsReadOnly = true;
        };
        menu.Closed += (_, _) =>
        {
            _menuOpen = false;
            SearchSink.IsReadOnly = false;
            DispatcherQueue.TryEnqueue(FocusSearchSink);
        };
        return menu;
    }

    private MenuFlyoutItem CreateMenuItem(string text, Action action)
    {
        var item = new MenuFlyoutItem
        {
            Text = text,
            FontSize = 19,
            FontFamily = _fontFamily,
            Foreground = (Brush)Root.Resources["BodyInkBrush"],
        };
        item.Click += (_, _) =>
        {
            try
            {
                action();
            }
            catch (Exception error)
            {
                ShowToast(error.Message);
            }
        };
        return item;
    }

    private void UpdateRootMenuAvailability()
    {
        Root.ContextFlyout = IsOverlayOpen ? null : _blankMenu;
        SearchSink.IsTabStop = !IsOverlayOpen;
        ManageButton.IsTabStop = !IsOverlayOpen;
    }

    private void ToggleManager()
    {
        if (ManagerLayer.Visibility == Visibility.Visible) CloseManager();
        else OpenManager();
    }

    private void OpenManager()
    {
        OpenManagerCore(null);
    }

    private void OpenManagerScope(string scope)
    {
        OpenManagerCore(scope);
    }

    private void OpenManagerSettings()
    {
        OpenManagerCore(null, openSettings: true);
    }

    private void OpenManagerSearch()
    {
        OpenManagerCore(null, focusSearch: true);
    }

    private void OpenManagerFilter(ManagerFilter filter)
    {
        OpenManagerCore(null, filter: filter);
    }

    private void OpenManagerToggleView()
    {
        OpenManagerCore(null, toggleView: true);
    }

    private void OpenManagerCore(string? scope, ManagerFilter? filter = null, bool openSettings = false,
        bool focusSearch = false, bool toggleView = false)
    {
        if (scope is not null || openSettings || toggleView) ExitManagerMultiSelect();
        if (scope is not null || openSettings || toggleView) ExitCategoryMultiSelect();
        if (scope is not null) _managerScope = scope;
        ResolveManagerScope();
        if (filter is ManagerFilter selectedFilter) _managerFilter = selectedFilter;
        if (toggleView) _managerGridView = !_managerGridView;
        _managerQqOpen = false;
        _managerSimilarityOpen = false;
        _managerExchangeOpen = false;
        _managerTelegramOpen = false;
        _managerWechatOpen = false;
        _managerAboutOpen = false;
        CancelQqPreview();
        CancelSimilarityThumbs();
        _managerSettingsOpen = openSettings;
        ManagerLayer.Visibility = Visibility.Visible;
        UpdateRootMenuAvailability();
        RefreshManagerSidebar();
        RefreshManagerGallery(resetScroll: true);
        UpdateManagerToolbar();
        UpdateManagerPageVisibility();
        LoadManagerSettings();
        DispatcherQueue.TryEnqueue(() =>
        {
            if (ManagerLayer.Visibility != Visibility.Visible) return;
            if (_managerSettingsOpen)
                BackToGalleryButton.Focus(FocusState.Programmatic);
            else
            {
                ManagerSearchBox.Focus(FocusState.Programmatic);
                if (focusSearch) ManagerSearchBox.SelectAll();
            }
        });
    }

    private void CloseManager()
    {
        if (ManagerLayer.Visibility != Visibility.Visible) return;
        CancelHotkeyRecording();
        ExitManagerMultiSelect();
        ExitCategoryMultiSelect();
        EndGalleryDrag();
        EndCategoryDrag();
        _sidebarCts.Cancel();
        _sidebarCts.Dispose();
        _sidebarCts = new CancellationTokenSource();
        ClearCards(ManagerGalleryHost, _managerCards);
        _managerSettingsOpen = false;
        _managerQqOpen = false;
        _managerSimilarityOpen = false;
        _managerExchangeOpen = false;
        _managerTelegramOpen = false;
        _managerWechatOpen = false;
        _managerAboutOpen = false;
        _telegramPreviewCts?.Cancel();
        _telegramRows.Clear();
        _wechatPreviewCts?.Cancel();
        _wechatRows.Clear();
        CancelQqPreview();
        CancelSimilarityThumbs();
        ManagerLayer.Visibility = Visibility.Collapsed;
        UpdateRootMenuAvailability();
        FocusAfterOverlayClosed();
    }

    private void OpenTagDialog()
    {
        OpenTagDialog(IsManagerOpen ? ManagerSelectedSticker ?? CurrentSticker : CurrentSticker);
    }

    private void OpenTagDialog(Sticker? sticker)
    {
        if (sticker is null)
        {
            ShowToast("先选中一张表情，再编辑标签。");
            return;
        }

        _dialogKind = DialogKind.Tags;
        _dialogSticker = sticker;
        DialogTitle.Text = "编辑标签";
        DialogMessage.Text = "用空格分隔多个关键词，输入中文时会实时匹配这些标签。";
        DialogInput.MaxLength = 200;
        DialogInput.PlaceholderText = "例如：早上好 开心 猫";
        DialogInput.Text = sticker.Keywords;
        DialogConfirmButton.Content = "保存";
        ShowDialog();
    }

    private void OpenCategoryDialog()
    {
        _dialogKind = DialogKind.Category;
        _dialogSticker = null;
        DialogTitle.Text = "新建分类";
        DialogMessage.Text = "分类会出现在左侧栏和表情库侧栏。之后可以在表情的右键菜单里把它加入这个分类。";
        DialogInput.MaxLength = 24;
        DialogInput.PlaceholderText = "分类名称";
        DialogInput.Text = "";
        DialogConfirmButton.Content = "新建";
        ShowDialog();
    }

    private void OpenRenameCategoryDialog(string category)
    {
        _dialogKind = DialogKind.RenameCategory;
        _dialogSticker = null;
        _dialogCategoryName = category;
        DialogTitle.Text = "重命名";
        DialogMessage.Text = "请输入新的分类夹名称：";
        DialogInput.MaxLength = 24;
        DialogInput.PlaceholderText = "分类夹名称";
        DialogInput.Text = category;
        DialogConfirmButton.Content = "重命名";
        ShowDialog();
    }

    private void OpenCategoryIconDialog(string category, string? currentIcon)
    {
        _dialogKind = DialogKind.CategoryIcon;
        _dialogSticker = null;
        _dialogCategoryName = category;
        DialogTitle.Text = "自定义图标";
        DialogMessage.Text = "请输入一个 Emoji 表情：";
        DialogInput.MaxLength = 32;
        DialogInput.PlaceholderText = "例如：🐱";
        DialogInput.Text = currentIcon ?? "";
        DialogConfirmButton.Content = "保存";
        ShowDialog();
    }

    private void OpenDeleteCategoryDialog(string category)
    {
        _dialogKind = DialogKind.DeleteCategory;
        _dialogSticker = null;
        _dialogCategoryName = category;
        DialogTitle.Text = "删除确认";
        DialogMessage.Text = $"即将删除分类夹：'{category}'\n不勾选时只移除分类关系。";
        DialogCheckBox.Content = "同时把仅属于该分类夹的表情移至回收站？";
        DialogCheckBox.IsChecked = false;
        DialogConfirmButton.Content = "确定";
        ShowDialog();
    }

    private void OpenDeleteCategoriesDialog()
    {
        var names = _snapshot?.Categories.Select(category => category.Name)
            .Where(_managerSelectedCategories.Contains).ToArray() ?? [];
        if (names.Length == 0)
        {
            ShowToast("先选择要删除的分类夹。");
            return;
        }
        _dialogKind = DialogKind.DeleteCategories;
        _dialogSticker = null;
        _dialogCategoryNames = names;
        DialogTitle.Text = "删除确认";
        DialogMessage.Text = "删除分类夹:\n" + string.Join("\n", names);
        DialogConfirmButton.Content = "确定";
        ShowDialog();
    }

    private void OpenDeleteDialog(Sticker? sticker)
    {
        if (sticker is null)
        {
            ShowToast("先选中一张表情，再删除。");
            return;
        }

        _dialogKind = DialogKind.Delete;
        _dialogSticker = sticker;
        DialogTitle.Text = "删除表情";
        DialogMessage.Text = $"将“{sticker.Name}”移至回收站？\n可从回收站恢复图片、标签、分类和收藏。";
        DialogConfirmButton.Content = "删除";
        ShowDialog();
    }

    private void ShowDialog()
    {
        DialogError.Visibility = Visibility.Collapsed;
        DeletePreview.Visibility = _dialogKind == DialogKind.BatchDelete ? Visibility.Visible : Visibility.Collapsed;
        bool confirmOnly = _dialogKind is DialogKind.Delete or DialogKind.QqRecycle or DialogKind.SimilarityDelete
            or DialogKind.BatchDelete or DialogKind.DeleteCategory or DialogKind.DeleteCategories or DialogKind.TelegramOverwrite;
        DialogInput.Visibility = confirmOnly ? Visibility.Collapsed : Visibility.Visible;
        DialogInput.IsTabStop = !confirmOnly;
        bool showCheckBox = _dialogKind == DialogKind.DeleteCategory;
        DialogCheckBox.Visibility = showCheckBox ? Visibility.Visible : Visibility.Collapsed;
        DialogCheckBox.IsTabStop = showCheckBox;
        if (!showCheckBox) DialogCheckBox.IsChecked = false;
        DialogLayer.Visibility = Visibility.Visible;
        UpdateRootMenuAvailability();
        DispatcherQueue.TryEnqueue(() =>
        {
            if (confirmOnly)
            {
                DialogConfirmButton.Focus(FocusState.Programmatic);
            }
            else
            {
                DialogInput.Focus(FocusState.Programmatic);
                DialogInput.SelectAll();
            }
        });
    }

    private void CloseDialog()
    {
        if (DialogLayer.Visibility != Visibility.Visible) return;
        DialogLayer.Visibility = Visibility.Collapsed;
        _dialogKind = DialogKind.None;
        _dialogSticker = null;
        _dialogCategoryName = null;
        _dialogCategoryNames = null;
        _qqRecycleItems = null;
        _similarityDeletePaths = null;
        _managerBatchDeletePaths = null;
        _managerBatchTagPaths = null;
        DialogCheckBox.Visibility = Visibility.Collapsed;
        DialogCheckBox.IsChecked = false;
        DialogError.Visibility = Visibility.Collapsed;
        UpdateRootMenuAvailability();
        FocusAfterOverlayClosed();
    }

    private void ShowOperation(string title, string message)
    {
        _operationCts?.Dispose();
        _operationCts = new CancellationTokenSource();
        _operationOpen = true;
        _operationRunning = true;
        _operationCanceling = false;
        _focusHideTimer.Stop();
        lock (_operationProgressLock) _operationProgressLatest = null;
        OperationTitle.Text = title;
        OperationMessage.Text = message;
        OperationDetail.Text = "";
        OperationProgressBar.IsIndeterminate = true;
        OperationProgressBar.Value = 0;
        OperationProgressBar.Visibility = Visibility.Visible;
        OperationCancelButton.Content = "取消";
        OperationCancelButton.IsEnabled = true;
        OperationCancelButton.Visibility = Visibility.Visible;
        OperationCloseButton.Visibility = Visibility.Collapsed;
        OperationLayer.Visibility = Visibility.Visible;
        UpdateRootMenuAvailability();
        _operationProgressTimer.Start();
        DispatcherQueue.TryEnqueue(() =>
        {
            if (OperationLayer.Visibility == Visibility.Visible && _operationRunning)
                OperationCancelButton.Focus(FocusState.Programmatic);
        });
    }

    private void FinishOperation(string title, string message, string? detail)
    {
        _operationRunning = false;
        _operationCanceling = false;
        _operationProgressTimer.Stop();
        lock (_operationProgressLock) _operationProgressLatest = null;
        OperationTitle.Text = title;
        OperationMessage.Text = message;
        OperationDetail.Text = detail ?? "";
        OperationProgressBar.Visibility = Visibility.Collapsed;
        OperationCancelButton.Visibility = Visibility.Collapsed;
        OperationCancelButton.IsEnabled = true;
        OperationCancelButton.Content = "取消";
        OperationCloseButton.Visibility = Visibility.Visible;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (OperationLayer.Visibility == Visibility.Visible && !_operationRunning)
                OperationCloseButton.Focus(FocusState.Programmatic);
        });
    }

    private void CloseOperation()
    {
        if (OperationLayer.Visibility != Visibility.Visible) return;
        if (_operationRunning)
        {
            CancelOperation();
            return;
        }
        _operationOpen = false;
        _operationCanceling = false;
        _operationCts?.Dispose();
        _operationCts = null;
        _operationProgressTimer.Stop();
        lock (_operationProgressLock) _operationProgressLatest = null;
        OperationLayer.Visibility = Visibility.Collapsed;
        OperationCloseButton.Visibility = Visibility.Collapsed;
        if (_managerQqOpen) UpdateQqControls();
        if (_managerSimilarityOpen) UpdateSimilarityControls();
        UpdateRootMenuAvailability();
        FocusAfterOverlayClosed();
    }

    private void CancelOperation()
    {
        if (!_operationRunning || _operationCanceling) return;
        _operationCanceling = true;
        OperationCancelButton.IsEnabled = false;
        OperationCancelButton.Content = "正在取消…";
        OperationMessage.Text = "正在取消…";
        _operationCts?.Cancel();
    }

    private void OperationCancel_Click(object sender, RoutedEventArgs e) => CancelOperation();

    private void OperationClose_Click(object sender, RoutedEventArgs e) => CloseOperation();

    private void CycleOperationFocus(bool backwards)
    {
        var order = new List<Button>(2);
        if (OperationCancelButton.Visibility == Visibility.Visible && OperationCancelButton.IsEnabled)
            order.Add(OperationCancelButton);
        if (OperationCloseButton.Visibility == Visibility.Visible)
            order.Add(OperationCloseButton);
        if (order.Count == 0) return;
        var current = FocusManager.GetFocusedElement(Root.XamlRoot) as UIElement;
        int index = current is Button button ? order.IndexOf(button) : -1;
        int next = index < 0 ? 0 : (index + (backwards ? order.Count - 1 : 1)) % order.Count;
        order[next].Focus(FocusState.Programmatic);
    }

    private void OnOperationProgress(LibraryProgress value)
    {
        lock (_operationProgressLock) _operationProgressLatest = value;
    }

    private void FlushOperationProgress()
    {
        if (!_operationRunning || !_operationOpen) return;
        LibraryProgress? value;
        lock (_operationProgressLock)
        {
            value = _operationProgressLatest;
            _operationProgressLatest = null;
        }
        if (value is null) return;
        string phase = value.Phase switch
        {
            "folder_scan" => "正在扫描目录",
            "import" => "正在导入",
            "exchange" => "正在处理资源包",
            "export" => "正在导出",
            "qq_walk" => "正在扫描 QQ 缓存",
            "qq_check" => "正在检查 QQ 缓存文件",
            "qq_metadata" => "正在准备 QQ 表情",
            "qq_export" => "正在导出 QQ 表情",
            "qq_recycle" => "正在清理 QQ 缓存",
            "scan" => "正在计算图片特征",
            "match" => "正在匹配相似图片",
            "delete" => "正在删除图片",
            "download" => "正在下载图片",
            _ => value.Phase,
        };
        OperationMessage.Text = value.Total > 0 ? $"{phase} {value.Current}/{value.Total}" : phase;
        if (!string.IsNullOrWhiteSpace(value.Detail)) OperationDetail.Text = value.Detail;
        if (value.Total > 0)
        {
            OperationProgressBar.IsIndeterminate = false;
            OperationProgressBar.Maximum = Math.Max(1, value.Total);
            OperationProgressBar.Value = Math.Clamp(value.Current, 0, value.Total);
        }
        else
        {
            OperationProgressBar.IsIndeterminate = true;
        }
    }

    private async Task<bool> RunRuntimeCommandAsync(
        string title,
        string initialMessage,
        LibraryCommand command,
        bool reloadLibrary,
        Func<LibraryResult, (string Title, string Message, string? Detail)> summarize,
        Action<LibraryResult>? onSuccess = null)
    {
        if (_operationOpen) return false;
        ShowOperation(title, initialMessage);
        var token = _operationCts!.Token;
        var progress = new RuntimeProgressSink(OnOperationProgress);
        try
        {
            var outcome = await Recovery.RunAsync(command, _favorites, false, token, progress).ConfigureAwait(true);
            if (!string.IsNullOrWhiteSpace(outcome.Result.Error))
                throw new InvalidOperationException(outcome.Result.Error);
            if (reloadLibrary)
                await ReloadLibraryAsync(initial: false, selectPath: null, preferredTab: null, resetScroll: false)
                    .ConfigureAwait(true);
            onSuccess?.Invoke(outcome.Result);
            var summary = summarize(outcome.Result);
            FinishOperation(summary.Title, summary.Message, summary.Detail);
            return true;
        }
        catch (OperationCanceledException)
        {
            FinishOperation("操作已取消", "已取消；已经完成的更改会保留。", null);
            return false;
        }
        catch (Exception error)
        {
            FinishOperation(title + "失败", error.Message, null);
            return false;
        }
    }

    private async Task RunLibraryEditAsync(LibraryCommand command)
    {
        if (_operationOpen) throw new InvalidOperationException("另一个操作正在进行，请稍后再试。");
        var outcome = await Recovery.RunAsync(command, _favorites, false, CancellationToken.None, null).ConfigureAwait(true);
        if (!string.IsNullOrWhiteSpace(outcome.Result.Error))
            throw new InvalidOperationException(outcome.Result.Error);
    }

    private static string ValidateNewCategoryName(string rawName)
    {
        var name = rawName.Trim();
        if (name.Length == 0)
            throw new ArgumentException("分类名称不能为空。");
        if (name is "全部表情" or "未分类" or "新建分类" or "全部" or "最近" or "收藏" ||
            name.Equals("all", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("这个名称是保留名称，请换一个。");
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException("分类名称不能包含这些符号。");
        return name;
    }

    private sealed class RuntimeProgressSink(Action<LibraryProgress> report) : IProgress<LibraryProgress>
    {
        public void Report(LibraryProgress value) => report(value);
    }

    private void FocusManagerPageStart()
    {
        if (_managerQqOpen) QqBackButton.Focus(FocusState.Programmatic);
        else if (_managerSimilarityOpen) SimilarityBackButton.Focus(FocusState.Programmatic);
        else if (_managerExchangeOpen) ExchangeBackButton.Focus(FocusState.Programmatic);
        else if (_managerTelegramOpen) TelegramBackButton.Focus(FocusState.Programmatic);
        else if (_managerWechatOpen) WechatBackButton.Focus(FocusState.Programmatic);
        else if (_managerAboutOpen) AboutBackButton.Focus(FocusState.Programmatic);
        else if (_managerSettingsOpen) BackToGalleryButton.Focus(FocusState.Programmatic);
        else ManagerSearchBox.Focus(FocusState.Programmatic);
    }

    private void FocusAfterOverlayClosed()
    {
        if (ManagerLayer.Visibility == Visibility.Visible)
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (ManagerLayer.Visibility != Visibility.Visible) return;
                FocusManagerPageStart();
            });
        }
        else
        {
            DispatcherQueue.TryEnqueue(FocusSearchSink);
        }
    }

    private void FocusSearchSink()
    {
        if (_closed || !_rootLoaded || IsOverlayOpen || !NativeMethods.IsWindowVisible(_hwnd)) return;
        if (_mini) MiniSearch.Focus(FocusState.Programmatic);
        else SearchSink.Focus(FocusState.Programmatic);
    }

    // ---------------------------------------------------------------- event handlers: chrome

    private void ManageButton_Click(object sender, RoutedEventArgs e) => ToggleManager();

    private void CloseManager_Click(object sender, RoutedEventArgs e) => CloseManager();

    private void ToggleRatio_Click(object sender, RoutedEventArgs e) => ChangeSizeMode(NextSizeMode(_sizeMode));

    private void DpiButton_Click(object sender, RoutedEventArgs e)
    {
        var menu = CreateDpiMenu();
        menu.ShowAt(DpiButton);
    }

    private void PasteImage_Click(object sender, RoutedEventArgs e) => _ = TryImportClipboardAsync(explicitRequest: true);

    private void Quit_Click(object sender, RoutedEventArgs e) => Close();

    private void ManagerLayer_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && IsDescendantOf(source, ManagerCard)) return;
        CloseManager();
    }

    private void DialogLayer_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && IsDescendantOf(source, DialogCard)) return;
        CloseDialog();
    }

    private void DialogCancel_Click(object sender, RoutedEventArgs e) => CloseDialog();

    private async void DialogConfirm_Click(object sender, RoutedEventArgs e) => await CommitDialogAsync();

    private async void DialogInput_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter || _dialogComposing) return;
        e.Handled = true;
        await CommitDialogAsync();
    }

    private void SearchSink_TextCompositionStarted(TextBox sender, TextCompositionStartedEventArgs args) =>
        _searchComposing = true;

    private void SearchSink_TextCompositionEnded(TextBox sender, TextCompositionEndedEventArgs args) =>
        _searchComposing = false;

    private void DialogInput_TextCompositionStarted(TextBox sender, TextCompositionStartedEventArgs args) =>
        _dialogComposing = true;

    private void DialogInput_TextCompositionEnded(TextBox sender, TextCompositionEndedEventArgs args) =>
        _dialogComposing = false;

    private async Task CommitDialogAsync()
    {
        if (!DialogConfirmButton.IsEnabled) return;
        DialogError.Visibility = Visibility.Collapsed;
        DialogConfirmButton.IsEnabled = false;
        try
        {
            if (_dialogKind == DialogKind.Tags)
            {
                var sticker = _dialogSticker;
                if (sticker is null)
                {
                    CloseDialog();
                    return;
                }
                var keywords = NormalizeKeywords(DialogInput.Text);
                await RunLibraryEditAsync(new LibraryCommand("tags", Paths: new[] { sticker.Path }, Value: keywords))
                    .ConfigureAwait(true);
                CloseDialog();
                await ReloadLibraryAsync(initial: false, selectPath: sticker.Name, preferredTab: null, resetScroll: false)
                    .ConfigureAwait(true);
                ShowToast("标签已保存");
            }
            else if (_dialogKind is DialogKind.BatchTagsAdd or DialogKind.BatchTagsRemove)
            {
                var paths = _managerBatchTagPaths ?? [];
                if (paths.Length == 0)
                {
                    CloseDialog();
                    return;
                }
                var keywords = NormalizeKeywords(DialogInput.Text);
                if (keywords.Length == 0) throw new ArgumentException("请输入关键词。");
                bool add = _dialogKind == DialogKind.BatchTagsAdd;
                await RunLibraryEditAsync(new LibraryCommand(add ? "add_tags" : "remove_tags",
                    Paths: paths, Value: keywords)).ConfigureAwait(true);
                CloseDialog();
                await ReloadLibraryAsync(initial: false, selectPath: null, preferredTab: null, resetScroll: false)
                    .ConfigureAwait(true);
                ShowToast(add ? "已批量添加关键词" : "已批量移除关键词");
            }
            else if (_dialogKind == DialogKind.Category)
            {
                var name = ValidateNewCategoryName(DialogInput.Text);
                await RunLibraryEditAsync(new LibraryCommand("create_category", Value: name)).ConfigureAwait(true);
                CloseDialog();
                await ReloadLibraryAsync(initial: false, selectPath: CurrentSticker?.Name, preferredTab: null, resetScroll: false)
                    .ConfigureAwait(true);
                if (IsManagerOpen)
                {
                    ExitManagerMultiSelect();
                    _managerScope = name;
                    _managerSettingsOpen = false;
                    UpdateManagerPageVisibility();
                    RefreshManagerSidebar();
                    RefreshManagerGallery(resetScroll: true);
                }
                ShowToast($"已新建分类“{name}”");
            }
            else if (_dialogKind == DialogKind.Delete)
            {
                var sticker = _dialogSticker;
                if (sticker is null)
                {
                    CloseDialog();
                    return;
                }
                CloseDialog();
                await DeleteSingleStickerAsync(sticker).ConfigureAwait(true);
            }
            else if (_dialogKind == DialogKind.RenameCategory)
            {
                var original = _dialogCategoryName;
                if (string.IsNullOrEmpty(original))
                {
                    CloseDialog();
                    return;
                }
                var replacement = ValidateNewCategoryName(DialogInput.Text);
                if (string.Equals(replacement, original, StringComparison.Ordinal))
                {
                    CloseDialog();
                    return;
                }
                await RunLibraryEditAsync(new LibraryCommand("rename_category", Category: original, Value: replacement))
                    .ConfigureAwait(true);
                CloseDialog();
                if (string.Equals(_managerScope, original, StringComparison.Ordinal)) _managerScope = replacement;
                string? preferredTab = string.Equals(_tab, original, StringComparison.Ordinal) ? replacement : null;
                await ReloadLibraryAsync(initial: false, selectPath: CurrentSticker?.Name, preferredTab: preferredTab,
                    resetScroll: false).ConfigureAwait(true);
                ShowToast($"已重命名为“{replacement}”");
            }
            else if (_dialogKind == DialogKind.CategoryIcon)
            {
                var category = _dialogCategoryName;
                if (string.IsNullOrEmpty(category))
                {
                    CloseDialog();
                    return;
                }
                var icon = DialogInput.Text.Trim();
                if (icon.Length == 0) throw new ArgumentException("请输入一个 Emoji 表情。");
                await RunLibraryEditAsync(new LibraryCommand("category_icon", Category: category, Value: icon))
                    .ConfigureAwait(true);
                CloseDialog();
                await ReloadLibraryAsync(initial: false, selectPath: CurrentSticker?.Name, preferredTab: null,
                    resetScroll: false).ConfigureAwait(true);
                ShowToast("分类夹图标已更新");
            }
            else if (_dialogKind == DialogKind.DeleteCategory)
            {
                var category = _dialogCategoryName;
                if (string.IsNullOrEmpty(category))
                {
                    CloseDialog();
                    return;
                }
                bool deleteImages = DialogCheckBox.IsChecked == true;
                if (!deleteImages)
                {
                    await RunLibraryEditAsync(new LibraryCommand("remove_category", Category: category, DeleteImages: false))
                        .ConfigureAwait(true);
                    CloseDialog();
                    if (string.Equals(_managerScope, category, StringComparison.Ordinal)) _managerScope = ManagerAllScope;
                    await ReloadLibraryAsync(initial: false, selectPath: null, preferredTab: null, resetScroll: false)
                        .ConfigureAwait(true);
                    ShowToast($"已删除分类夹“{category}”");
                }
                else
                {
                    CloseDialog();
                    await DeleteCategoryWithImagesAsync(category).ConfigureAwait(true);
                }
            }
            else if (_dialogKind == DialogKind.DeleteCategories)
            {
                var names = _dialogCategoryNames ?? [];
                CloseDialog();
                if (names.Length == 0) return;
                try
                {
                    await RunLibraryEditAsync(new LibraryCommand("remove_categories", Categories: names))
                        .ConfigureAwait(true);
                    ExitCategoryMultiSelect();
                    await ReloadLibraryAsync(initial: false, selectPath: null, preferredTab: null, resetScroll: false)
                        .ConfigureAwait(true);
                    ShowToast($"已删除 {names.Length} 个分类夹");
                }
                catch (Exception error)
                {
                    ShowToast("删除分类夹失败：" + error.Message);
                }
            }
            else if (_dialogKind == DialogKind.TelegramPackageId)
            {
                var input = DialogInput.Text.Trim();
                if (input.Length is 0 or > 251 || input.EndsWith(".") || input.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                    input.ToLowerInvariant() is "全部表情" or "未分类" or "新建分类" or "全部" or "最近" or "all" ||
                    Regex.IsMatch(input.Split('.')[0].TrimEnd(), @"\A(?:CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³]|CONIN\$|CONOUT\$)\z",
                        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                    throw new ArgumentException("资源包 ID 不能作为分类夹名称或 ZIP 文件名。");
                CloseDialog();
                string? folder = await PickTelegramFolderAsync().ConfigureAwait(true);
                if (string.IsNullOrWhiteSpace(folder)) return;
                _telegramPackageId = input;
                _telegramPackageFolder = folder;
                string target = Path.Combine(folder, input + ".zip");
                if (File.Exists(target))
                {
                    _dialogKind = DialogKind.TelegramOverwrite;
                    _dialogSticker = null;
                    DialogTitle.Text = "覆盖资源包";
                    DialogMessage.Text = "文件已存在，是否覆盖？\n" + target;
                    DialogConfirmButton.Content = "覆盖";
                    ShowDialog();
                    return;
                }
                await ExportTelegramPackageAsync(input, folder, overwrite: false).ConfigureAwait(true);
            }
            else if (_dialogKind == DialogKind.TelegramOverwrite)
            {
                var id = _telegramPackageId;
                var folder = _telegramPackageFolder;
                CloseDialog();
                if (id is not null && folder is not null)
                    await ExportTelegramPackageAsync(id, folder, overwrite: true).ConfigureAwait(true);
            }
            else if (_dialogKind == DialogKind.QqRecycle)
            {
                var items = _qqRecycleItems ?? [];
                CloseDialog();
                if (items.Length > 0 && _managerQqOpen)
                    await RecycleQqAsync(items).ConfigureAwait(true);
            }
            else if (_dialogKind == DialogKind.SimilarityDelete)
            {
                var paths = _similarityDeletePaths ?? [];
                CloseDialog();
                if (paths.Length > 0 && _managerSimilarityOpen)
                    await DeleteSimilarityImagesAsync(paths).ConfigureAwait(true);
            }
            else if (_dialogKind == DialogKind.BatchDelete)
            {
                var paths = _managerBatchDeletePaths ?? [];
                CloseDialog();
                if (paths.Length > 0 && IsManagerOpen)
                    await DeleteManagerBatchAsync(paths).ConfigureAwait(true);
            }
            else
            {
                CloseDialog();
            }
        }
        catch (Exception error)
        {
            DialogError.Text = error.Message;
            DialogError.Visibility = Visibility.Visible;
            if (_dialogKind is DialogKind.Delete or DialogKind.QqRecycle or DialogKind.SimilarityDelete
                or DialogKind.BatchDelete or DialogKind.DeleteCategory or DialogKind.DeleteCategories)
                DialogConfirmButton.Focus(FocusState.Programmatic);
            else
                DialogInput.Focus(FocusState.Programmatic);
        }
        finally
        {
            DialogConfirmButton.IsEnabled = true;
        }
    }

    private static string NormalizeKeywords(string text)
    {
        var parts = text.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.Ordinal);
        return string.Join(" ", parts);
    }

    // ---------------------------------------------------------------- event handlers: input

    private void Root_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_systemDialogOpen) return;
        var key = e.Key;
        if (_recordingHotkeyKey is not null)
        {
            HandleHotkeyRecordingKey(e);
            return;
        }
        // Menus live in their own popup and drive their own arrow-key navigation.
        // If the hidden search box still has focus underneath, do not let the grid
        // handle the same keys as well.
        if (_menuOpen) return;
        if (OperationLayer.Visibility == Visibility.Visible)
        {
            if (key == VirtualKey.Tab)
            {
                e.Handled = true;
                CycleOperationFocus(IsKeyDown(VirtualKey.Shift));
                return;
            }
            if (key == VirtualKey.Escape)
            {
                e.Handled = true;
                if (_operationRunning) CancelOperation();
                else CloseOperation();
            }
            return;
        }
        if (DialogLayer.Visibility == Visibility.Visible)
        {
            if (_dialogComposing) return;
            if (key == VirtualKey.Tab)
            {
                e.Handled = true;
                CycleDialogFocus(IsKeyDown(VirtualKey.Shift));
                return;
            }
            if (key == VirtualKey.Escape)
            {
                e.Handled = true;
                CloseDialog();
            }
            return;
        }
        if (LanSyncOverlay.Visibility == Visibility.Visible)
        {
            if (key == VirtualKey.Escape)
            {
                e.Handled = true;
                CloseLanSync();
            }
            return;
        }
        if (ManagerLayer.Visibility == Visibility.Visible)
        {
            if (_managerSearchComposing) return;
            if (key==VirtualKey.Enter && ReferenceEquals(FocusManager.GetFocusedElement(Root.XamlRoot),ManagerSearchBox))
            {
                e.Handled=true;
                RememberSearch(_managerSearch);
                RefreshManagerGallery(true);
                return;
            }
            if (_similarityViewerOpen)
            {
                if (key == VirtualKey.Escape)
                {
                    e.Handled = true;
                    StopSimilarityViewer();
                    return;
                }
                if (IsKeyDown(VirtualKey.Control) || IsKeyDown(VirtualKey.Menu)) return;
                switch (key)
                {
                    case VirtualKey.Left:
                    case VirtualKey.Up:
                        e.Handled = true;
                        MoveSimilarityViewer(-1);
                        return;
                    case VirtualKey.Right:
                    case VirtualKey.Down:
                        e.Handled = true;
                        MoveSimilarityViewer(1);
                        return;
                    case VirtualKey.Delete:
                        if (!e.KeyStatus.WasKeyDown)
                        {
                            e.Handled = true;
                            ToggleSimilarityViewerMark();
                        }
                        return;
                }
            }
            if (_managerTelegramOpen && TelegramBatchOverlay.Visibility == Visibility.Visible && key == VirtualKey.Escape)
            {
                e.Handled = true;
                TelegramBatchOverlay.Visibility = Visibility.Collapsed;
                return;
            }
            if (_managerQqOpen && QqPreviewOverlay.Visibility == Visibility.Visible && key == VirtualKey.Escape)
            {
                e.Handled = true;
                StopQqDetailPreview();
                return;
            }
            bool galleryPage = !_managerQqOpen && !_managerSimilarityOpen && !_managerExchangeOpen && !_managerTelegramOpen && !_managerWechatOpen && !_managerAboutOpen && !_managerSettingsOpen;
            if (galleryPage && key == VirtualKey.V && IsKeyDown(VirtualKey.Control) &&
                FocusManager.GetFocusedElement(Root.XamlRoot) is not TextBox)
            {
                e.Handled = true;
                _ = TryImportClipboardAsync(true);
                return;
            }
            if ((_managerMultiSelect || _managerCategorySelect) && galleryPage &&
                FocusManager.GetFocusedElement(Root.XamlRoot) is not TextBox)
            {
                if (key == VirtualKey.A && IsKeyDown(VirtualKey.Control))
                {
                    e.Handled = true;
                    if (_managerCategorySelect) SelectAllManagerCategories();
                    else SelectAllManagerItems();
                    return;
                }
                if (key == VirtualKey.Delete && _managerSelectedNames.Count > 0 || key == VirtualKey.Delete &&
                    _managerCategorySelect && _managerSelectedCategories.Count > 0)
                {
                    e.Handled = true;
                    if (_managerCategorySelect) OpenDeleteCategoriesDialog();
                    else OpenBatchDeleteDialog();
                    return;
                }
            }
            if (key == VirtualKey.Escape)
            {
                e.Handled = true;
                if (_managerExchangeOpen && ExchangeCategoryOverlay.Visibility == Visibility.Visible)
                    ExchangeCategoryCancel_Click(this, new RoutedEventArgs());
                else if (_managerQqOpen) CloseQqPage();
                else if (_managerSimilarityOpen) CloseSimilarityPage();
                else if (_managerExchangeOpen) CloseExchangePage();
                else if (_managerTelegramOpen) CloseTelegramPage();
                else if (_managerWechatOpen) CloseWechatPage();
                else if (_managerAboutOpen) CloseAboutPage();
                else if (_managerCategorySelect)
                {
                    ExitCategoryMultiSelect();
                    ManagerSearchBox.Focus(FocusState.Programmatic);
                }
                else if (_managerMultiSelect)
                {
                    ExitManagerMultiSelect();
                    ManagerSearchBox.Focus(FocusState.Programmatic);
                }
                else CloseManager();
            }
            return;
        }
        if (_searchComposing) return;
        if (_loading)
        {
            if (key == VirtualKey.Escape)
            {
                e.Handled = true;
                HideOrClose();
            }
            return;
        }

        bool control = IsKeyDown(VirtualKey.Control);
        bool shift = IsKeyDown(VirtualKey.Shift);
        bool alt = IsKeyDown(VirtualKey.Menu);
        bool hasQuery = SearchSink.Text.Length > 0;

        if (key == VirtualKey.Escape)
        {
            e.Handled = true;
            if (hasQuery) ClearSearch();
            else HideOrClose();
            return;
        }

        if (key == VirtualKey.Enter)
        {
            e.Handled = true;
            _ = InsertSelectedAsync();
            return;
        }

        if (key == VirtualKey.Tab && !control && !alt)
        {
            // The visible panel has no tabbable controls: the hidden text box owns
            // keyboard input, including IME composition.
            e.Handled = true;
            FocusSearchSink();
            return;
        }

        if (key is VirtualKey.Left or VirtualKey.Right or VirtualKey.Up or VirtualKey.Down)
        {
            if (shift)
            {
                e.Handled = true;
                SwitchTabRelative(key is VirtualKey.Left or VirtualKey.Up ? -1 : 1);
                return;
            }
            if (hasQuery && (key == VirtualKey.Left || key == VirtualKey.Right))
                return; // Let the search text box handle the caret.
            e.Handled = true;
            MoveSelection(key);
            return;
        }

        if (!hasQuery && !control && !shift && !alt && TryDigit(key, out int digit))
        {
            if (digit >= 1 && digit <= _tabNames.Count)
            {
                e.Handled = true;
                SwitchTab(_tabNames[digit - 1], focus: false);
                FocusSearchSink();
            }
            return;
        }

        if (control && !alt && key == VirtualKey.V)
        {
            if (hasQuery) return;
            e.Handled = true;
            _ = TryImportClipboardAsync(explicitRequest: true);
        }
    }

    private void Root_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (IsOverlayOpen || _menuOpen) return;
        var point = e.GetCurrentPoint(Root);
        if (!point.Properties.IsLeftButtonPressed) return;
        if (point.Position.X < QuickSidebarWidth) return;
        if (IsInsideCard(e.OriginalSource as DependencyObject)) return;
        if (!NativeMethods.GetCursorPos(out var cursor)) return;

        _dragPointerId = e.Pointer.PointerId;
        _dragStartCursorX = cursor.X;
        _dragStartCursorY = cursor.Y;
        _dragStartWindow = AppWindow.Position;
        _dragMoved = false;
        _pendingClickX = point.Position.X;
        _pendingClickY = point.Position.Y;
        _pendingClickPlaceholder = IsPlaceholderSlot(e.GetCurrentPoint(StickerHost).Position);
        if (!Root.CapturePointer(e.Pointer)) return;
        _isDraggingWindow = true;
        _dragTimer.Start();
        e.Handled = true;
    }

    private void Root_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDraggingWindow || e.Pointer.PointerId != _dragPointerId) return;
        if (!NativeMethods.GetCursorPos(out var cursor)) return;
        int dx = cursor.X - _dragStartCursorX;
        int dy = cursor.Y - _dragStartCursorY;
        if (!_dragMoved && Math.Abs(dx) + Math.Abs(dy) <= 3) return;
        _dragMoved = true;
        AppWindow.Move(new PointInt32(_dragStartWindow.X + dx, _dragStartWindow.Y + dy));
        e.Handled = true;
    }

    private void Root_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDraggingWindow || e.Pointer.PointerId != _dragPointerId) return;
        bool moved = _dragMoved;
        _isDraggingWindow = false;
        _dragMoved = false;
        _dragTimer.Stop();
        Root.ReleasePointerCaptures();
        if (!moved) HandleBlankClick(_pendingClickX, _pendingClickY, _pendingClickPlaceholder);
        e.Handled = true;
    }

    private void Root_PointerCanceled(object sender, PointerRoutedEventArgs e) => EndWindowDrag();

    private void Root_PointerCaptureLost(object sender, PointerRoutedEventArgs e) => EndWindowDrag();

    private void EndWindowDrag()
    {
        if (!_isDraggingWindow) return;
        _isDraggingWindow = false;
        _dragMoved = false;
        _dragTimer.Stop();
        Root.ReleasePointerCaptures();
    }

    private void DragTimer_Tick()
    {
        if (!_isDraggingWindow)
        {
            _dragTimer.Stop();
            return;
        }
        if (!NativeMethods.IsLeftButtonDown())
        {
            bool moved = _dragMoved;
            EndWindowDrag();
            if (!moved) HandleBlankClick(_pendingClickX, _pendingClickY, _pendingClickPlaceholder);
            return;
        }
        if (!NativeMethods.GetCursorPos(out var cursor)) return;
        int dx = cursor.X - _dragStartCursorX;
        int dy = cursor.Y - _dragStartCursorY;
        if (!_dragMoved && Math.Abs(dx) + Math.Abs(dy) <= 3) return;
        if (!_dragMoved) _dragMoved = true;
        AppWindow.Move(new PointInt32(_dragStartWindow.X + dx, _dragStartWindow.Y + dy));
    }

    private bool IsPlaceholderSlot(Point hostPoint)
    {
        if (_items.Count <= 0 || hostPoint.X < 0 || hostPoint.Y < 0 || hostPoint.X >= Columns * TileWidth)
            return false;
        double tileHeight = TileMetrics.TileHeight;
        int row = (int)(hostPoint.Y / tileHeight);
        int column = (int)(hostPoint.X / TileWidth);
        int rows = (_items.Count + Columns - 1) / Columns;
        if (row < 0 || row >= rows || column < 0 || column >= Columns) return false;
        return row * Columns + column >= _items.Count;
    }

    private void HandleBlankClick(double x, double y, bool placeholder)
    {
        long now = Environment.TickCount64;
        bool doubleClick = _lastBlankClickValid &&
                           now - _lastBlankClickTick <= 520 &&
                           Math.Abs(x - _lastBlankClickX) <= 12 &&
                           Math.Abs(y - _lastBlankClickY) <= 12 &&
                           placeholder == _lastBlankClickPlaceholder;
        if (doubleClick)
        {
            _lastBlankClickValid = false;
            bool shouldHide = placeholder
                ? _preferences.HideOnDoubleClickPlaceholder
                : _preferences.HideOnDoubleClickBlank;
            if (shouldHide)
            {
                HidePanel();
                return;
            }
        }
        else
        {
            _lastBlankClickValid = true;
            _lastBlankClickTick = now;
            _lastBlankClickX = x;
            _lastBlankClickY = y;
            _lastBlankClickPlaceholder = placeholder;
        }
        FocusSearchSink();
    }

    private void MaybeHideAfterMouseLeave()
    {
        if (!_preferences.HideOnMouseLeave || _closed || _isDraggingWindow || _menuOpen || _systemDialogOpen ||
            _operationOpen ||
            !NativeMethods.IsWindowVisible(_hwnd))
            return;
        if (!NativeMethods.GetCursorPos(out var cursor) ||
            !NativeMethods.GetWindowRect(_hwnd, out var bounds))
            return;
        bool inside = cursor.X >= bounds.Left && cursor.X < bounds.Right &&
                      cursor.Y >= bounds.Top && cursor.Y < bounds.Bottom;
        if (inside)
        {
            _pointerWasInside = true;
            return;
        }
        if (!_pointerWasInside) return;
        _pointerWasInside = false;
        HidePanel();
    }

    private void MaybeHideAfterFocusLoss()
    {
        if (!_preferences.HideOnFocusLost || _closed || _menuOpen || _isDraggingWindow || _systemDialogOpen ||
            _operationOpen ||
            !NativeMethods.IsWindowVisible(_hwnd))
            return;
        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == _hwnd) return;
        if (foreground != IntPtr.Zero)
        {
            _ = NativeMethods.GetWindowThreadProcessId(foreground, out uint processId);
            if (processId == (uint)Environment.ProcessId) return; // A menu or popup owned by this app keeps it open.
        }
        HidePanel();
    }

    private void Root_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (!IsOverlayOpen) FocusSearchSink();
    }

    private void SearchSink_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressSearchChange) return;
        _query = SearchSink.Text.Trim();
        if (!_loaded) return;
        RefreshFilter(resetSelection: true, selectPath: null, resetScroll: true);
    }

    private bool IsInsideCard(DependencyObject? source)
    {
        for (var node = source; node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is Grid grid && _cardRoots.Contains(grid)) return true;
            if (ReferenceEquals(node, Root)) break;
        }
        return false;
    }

    private static bool IsDescendantOf(DependencyObject source, DependencyObject ancestor)
    {
        for (var node = source; node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (ReferenceEquals(node, ancestor)) return true;
        }
        return false;
    }

    private static bool IsKeyDown(VirtualKey key) =>
        (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key) &
         CoreVirtualKeyStates.Down) == CoreVirtualKeyStates.Down;

    private static bool TryDigit(VirtualKey key, out int digit)
    {
        if (key is >= VirtualKey.Number0 and <= VirtualKey.Number9)
        {
            digit = (int)key - (int)VirtualKey.Number0;
            return true;
        }
        if (key is >= VirtualKey.NumberPad0 and <= VirtualKey.NumberPad9)
        {
            digit = (int)key - (int)VirtualKey.NumberPad0;
            return true;
        }
        digit = 0;
        return false;
    }

    private void ClearSearch()
    {
        _query = "";
        _suppressSearchChange = true;
        SearchSink.Text = "";
        _suppressSearchChange = false;
        RefreshFilter(resetSelection: true, selectPath: null, resetScroll: true);
        FocusSearchSink();
    }

    // ---------------------------------------------------------------- library / filtering

    private async Task ReloadLibraryAsync(bool initial, string? selectPath, string? preferredTab, bool resetScroll)
    {
        try
        {
            var snapshot = await _store.LoadAsync().ConfigureAwait(true);
            _snapshot = snapshot;
            RefreshMini();
            _tabNames.Clear();
            foreach (var category in OrderedCategories())
            {
                if (!string.Equals(category.Name, "全部", StringComparison.Ordinal))
                    _tabNames.Add(category.Name);
            }

            _tabNames.Add("全部");
            bool tabChanged = false;
            if (preferredTab is not null && _tabNames.Contains(preferredTab, StringComparer.Ordinal))
            {
                tabChanged = !string.Equals(_tab, preferredTab, StringComparison.Ordinal);
                _tab = preferredTab;
            }
            else if (initial && _requestedInitialTab is not null &&
                     _tabNames.Contains(_requestedInitialTab, StringComparer.Ordinal))
            {
                _tab = _requestedInitialTab;
            }
            else if (!_tabNames.Contains(_tab, StringComparer.Ordinal))
            {
                _tab = "全部";
                tabChanged = true;
            }

            _loaded = true;
            _loading = false;
            LoadingLayer.Visibility = Visibility.Collapsed;
            RefreshFilter(resetSelection: true, selectPath: selectPath, resetScroll: initial || resetScroll || tabChanged);
            InstallManageMenu();
            if (IsManagerOpen)
            {
                ResolveManagerScope();
                RefreshManagerSidebar();
                RefreshManagerGallery(resetScroll: false);
                UpdateManagerToolbar();
                UpdateManagerPageVisibility();
                if (_managerSettingsOpen) LoadManagerSettings();
            }
            DispatcherQueue.TryEnqueue(FocusSearchSink);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _loading = false;
            LoadingLayer.Visibility = Visibility.Collapsed;
            if (_snapshot is null)
            {
                EmptyHint.Text = "读取图库失败\n" + error.Message;
                EmptyHint.Visibility = Visibility.Visible;
            }
            ShowToast("读取图库失败：" + error.Message);
        }
    }

    private List<Sticker> ComputeFilteredItems()
    {
        if (_snapshot is null) return new List<Sticker>();
        IEnumerable<Sticker> source = _snapshot.Images;
        if (!string.Equals(_tab, "全部", StringComparison.Ordinal))
            source = source.Where(item => item.Categories.Contains(_tab, StringComparer.Ordinal));
        return SearchItems(source,_query,false).ToList();
    }

    private void RefreshFilter(bool resetSelection, string? selectPath, bool resetScroll)
    {
        string? previousPath = selectPath ?? (resetSelection ? null : CurrentSticker?.Name);
        _items = ComputeFilteredItems();

        int nextIndex = 0;
        if (_items.Count == 0)
        {
            nextIndex = -1;
        }
        else if (previousPath is not null)
        {
            var found = _items.FindIndex(item => string.Equals(item.Name, previousPath, StringComparison.OrdinalIgnoreCase));
            nextIndex = found >= 0 ? found : 0;
        }
        _selectedIndex = nextIndex;

        BuildTabs();
        RebuildStickerGrid();
        UpdateSearchUi();
        UpdateEmptyState();
        // The manager owns its own filtered gallery and selection.

        if (resetScroll)
        {
            DispatcherQueue.TryEnqueue(() => StickerScroll.ChangeView(null, 0, null, true));
        }
    }

    private void UpdateSearchUi()
    {
        bool active = _query.Length > 0;
        SearchChip.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        if (active)
            SearchChipText.Text = $"搜索 “{_query}”  ·  {_items.Count} 个结果  ·  " + (_items.Count==0 && _tab!="全部" ? "点此搜全库" : "Esc 清除");
        SearchChip.IsHitTestVisible=active && _items.Count==0 && _tab!="全部";
    }

    private void UpdateEmptyState()
    {
        LoadingLayer.Visibility = _loading ? Visibility.Visible : Visibility.Collapsed;
        if (_loading)
        {
            EmptyHint.Visibility = Visibility.Collapsed;
            return;
        }
        if (_items.Count > 0)
        {
            EmptyHint.Visibility = Visibility.Collapsed;
            return;
        }

        EmptyHint.Visibility = Visibility.Visible;
        if (_query.Length > 0)
            EmptyHint.Text = $"没有找到包含“{_query}”的表情\n按 Esc 清除搜索，或换一个关键词试试";
        else if (!string.Equals(_tab, "全部", StringComparison.Ordinal))
            EmptyHint.Text = $"“{_tab}”里还没有表情\n右键一张表情，把它加入这个分类";
        else if (_snapshot is null)
            EmptyHint.Text = "读取图库失败";
        else
            EmptyHint.Text = "图库还是空的\n按 Ctrl+V、右键，或点击侧边栏顶部的吉祥物按钮从剪贴板添加图片";
    }

    // ---------------------------------------------------------------- tabs

    private void SwitchTab(string name, bool focus = true)
    {
        if (!_tabNames.Contains(name, StringComparer.Ordinal) ||
            string.Equals(name, _tab, StringComparison.Ordinal))
        {
            if (focus) FocusSearchSink();
            return;
        }
        _tab = name;
        RefreshFilter(resetSelection: true, selectPath: null, resetScroll: true);
        if (focus) FocusSearchSink();
    }

    private void SwitchTabRelative(int delta)
    {
        int index = _tabNames.IndexOf(_tab);
        int next = Math.Clamp(index + delta, 0, _tabNames.Count - 1);
        if (next == index)
        {
            FocusSearchSink();
            return;
        }
        SwitchTab(_tabNames[next], focus: false);
        FocusSearchSink();
    }

    private void BuildTabs()
    {
        Tabs.Children.Clear();
        _tabVisuals.Clear();
        Border? selectedVisual = null;
        var orderedNames = _tabNames;

        foreach (var name in orderedNames)
        {
            bool selected = string.Equals(name, _tab, StringComparison.Ordinal);
            var label = new TextBlock
            {
                Text = name,
                FontFamily = _fontFamily,
                FontSize = SidebarTabFontSize,
                FontWeight = selected ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
                Foreground = selected ? _accentBrush : _sidebarTabBrush,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                IsHitTestVisible = false,
            };
            var tab = new Border
            {
                Height = selected ? SidebarSelectedTabHeight : SidebarTabHeight,
                Margin = selected ? new Thickness(0, SidebarSelectedTabGap, 0, 0) : new Thickness(0),
                Background = selected ? _palePinkBrush : _transparentBrush,
            };
            AutomationProperties.SetName(tab, name + " 分类");
            if (_sidebarTips) ToolTipService.SetToolTip(tab, name);

            if (selected)
            {
                // The label stays centred on the whole sidebar; a 23 px stepped fade block
                // (pale pink -> panel pink) sits on the right edge of the selected block.
                var content = new Grid();
                content.Children.Add(new Border
                {
                    Width = SidebarFadeWidth,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Background = (Brush)Root.Resources["SidebarSelectedFadeBrush"],
                    IsHitTestVisible = false,
                });
                content.Children.Add(label);
                tab.Child = content;
                selectedVisual = tab;
            }
            else
            {
                tab.Child = label;
            }

            string capturedName = name;
            tab.Tapped += (_, _) => SwitchTab(capturedName);
            Tabs.Children.Add(tab);
            _tabVisuals.Add(new TileTab(name, tab, selected));
        }

        if (selectedVisual is not null)
        {
            DispatcherQueue.TryEnqueue(() => selectedVisual.StartBringIntoView());
        }
    }

    // ---------------------------------------------------------------- sticker grid

    private CardVisual CreateCard(int index)
    {
        var item = _items[index];
        var metrics = TileMetrics;
        var root = new Grid
        {
            Width = TileWidth,
            Height = metrics.TileHeight,
            Background = _transparentBrush,
            UseLayoutRounding = true,
        };
        AutomationProperties.SetName(root, string.IsNullOrWhiteSpace(item.Keywords) ? item.Name : $"{item.Name} {item.Keywords}");

        var outline = new Border
        {
            Width = TileWidth,
            Height = metrics.OutlineHeight,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            BorderThickness = new Thickness(8),
            BorderBrush = _transparentBrush,
            IsHitTestVisible = false,
        };
        root.Children.Add(outline);

        var placeholder = CreatePlaceholder();
        var image = new Image
        {
            Width = metrics.ImageWidth,
            Height = metrics.ImageHeight,
            Stretch = Stretch.Uniform,
        };
        var imageHost = new Grid
        {
            Width = metrics.ImageWidth,
            Height = metrics.ImageHeight,
            Margin = new Thickness(0, metrics.ImageTop, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Background = _transparentBrush,
        };
        imageHost.Children.Add(placeholder);
        imageHost.Children.Add(image);
        root.Children.Add(imageHost);

        // Most cards never show their menu. Build it with current categories on demand.
        root.ContextRequested += (_, args) =>
        {
            args.Handled = true;
            HideStickerPreview();
            var menu = BuildTileMenu(item, index);
            if (args.TryGetPosition(root, out var pt)) menu.ShowAt(root, pt);
            else menu.ShowAt(root);
        };

        AttachStickerPreview(root, item);
        root.Tapped += (_, e) =>
        {
            SelectByIndex(index, scrollIntoView: false);
        };
        root.DoubleTapped += async (_, e) =>
        {
            e.Handled = true;
            SelectByIndex(index, scrollIntoView: false);
            await InsertSelectedAsync();
        };
        ToolTipService.SetToolTip(root, string.IsNullOrWhiteSpace(item.Keywords)
            ? item.Name
            : $"{item.Name}{Environment.NewLine}{item.Keywords}");

        return new CardVisual(index, item, root, outline, image, placeholder);
    }

    private Viewbox CreatePlaceholder()
    {
        var white = new Grid
        {
            Width = 150,
            Height = 100,
            Background = _whiteBrush,
        };
        var shape = new Microsoft.UI.Xaml.Shapes.Path
        {
            Data = (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry),
                "M 18,18 H 132 V 78 L 100,46 L 58,79 L 32,58 L 18,78 Z")!,
            Fill = (Brush)Root.Resources["PanelPinkBrush"],
        };
        white.Children.Add(shape);
        return new Viewbox
        {
            Child = white,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
        };
    }

    private async Task LoadCardThumbnailAsync(CardVisual card, CancellationToken token)
    {
        try
        {
            int decodeWidth = (int)Math.Ceiling(TileMetrics.ImageWidth * 2);
            var bitmap = await _thumbnails.LoadAsync(card.Item.Path, decodeWidth, token).ConfigureAwait(true);
            if (bitmap is null || token.IsCancellationRequested) return;
            if (_disableAnimations && bitmap.IsAnimatedBitmap) bitmap.Stop();
            card.Image.Source = bitmap;
            card.Placeholder.Visibility = Visibility.Collapsed;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or COMException)
        {
            card.Placeholder.Visibility = Visibility.Visible;
        }
    }

    private void StickerScroll_ViewChanged(object sender, ScrollViewerViewChangedEventArgs e)
        => UpdateQuickViewport();

    private void SelectByIndex(int index, bool scrollIntoView, bool updateFocus = true)
    {
        if (index < 0 || index >= _items.Count) return;
        _selectedIndex = index;
        UpdateSelectionVisuals();
        if (scrollIntoView) ScrollToQuickItem(index);
        if (updateFocus) _ = FocusSearchSinkAfterUi();
    }

    private async Task FocusSearchSinkAfterUi()
    {
        await Task.Yield();
        FocusSearchSink();
    }

    private void UpdateSelectionVisuals()
    {
        foreach (var card in _cards)
            card.Outline.BorderBrush = card.Index == _selectedIndex ? _selectedFrameBrush : _transparentBrush;
    }

    private void MoveSelection(VirtualKey key)
    {
        if (_items.Count == 0) return;
        int index = _selectedIndex;
        if (index < 0) index = 0;
        int next = key switch
        {
            VirtualKey.Left => index - 1,
            VirtualKey.Right => index + 1,
            VirtualKey.Up => index - Columns,
            VirtualKey.Down => index + Columns,
            _ => index,
        };
        if (next < 0 || next >= _items.Count) return;
        SelectByIndex(next, scrollIntoView: true, updateFocus: false);
    }

    // ---------------------------------------------------------------- context menus

    private MenuFlyout BuildTileMenu(Sticker item, int index)
    {
        var menu = CreateMenu();
        menu.Items.Add(CreateMenuItem("添加 / 编辑标签…", () => OpenTagDialog(item)));
        menu.Items.Add(CreateMenuItem("查找相似版本…", () => _ = SearchByImageAsync(item)));
        menu.Items.Add(CreateMenuItem("识别图中文字…", () => _ = RecognizeTextAsync(item)));
        menu.Items.Add(CreateMenuItem(RatioMenuLabel(), () => ChangeSizeMode(NextSizeMode(_sizeMode))));

        var join = new MenuFlyoutSubItem
        {
            Text = "加入分类",
            FontSize = 19,
            FontFamily = _fontFamily,
            Foreground = (Brush)Root.Resources["BodyInkBrush"],
        };
        var available = _tabNames.Where(name => name != "全部")
            .Where(name => !item.Categories.Contains(name, StringComparer.Ordinal))
            .ToList();
        if (available.Count == 0)
        {
            join.Items.Add(new MenuFlyoutItem { Text = "（已经是所有分类的成员）", IsEnabled = false });
        }
        else
        {
            foreach (var name in available)
            {
                string capturedName = name;
                var member = CreateMenuItem(name, () => _ = AddToCategoryAsync(item, capturedName));
                join.Items.Add(member);
            }
        }
        menu.Items.Add(join);

        if (!string.Equals(_tab, "全部", StringComparison.Ordinal) &&
            item.Categories.Contains(_tab, StringComparer.Ordinal))
        {
            string capturedTab = _tab;
            menu.Items.Add(CreateMenuItem($"从“{capturedTab}”移出", () => _ = RemoveFromCategoryAsync(item, capturedTab)));
        }

        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(CreateMenuItem("从剪贴板添加图片", () => _ = TryImportClipboardAsync(explicitRequest: true)));
        menu.Items.Add(CreateMenuItem("复制文件路径", () => CopyFilePath(item)));
        menu.Items.Add(CreateMenuItem("在资源管理器中显示", () => RevealInExplorer(item)));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(CreateDeleteMenuItem(item));

        // The index only lives until this card is rebuilt. Selecting here keeps the
        // highlighted border in sync with the item the menu will act on.
        menu.Opening += (_, _) =>
        {
            if (index >= 0 && index < _items.Count) SelectByIndex(index, scrollIntoView: false);
        };
        return menu;
    }

    private static void CopyFilePath(Sticker item)
    {
        var package = new DataPackage();
        package.SetText(item.Path);
        Clipboard.SetContent(package);
        try { Clipboard.Flush(); } catch { /* The text is on the clipboard for the current process already. */ }
    }

    private void RevealInExplorer(Sticker item)
    {
        if (!File.Exists(item.Path))
        {
            ShowToast("图片文件已经不存在。");
            return;
        }
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{item.Path}\"") { UseShellExecute = true });
    }

    private void ChangeSizeMode(StickerSizeMode mode)
    {
        if (!_loaded)
        {
            _sizeMode = mode;
            return;
        }
        _sizeMode = mode;
        var previous = CurrentSticker?.Name;
        RefreshFilter(resetSelection: true, selectPath: previous, resetScroll: false);
        var metrics = TileMetrics;
        ShowToast($"已切换为{SizeModeName}（字号 {SidebarTabFontSize:0}，图片 {metrics.ImageWidth:0}×{metrics.ImageHeight:0}）");
        UpdateManagerLabels();
        // The blank-area context menu carries the current mode label, so refresh it
        // after the open menu has dismissed.
        DispatcherQueue.TryEnqueue(InstallBlankMenu);
        DispatcherQueue.TryEnqueue(InstallManageMenu);
        DispatcherQueue.TryEnqueue(FocusSearchSink);
    }

    private MenuFlyout CreateDpiMenu()
    {
        var menu = CreateMenu();
        var display = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
        int maxDpi = MaxFittingDpi(display.WorkArea);
        int autoEffective = Math.Min(_systemDpi, maxDpi);
        var auto = new ToggleMenuFlyoutItem
        {
            Text = autoEffective == _systemDpi
                ? $"跟随系统（{DpiPercent(autoEffective)}）"
                : $"跟随系统 · 屏幕限制（{DpiPercent(autoEffective)}）",
            IsChecked = _dpiOverride is null,
            FontSize = 19,
            FontFamily = _fontFamily,
            Foreground = (Brush)Root.Resources["BodyInkBrush"],
        };
        auto.Click += (_, _) => ChangePanelDpi(null);
        menu.Items.Add(auto);
        menu.Items.Add(new MenuFlyoutSeparator());

        foreach (int dpi in DpiPresets)
        {
            bool fits = dpi <= maxDpi;
            var item = new ToggleMenuFlyoutItem
            {
                Text = $"{DpiPercent(dpi)}（{dpi} DPI）" + (fits ? "" : " · 屏幕放不下"),
                IsChecked = _dpiOverride == dpi,
                IsEnabled = fits || _dpiOverride == dpi,
                FontSize = 19,
                FontFamily = _fontFamily,
                Foreground = (Brush)Root.Resources["BodyInkBrush"],
            };
            int captured = dpi;
            item.Click += (_, _) => ChangePanelDpi(captured);
            menu.Items.Add(item);
        }
        return menu;
    }

    private void ChangePanelDpi(int? dpi)
    {
        if (_dpiOverride == dpi) return;
        _preferences = _preferences with { Dpi = dpi };
        _dpiOverride = dpi;
        string? saveError = SavePreferences();

        ApplyPanelDpi(keepCenter: true);
        UpdateManagerLabels();
        ShowToast(saveError is null ? "面板 DPI：" + DpiSummary() : "DPI 已应用，但设置保存失败：" + saveError);
        DispatcherQueue.TryEnqueue(() =>
        {
            if (ManagerLayer.Visibility == Visibility.Visible)
                DpiButton.Focus(FocusState.Programmatic);
        });
    }

    // ---------------------------------------------------------------- store actions

    private async Task AddToCategoryAsync(Sticker item, string category)
    {
        try
        {
            await RunLibraryEditAsync(new LibraryCommand("add", Paths: new[] { item.Path }, Value: category))
                .ConfigureAwait(true);
            await ReloadLibraryAsync(initial: false, selectPath: item.Name, preferredTab: null, resetScroll: false)
                .ConfigureAwait(true);
            ShowToast($"已把这张表情加入“{category}”");
        }
        catch (Exception error)
        {
            ShowToast("加入分类失败：" + error.Message);
        }
    }

    private async Task RemoveFromCategoryAsync(Sticker item, string category)
    {
        try
        {
            await RunLibraryEditAsync(new LibraryCommand("remove", Paths: new[] { item.Path }, Category: category))
                .ConfigureAwait(true);
            await ReloadLibraryAsync(initial: false, selectPath: item.Name, preferredTab: null, resetScroll: false)
                .ConfigureAwait(true);
            ShowToast($"已从“{category}”移出");
        }
        catch (Exception error)
        {
            ShowToast("移出分类失败：" + error.Message);
        }
    }

    private async Task TryImportClipboardAsync(bool explicitRequest)
    {
        if (!_loaded || _operationOpen || _importing) return;
        _importing = true;
        try
        {
            DataPackageView? view = null;
            for (int i = 0; i < 4; ++i)
            {
                try { view = Clipboard.GetContent(); break; }
                catch (COMException) when (i < 3) { await Task.Delay(70); }
            }
            if (view is null) return;
            var data = await ReadClipboardImagesAsync(view);
            if (data.Paths.Count == 0 && data.TempBitmap is null)
            {
                if (explicitRequest) ShowToast("剪贴板里没有可导入的图片。");
                return;
            }
            string? category = IsManagerOpen ? ManagerInCategoryScope ? _managerScope : null : _tab == "全部" ? null : _tab;
            await ImportDroppedAsync(data, category);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            ShowToast("添加失败：" + error.Message);
        }
        finally { _importing = false; }
    }

    private static async Task<ExternalDropData> ReadClipboardImagesAsync(DataPackageView view)
    {
        var data = new ExternalDropData();
        if (view.Contains(StandardDataFormats.StorageItems))
        {
            foreach (var item in await view.GetStorageItemsAsync())
                if (item is StorageFile file && ImportableExtensions.Contains(Path.GetExtension(file.Name)) &&
                    !string.IsNullOrWhiteSpace(file.Path))
                    data.Paths.Add(file.Path);
        }
        // Never follow a copied web link or recurse into a copied directory on a right-click.
        if (data.Paths.Count == 0 && view.Contains(StandardDataFormats.Bitmap))
            data.TempBitmap = await SaveDroppedBitmapAsync(view);
        return data;
    }

    // ---------------------------------------------------------------- inserting / hiding

    private async Task InsertSelectedAsync()
    {
        await InsertStickerAsync(CurrentSticker);
    }

    private void HideOrClose()
    {
        HidePanel();
    }

    private void HidePanel()
    {
        if (_closed) return;
        HideStickerPreview();
        _focusHideTimer.Stop();
        EndWindowDrag();
        _lastBlankClickValid = false;
        if (DialogLayer.Visibility == Visibility.Visible) CloseDialog();
        if (ManagerLayer.Visibility == Visibility.Visible) CloseManager();
        if (!_sendingSticker) ClearPasteSession();
        AppWindow.Hide();
        LeaveMini();
        if (!_sendingSticker && !CanWake) Close();
    }

    // ---------------------------------------------------------------- library manager

    private Sticker? ManagerSelectedSticker =>
        _managerSelectedIndex >= 0 && _managerSelectedIndex < _managerItems.Count
            ? _managerItems[_managerSelectedIndex]
            : null;

    private void ResolveManagerScope()
    {
        if (_managerScope.StartsWith(SmartPrefix,StringComparison.Ordinal)) return;
        if (_managerScope == ManagerAllScope || _managerScope == ManagerFavoritesScope) return;
        if (_snapshot is not null &&
            _snapshot.Categories.Any(category => string.Equals(category.Name, _managerScope, StringComparison.Ordinal)))
            return;
        _managerScope = ManagerAllScope;
    }

    private void RefreshManagerSidebar()
    {
        if (_snapshot is not null && _managerCategorySelect)
        {
            var existing = new HashSet<string>(_snapshot.Categories.Select(category => category.Name), StringComparer.Ordinal);
            _managerSelectedCategories.RemoveWhere(name => !existing.Contains(name));
        }
        _sidebarCts.Cancel();
        _sidebarCts.Dispose();
        _sidebarCts = new CancellationTokenSource();
        _sidebarInsertLine = null;
        _sidebarDropHighlight = null;
        _sidebarDropHoverCategory = null;
        ManagerSidebar.Children.Clear();
        _categoryIcons=null;
        SidebarMode.Content=_iconsOnly ? "文字侧栏" : "图标侧栏";
        AddManagerSidebarItem("全部表情", "\uE80F", ManagerAllScope);
        AddManagerSidebarItem("收藏", "\uE734", ManagerFavoritesScope);
        AddManagerSidebarItem("新建分类夹", "\uE710", null, action: true);

        if (_snapshot is not null && _snapshot.Categories.Length > 0)
        {
            ManagerSidebar.Children.Add(new TextBlock
            {
                Text = "分类夹",
                Margin = new Thickness(12, 12, 0, 4),
                FontSize = 13,
                Foreground = (Brush)Root.Resources["MutedRoseBrush"],
            });
            if (_iconsOnly)
            {
                _categoryIcons=new Grid();
                for(int i=0;i<3;i++) _categoryIcons.ColumnDefinitions.Add(new ColumnDefinition());
                ManagerSidebar.Children.Add(_categoryIcons);
            }
            foreach(var category in OrderedCategories())
                AddManagerSidebarItem((_browsing.Pins.Contains(category.Name) ? "↑ " : "")+category.Name, "\uE8B7", category.Name, category: category);
        }
    }

    private void AddManagerSidebarItem(string label, string glyph, string? scope, bool action = false, Category? category = null)
    {
        string? categoryName = category?.Name;
        bool categorySelected = categoryName is not null && _managerCategorySelect && _managerSelectedCategories.Contains(categoryName);
        bool selected = !action && !_managerSettingsOpen && !_managerCategorySelect &&
            string.Equals(scope, _managerScope, StringComparison.Ordinal);
        bool active = selected || categorySelected;
        var dark = (Brush)Root.Resources["BodyInkBrush"];
        FrameworkElement icon;
        if (category is not null && !string.IsNullOrEmpty(category.IconPath))
        {
            var image = new Image
            {
                Width = 20,
                Height = 20,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
            };
            _ = LoadSidebarCategoryIconAsync(image, category.IconPath, _sidebarCts.Token);
            icon = image;
        }
        else if (category is not null && !string.IsNullOrWhiteSpace(category.Icon))
        {
            icon = new TextBlock
            {
                Text = category.Icon,
                FontFamily = EmojiFont,
                FontSize = 16,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = active ? _accentBrush : dark,
                IsHitTestVisible = false,
            };
        }
        else
        {
            icon = new FontIcon
            {
                Glyph = glyph,
                FontSize = 18,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = active ? _accentBrush : dark,
                IsHitTestVisible = false,
            };
        }
        var text = new TextBlock
        {
            Text = label,
            Margin = new Thickness(12, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 17,
            Foreground = active ? _accentBrush : dark,
            TextTrimming = TextTrimming.CharacterEllipsis,
            IsHitTestVisible = false,
        };
        var content = new Grid();
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.Children.Add(icon);
        Grid.SetColumn(text, 1);
        content.Children.Add(text);

        var item = new Border
        {
            Height = 42,
            Padding = new Thickness(10, 0, 10, 0),
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(categorySelected ? 2 : 1),
            BorderBrush = categorySelected ? _accentBrush : _transparentBrush,
            Background = active ? _palePinkBrush : _transparentBrush,
            Child = content,
        };
        AutomationProperties.SetName(item, label);
        if (!_iconsOnly || _sidebarTips || category==null) ToolTipService.SetToolTip(item, action ? "新建分类夹" : label);
        var hover = new SolidColorBrush(Color.FromArgb(255, 252, 236, 239));
        void ResetLook()
        {
            bool catSelected = categoryName is not null && _managerCategorySelect && _managerSelectedCategories.Contains(categoryName);
            bool scoped = !action && !_managerSettingsOpen && !_managerCategorySelect &&
                string.Equals(scope, _managerScope, StringComparison.Ordinal);
            item.Background = scoped || catSelected ? _palePinkBrush : _transparentBrush;
            if (category is not null)
            {
                item.BorderThickness = new Thickness(catSelected ? 2 : 1);
                item.BorderBrush = catSelected ? _accentBrush : _transparentBrush;
            }
        }
        item.PointerEntered += (_, _) =>
        {
            if (_sidebarDropHighlight != item) item.Background = hover;
        };
        item.PointerExited += (_, _) =>
        {
            if (_sidebarDropHighlight != item) ResetLook();
        };

        if (category is not null)
        {
            string capturedCategory = categoryName!;
            if (!_managerCategorySelect)
            {
                item.CanDrag = true;
                item.DragStarting += (_, args) => OnCategoryDragStarting(capturedCategory, args);
                item.DropCompleted += (_, _) => EndCategoryDrag();
                item.ContextFlyout = BuildCategoryMenu(category);
            }
            item.AllowDrop = !_managerCategorySelect;
            item.DragOver += (_, args) => CategoryItem_DragOver(item, capturedCategory, args);
            item.Drop += (_, args) => CategoryItem_Drop(item, category, args);
            item.DragLeave += (_, _) => ClearSidebarDropHover();
            item.Tapped += (_, _) =>
            {
                if (_managerCategorySelect) ToggleCategorySelection(capturedCategory);
                else SelectManagerScope(capturedCategory);
            };
        }
        else if (action)
        {
            item.Tapped += (_, _) =>
            {
                if (_managerCategorySelect) return;
                OpenCategoryDialog();
            };
        }
        else if (scope is not null)
        {
            string capturedScope = scope;
            item.Tapped += (_, _) =>
            {
                if (_managerCategorySelect) return;
                SelectManagerScope(capturedScope);
            };
        }
        if (_categoryIcons!=null && category!=null) AddSidebarIcon(item,icon);
        else ManagerSidebar.Children.Add(item);
    }

    private async Task LoadSidebarCategoryIconAsync(Image image, string path, CancellationToken token)
    {
        try
        {
            var bitmap = await _thumbnails.LoadAsync(path, 48, token).ConfigureAwait(true);
            if (bitmap is null || token.IsCancellationRequested) return;
            image.Source = bitmap;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or COMException)
        {
        }
    }

    private MenuFlyout BuildCategoryMenu(Category category)
    {
        var menu = CreateMenu();
        string name = category.Name;
        string headingText = !string.IsNullOrWhiteSpace(category.Icon) ? category.Icon + "  " + name : name;
        menu.Items.Add(new MenuFlyoutItem
        {
            Text = headingText,
            IsEnabled = false,
            FontSize = 19,
            FontFamily = _fontFamily,
            Foreground = (Brush)Root.Resources["BodyInkBrush"],
        });
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(CreateMenuItem(_browsing.Pins.Contains(name) ? "取消置顶" : "置顶分类",()=>TogglePin(name)));
        menu.Items.Add(CreateMenuItem("批量选择", () => EnterCategoryMultiSelect(name)));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(CreateMenuItem("重命名", () => OpenRenameCategoryDialog(name)));
        menu.Items.Add(CreateMenuItem("自定义 Emoji 图标…", () => OpenCategoryIconDialog(name, category.Icon)));
        menu.Items.Add(CreateMenuItem("恢复默认图标", () => _ = RestoreCategoryIconAsync(name)));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(CreateMenuItem("导出此分类夹…", () => _ = ExportCategoryAsync(name)));
        menu.Items.Add(new MenuFlyoutSeparator());
        var delete = CreateMenuItem("删除分类夹", () => OpenDeleteCategoryDialog(name));
        delete.Foreground = (Brush)Root.Resources["DangerInkBrush"];
        menu.Items.Add(delete);
        return menu;
    }

    private void SelectManagerScope(string scope)
    {
        ExitManagerMultiSelect();
        if (_managerCategorySelect) ExitCategoryMultiSelect();
        _managerScope = scope;
        _managerSettingsOpen = false;
        UpdateManagerPageVisibility();
        RefreshManagerSidebar();
        RefreshManagerGallery(resetScroll: true);
        UpdateManagerToolbar();
    }

    private int FindCategoryIndex(string name)
    {
        if (_snapshot is null) return -1;
        for (int index = 0; index < _snapshot.Categories.Length; index++)
            if (string.Equals(_snapshot.Categories[index].Name, name, StringComparison.Ordinal)) return index;
        return -1;
    }

    private async Task RestoreCategoryIconAsync(string category)
    {
        try
        {
            await RunLibraryEditAsync(new LibraryCommand("category_icon", Category: category)).ConfigureAwait(true);
            await ReloadLibraryAsync(initial: false, selectPath: CurrentSticker?.Name, preferredTab: null, resetScroll: false)
                .ConfigureAwait(true);
            ShowToast("已恢复默认图标");
        }
        catch (Exception error)
        {
            ShowToast("恢复默认图标失败：" + error.Message);
        }
    }

    private async Task ExportCategoryAsync(string category)
    {
        if (_snapshot is null) return;
        var paths = _snapshot.Images
            .Where(item => item.Categories.Contains(category, StringComparer.Ordinal))
            .Select(item => item.Path).ToArray();
        if (paths.Length == 0)
        {
            ShowToast("这个分类夹里还没有表情。");
            return;
        }
        await ExportManagerFilesAsync(paths).ConfigureAwait(true);
    }

    private List<Sticker> ComputeManagerItems()
    {
        if (_snapshot is null) return new List<Sticker>();
        IEnumerable<Sticker> source = _snapshot.Images;
        if (_managerScope == ManagerFavoritesScope)
            source = source.Where(item => _favorites.Contains(item.Name));
        else if (_managerScope.StartsWith(SmartPrefix,StringComparison.Ordinal))
            source=SmartItems(ScopeTitle,source);
        else if (_managerScope != ManagerAllScope)
            source = source.Where(item => item.Categories.Contains(_managerScope, StringComparer.Ordinal));
        source=SearchItems(source,_managerSearch,true);
        source = _managerFilter switch
        {
            ManagerFilter.Uncategorized => source.Where(item => item.Categories.Length == 0),
            ManagerFilter.Tagged => source.Where(item => !string.IsNullOrWhiteSpace(item.Keywords)),
            ManagerFilter.Untagged => source.Where(item => string.IsNullOrWhiteSpace(item.Keywords)),
            ManagerFilter.Animated => source.Where(s=>s.Animated),
            ManagerFilter.Still => source.Where(s=>!s.Animated),
            _ => source,
        };
        return source.ToList();
    }

    private void RefreshManagerGallery(bool resetScroll)
    {
        ClearCards(ManagerGalleryHost, _managerCards);
        _managerItems = ComputeManagerItems();
        UpdateScopeSummary();
        _managerSelectedIndex = -1;
        if (_managerMultiSelect && _snapshot is not null)
        {
            var existing = new HashSet<string>(_snapshot.Images.Select(sticker => sticker.Name),
                StringComparer.OrdinalIgnoreCase);
            _managerSelectedNames.RemoveWhere(name => !existing.Contains(name));
        }
        if (_managerCategorySelect && _snapshot is not null)
        {
            var existing = new HashSet<string>(_snapshot.Categories.Select(category => category.Name), StringComparer.Ordinal);
            _managerSelectedCategories.RemoveWhere(name => !existing.Contains(name));
        }
        _managerSelectionAnchor = -1;

        UpdateManagerViewport();
        UpdateManagerBatchBar();
        UpdateManagerEmptyHint();
        if (resetScroll)
            DispatcherQueue.TryEnqueue(() => ManagerGalleryScroll.ChangeView(null, 0, null, true));
    }

    private CardVisual CreateManagerCard(int index)
    {
        var item = _managerItems[index];
        var dark = (Brush)Root.Resources["BodyInkBrush"];
        var muted = (Brush)Root.Resources["MutedRoseBrush"];
        Grid root;
        Border outline;
        Image image;
        Viewbox placeholder;

        if (_managerGridView)
        {
            root = new Grid { Width = ManagerTileWidth, Height = ManagerTileHeight, Background = _transparentBrush };
            outline = new Border
            {
                Width = ManagerTileWidth,
                Height = ManagerTileHeight - 2,
                VerticalAlignment = VerticalAlignment.Top,
                BorderThickness = new Thickness(2),
                BorderBrush = _transparentBrush,
                CornerRadius = new CornerRadius(12),
                IsHitTestVisible = false,
            };
            var imageHost = new Grid
            {
                Width = ManagerTileWidth - 12,
                Height = _thumbnailSize,
                Margin = new Thickness(0, 14, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Background = _transparentBrush,
            };
            placeholder = CreatePlaceholder();
            image = new Image { Width = imageHost.Width, Height = imageHost.Height, Stretch = Stretch.Uniform };
            imageHost.Children.Add(placeholder);
            imageHost.Children.Add(image);
            root.Children.Add(outline);
            root.Children.Add(imageHost);
        }
        else
        {
            root = new Grid { Width = ManagerListWidth, Height = 68, Background = _transparentBrush };
            outline = new Border
            {
                Width = ManagerListWidth,
                Height = 64,
                Margin = new Thickness(0, 2, 0, 0),
                BorderThickness = new Thickness(2),
                BorderBrush = _transparentBrush,
                CornerRadius = new CornerRadius(10),
                IsHitTestVisible = false,
            };
            var content = new Grid
            {
                Height = 64,
                Margin = new Thickness(6, 2, 0, 0),
                VerticalAlignment = VerticalAlignment.Top,
            };
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(62) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var imageHost = new Grid
            {
                Width = 52,
                Height = 52,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Background = _transparentBrush,
            };
            placeholder = CreatePlaceholder();
            image = new Image { Width = 52, Height = 52, Stretch = Stretch.Uniform };
            imageHost.Children.Add(placeholder);
            imageHost.Children.Add(image);
            content.Children.Add(imageHost);

            var parts = new List<string>();
            if (item.Categories.Length > 0) parts.Add(string.Join(" / ", item.Categories));
            if (!string.IsNullOrWhiteSpace(item.Keywords)) parts.Add(item.Keywords);
            var nameText = new TextBlock
            {
                Text = item.Name,
                FontSize = 16,
                Foreground = dark,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var metaText = new TextBlock
            {
                Text = parts.Count > 0 ? string.Join(" · ", parts) : "暂无标签或分类",
                FontSize = 14,
                Foreground = muted,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var textStack = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Spacing = 2,
                Margin = new Thickness(14, 0, 10, 0),
            };
            textStack.Children.Add(nameText);
            textStack.Children.Add(metaText);
            Grid.SetColumn(textStack, 1);
            content.Children.Add(textStack);
            root.Children.Add(outline);
            root.Children.Add(content);
        }

        if (_managerCategorySelect)
        {
            root.ContextFlyout = null;
        }
        else if (_managerMultiSelect)
        {
            root.ContextFlyout = BuildManagerBatchMenu();
        }
        else
        {
            var menu = BuildManagerItemMenu(item, index);
            menu.Opening += (_, _) => SelectManagerIndex(index);
            root.ContextFlyout = menu;
        }
        root.CanDrag = !_managerMultiSelect && !_managerCategorySelect;
        root.DragStarting += (_, args) => OnManagerCardDragStarting(item, args);
        root.DropCompleted += (_, _) => EndGalleryDrag();
        AttachStickerPreview(root, item);
        root.Tapped += (_, _) => OnManagerCardTapped(index);
        root.DoubleTapped += async (_, args) =>
        {
            args.Handled = true;
            if (_managerMultiSelect || _managerCategorySelect) return;
            SelectManagerIndex(index);
            await InsertStickerAsync(item);
        };
        AutomationProperties.SetName(root, item.Name);
        ToolTipService.SetToolTip(root, string.IsNullOrWhiteSpace(item.Keywords)
            ? item.Name
            : item.Name + "\n" + item.Keywords);
        return new CardVisual(index, item, root, outline, image, placeholder);
    }

    private async Task LoadManagerThumbnailAsync(CardVisual card, CancellationToken token)
    {
        try
        {
            var bitmap = await _thumbnails.LoadAsync(card.Item.Path, Math.Min(720, (int)(ManagerColumnWidth * 2)), token).ConfigureAwait(true);
            if (bitmap is null || token.IsCancellationRequested) return;
            if (_disableAnimations && bitmap.IsAnimatedBitmap) bitmap.Stop();
            card.Image.Source = bitmap;
            card.Placeholder.Visibility = Visibility.Collapsed;
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void ManagerGalleryScroll_ViewChanged(object sender, ScrollViewerViewChangedEventArgs e)
        => UpdateManagerViewport();

    private void SelectManagerIndex(int index)
    {
        if (index < 0 || index >= _managerItems.Count) return;
        _managerSelectedIndex = index;
        UpdateManagerSelectionVisuals();
    }

    private bool ManagerInCategoryScope =>
        _managerScope != ManagerAllScope && _managerScope != ManagerFavoritesScope &&
        _tabNames.Contains(_managerScope, StringComparer.Ordinal);

    private void OnManagerCardTapped(int index)
    {
        if (index < 0 || index >= _managerItems.Count) return;
        if (_managerCategorySelect) return;
        bool control = IsKeyDown(VirtualKey.Control);
        bool shift = IsKeyDown(VirtualKey.Shift);
        if (shift)
        {
            if (!_managerMultiSelect)
            {
                EnterManagerMultiSelect(index);
                return;
            }
            int anchor = _managerSelectionAnchor;
            if (anchor < 0) anchor = index;
            SelectManagerRange(anchor, index, additive: control);
            return;
        }
        if (control)
        {
            if (!_managerMultiSelect) EnterManagerMultiSelect(index);
            else ToggleManagerIndex(index);
            _managerSelectionAnchor = index;
            return;
        }
        if (_managerMultiSelect)
        {
            ToggleManagerIndex(index);
            _managerSelectionAnchor = index;
            return;
        }
        SelectManagerIndex(index);
    }

    private void EnterManagerMultiSelect()
    {
        if (_operationOpen || _managerQqOpen || _managerSimilarityOpen || _managerExchangeOpen || _managerTelegramOpen || _managerWechatOpen || _managerAboutOpen) return;
        if (_managerSettingsOpen)
        {
            _managerSettingsOpen = false;
            UpdateManagerPageVisibility();
        }
        if (_managerCategorySelect) ExitCategoryMultiSelect();
        _managerMultiSelect = true;
        _managerSelectedNames.Clear();
        _managerSelectedIndex = -1;
        _managerSelectionAnchor = -1;
        ApplyManagerSelectionMode();
    }

    private void EnterManagerMultiSelect(int index)
    {
        if (index < 0 || index >= _managerItems.Count) return;
        if (_operationOpen || _managerQqOpen || _managerSimilarityOpen || _managerExchangeOpen || _managerTelegramOpen || _managerWechatOpen || _managerAboutOpen) return;
        if (_managerSettingsOpen)
        {
            _managerSettingsOpen = false;
            UpdateManagerPageVisibility();
        }
        if (_managerCategorySelect) ExitCategoryMultiSelect();
        _managerMultiSelect = true;
        _managerSelectedNames.Clear();
        _managerSelectedNames.Add(_managerItems[index].Name);
        _managerSelectedIndex = -1;
        _managerSelectionAnchor = index;
        ApplyManagerSelectionMode();
    }

    private void ExitManagerMultiSelect()
    {
        if (!_managerMultiSelect) return;
        _managerMultiSelect = false;
        _managerSelectedNames.Clear();
        _managerSelectedIndex = -1;
        _managerSelectionAnchor = -1;
        ApplyManagerSelectionMode();
    }

    private void ApplyManagerSelectionMode()
    {
        bool active = _managerMultiSelect || _managerCategorySelect;
        ManagerBatchBar.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        ManagerGalleryHost.Margin = new Thickness(20, 14, 20, active ? 82 : 24);
        foreach (var card in _managerCards)
        {
            card.Root.CanDrag = !_managerMultiSelect && !_managerCategorySelect;
            if (_managerCategorySelect) card.Root.ContextFlyout = null;
            else if (_managerMultiSelect) card.Root.ContextFlyout = BuildManagerBatchMenu();
            else InstallManagerCardMenu(card);
        }
        UpdateManagerSelectionVisuals();
        UpdateManagerBatchBar();
        UpdateManagerToolbar();
    }

    private void EnterCategoryMultiSelect(string category)
    {
        if (_operationOpen || _managerQqOpen || _managerSimilarityOpen || _managerExchangeOpen || _managerTelegramOpen || _managerWechatOpen || _managerAboutOpen) return;
        if (_managerSettingsOpen)
        {
            _managerSettingsOpen = false;
            UpdateManagerPageVisibility();
        }
        if (_managerMultiSelect) ExitManagerMultiSelect();
        _managerCategorySelect = true;
        _managerSelectedCategories.Clear();
        _managerSelectedCategories.Add(category);
        _managerSelectedIndex = -1;
        _managerSelectionAnchor = -1;
        ApplyCategorySelectionMode();
    }

    private void ExitCategoryMultiSelect()
    {
        if (!_managerCategorySelect) return;
        _managerCategorySelect = false;
        _managerSelectedCategories.Clear();
        ApplyCategorySelectionMode();
    }

    private void ApplyCategorySelectionMode()
    {
        RefreshManagerSidebar();
        ApplyManagerSelectionMode();
    }

    private void ToggleCategorySelection(string category)
    {
        if (_operationOpen || _snapshot is null) return;
        if (!_snapshot.Categories.Any(item => string.Equals(item.Name, category, StringComparison.Ordinal))) return;
        if (!_managerCategorySelect)
        {
            EnterCategoryMultiSelect(category);
            return;
        }
        if (!_managerSelectedCategories.Add(category)) _managerSelectedCategories.Remove(category);
        RefreshManagerSidebar();
        UpdateManagerBatchBar();
        UpdateManagerToolbar();
    }

    private void SelectAllManagerCategories()
    {
        if (!_managerCategorySelect || _snapshot is null) return;
        foreach (var category in _snapshot.Categories) _managerSelectedCategories.Add(category.Name);
        RefreshManagerSidebar();
        UpdateManagerBatchBar();
    }

    private void InstallManagerCardMenu(CardVisual card)
    {
        var menu = BuildManagerItemMenu(card.Item, card.Index);
        menu.Opening += (_, _) => SelectManagerIndex(card.Index);
        card.Root.ContextFlyout = menu;
    }

    private void ToggleManagerIndex(int index)
    {
        if (index < 0 || index >= _managerItems.Count) return;
        string name = _managerItems[index].Name;
        if (!_managerSelectedNames.Add(name)) _managerSelectedNames.Remove(name);
        UpdateManagerSelectionVisuals();
        UpdateManagerBatchBar();
    }

    private void SelectManagerRange(int anchor, int target, bool additive)
    {
        if (_managerItems.Count == 0) return;
        anchor = Math.Clamp(anchor, 0, _managerItems.Count - 1);
        target = Math.Clamp(target, 0, _managerItems.Count - 1);
        if (!additive) _managerSelectedNames.Clear();
        int start = Math.Min(anchor, target);
        int end = Math.Max(anchor, target);
        for (int index = start; index <= end; index++) _managerSelectedNames.Add(_managerItems[index].Name);
        UpdateManagerSelectionVisuals();
        UpdateManagerBatchBar();
    }

    private void SelectAllManagerItems()
    {
        if (!_managerMultiSelect) return;
        foreach (var item in _managerItems) _managerSelectedNames.Add(item.Name);
        _managerSelectionAnchor = _managerItems.Count > 0 ? 0 : -1;
        UpdateManagerSelectionVisuals();
        UpdateManagerBatchBar();
    }

    private Sticker[] ManagerBatchStickers() =>
        _snapshot is null
            ? []
            : _snapshot.Images.Where(sticker => _managerSelectedNames.Contains(sticker.Name)).ToArray();

    private void UpdateManagerBatchBar()
    {
        if (ManagerBatchBar is null) return;
        bool active = _managerMultiSelect || _managerCategorySelect;
        ManagerBatchBar.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        if (_managerCategorySelect)
        {
            int count = _managerSelectedCategories.Count;
            ManagerBatchCountText.Text = $"已选择 {count} 项";
            ManagerBatchActionButton.Content = "批量删除";
            AutomationProperties.SetName(ManagerBatchActionButton, "批量删除分类夹");
            ManagerBatchActionButton.IsEnabled = count > 0;
            ManagerBatchSelectAllButton.IsEnabled = (_snapshot?.Categories.Length ?? 0) > 0;
        }
        else
        {
            int visible = _managerItems.Count(i => _managerSelectedNames.Contains(i.Name));
            int hidden = _managerSelectedNames.Count - visible;
            ManagerBatchCountText.Text = hidden == 0 ? $"已选择 {visible} 项" : $"可见 {visible} 张 · 另有 {hidden} 张隐藏";
            ManagerBatchActionButton.Content = "批量操作";
            AutomationProperties.SetName(ManagerBatchActionButton, "批量操作");
            ManagerBatchActionButton.IsEnabled = _managerSelectedNames.Count > 0;
            ManagerBatchSelectAllButton.IsEnabled = _managerItems.Count > 0;
        }
    }

    private void UpdateManagerSelectionVisuals()
    {
        foreach (var card in _managerCards)
        {
            bool selected = !_managerCategorySelect && (_managerMultiSelect
                ? _managerSelectedNames.Contains(card.Item.Name)
                : card.Index == _managerSelectedIndex);
            card.Outline.BorderBrush = selected ? _accentBrush : _transparentBrush;
        }
    }

    private void ManagerMultiSelect_Click(object sender, RoutedEventArgs e)
    {
        if (_operationOpen) return;
        if (_managerCategorySelect)
        {
            ExitCategoryMultiSelect();
            ManagerSearchBox.Focus(FocusState.Programmatic);
        }
        else if (_managerMultiSelect)
        {
            ExitManagerMultiSelect();
            ManagerSearchBox.Focus(FocusState.Programmatic);
        }
        else
        {
            EnterManagerMultiSelect();
        }
    }

    private void ManagerBatchSelectAll_Click(object sender, RoutedEventArgs e)
    {
        if (_managerCategorySelect) SelectAllManagerCategories();
        else SelectAllManagerItems();
    }

    private void ManagerBatchAction_Click(object sender, RoutedEventArgs e)
    {
        if (_managerCategorySelect)
        {
            if (_managerSelectedCategories.Count == 0) return;
            OpenDeleteCategoriesDialog();
            return;
        }
        if (!_managerMultiSelect || _managerSelectedNames.Count == 0) return;
        BuildManagerBatchMenu().ShowAt(ManagerBatchActionButton);
    }

    private void ManagerBatchExit_Click(object sender, RoutedEventArgs e)
    {
        if (_managerCategorySelect) ExitCategoryMultiSelect();
        else ExitManagerMultiSelect();
        ManagerSearchBox.Focus(FocusState.Programmatic);
    }

    private MenuFlyout BuildManagerBatchMenu()
    {
        var menu = CreateMenu();
        var categories = _snapshot?.Categories.Select(category => category.Name).ToArray() ?? [];
        bool inCategory = ManagerInCategoryScope;

        MenuFlyoutItem Note(string text) => new()
        {
            Text = text,
            IsEnabled = false,
            FontSize = 19,
            FontFamily = _fontFamily,
            Foreground = (Brush)Root.Resources["BodyInkBrush"],
        };
        MenuFlyoutSubItem Submenu(string text) => new()
        {
            Text = text,
            FontSize = 19,
            FontFamily = _fontFamily,
            Foreground = (Brush)Root.Resources["BodyInkBrush"],
        };

        var add = Submenu("添加到分类夹");
        bool addAny = false;
        foreach (var category in categories)
        {
            if (inCategory && string.Equals(category, _managerScope, StringComparison.Ordinal)) continue;
            string captured = category;
            add.Items.Add(CreateMenuItem(category, () => _ = BatchAddManagerToCategoryAsync(captured)));
            addAny = true;
        }
        if (!addAny) add.Items.Add(Note("（没有可加入的分类夹）"));
        add.IsEnabled = addAny;
        menu.Items.Add(add);

        if (inCategory)
        {
            string source = _managerScope;
            var move = Submenu("移动到分类夹");
            bool moveAny = false;
            foreach (var category in categories)
            {
                if (string.Equals(category, source, StringComparison.Ordinal)) continue;
                string captured = category;
                move.Items.Add(CreateMenuItem(category, () => _ = BatchMoveManagerToCategoryAsync(source, captured)));
                moveAny = true;
            }
            if (!moveAny) move.Items.Add(Note("（没有可移动到的分类夹）"));
            move.IsEnabled = moveAny;
            menu.Items.Add(move);
            var remove = CreateMenuItem($"从“{source}”移出", () => _ = BatchRemoveManagerFromCategoryAsync(source));
            menu.Items.Add(remove);
        }
        menu.Items.Add(new MenuFlyoutSeparator());

        var addTags = CreateMenuItem("批量添加关键词…", OpenBatchTagAddDialog);
        menu.Items.Add(addTags);
        var removeTags = CreateMenuItem("批量移除关键词…", OpenBatchTagRemoveDialog);
        menu.Items.Add(removeTags);
        menu.Items.Add(new MenuFlyoutSeparator());

        var front = CreateMenuItem("移到最前", () => _ = MoveManagerPathsToEdgeAsync(ManagerBatchPaths(), front: true));
        menu.Items.Add(front);
        var back = CreateMenuItem("移到最后", () => _ = MoveManagerPathsToEdgeAsync(ManagerBatchPaths(), front: false));
        menu.Items.Add(back);
        menu.Items.Add(new MenuFlyoutSeparator());

        var export = CreateMenuItem("导出…", () => _ = ExportManagerFilesAsync(ManagerBatchPaths()));
        menu.Items.Add(export);
        var delete = CreateMenuItem("批量删除", OpenBatchDeleteDialog);
        delete.Foreground = (Brush)Root.Resources["DangerInkBrush"];
        menu.Items.Add(delete);
        return menu;
    }

    private string[] ManagerBatchPaths() =>
        ManagerBatchStickers().Select(sticker => sticker.Path).ToArray();

    private async Task BatchAddManagerToCategoryAsync(string category)
    {
        var stickers = ManagerBatchStickers();
        if (stickers.Length == 0) return;
        try
        {
            await RunLibraryEditAsync(new LibraryCommand("add", Paths: stickers.Select(sticker => sticker.Path).ToArray(),
                Value: category)).ConfigureAwait(true);
            await ReloadLibraryAsync(initial: false, selectPath: null, preferredTab: null, resetScroll: false)
                .ConfigureAwait(true);
            ShowToast($"已把 {stickers.Length} 张表情加入“{category}”");
        }
        catch (Exception error)
        {
            ShowToast("加入分类失败：" + error.Message);
        }
    }

    private async Task BatchRemoveManagerFromCategoryAsync(string category)
    {
        var stickers = ManagerBatchStickers();
        if (stickers.Length == 0) return;
        try
        {
            await RunLibraryEditAsync(new LibraryCommand("remove", Paths: stickers.Select(sticker => sticker.Path).ToArray(),
                Category: category)).ConfigureAwait(true);
            await ReloadLibraryAsync(initial: false, selectPath: null, preferredTab: null, resetScroll: false)
                .ConfigureAwait(true);
            ShowToast($"已从“{category}”移出 {stickers.Length} 张表情");
        }
        catch (Exception error)
        {
            ShowToast("移出分类失败：" + error.Message);
        }
    }

    private async Task BatchMoveManagerToCategoryAsync(string source, string destination)
    {
        var stickers = ManagerBatchStickers();
        if (stickers.Length == 0) return;
        try
        {
            await RunLibraryEditAsync(new LibraryCommand("move", Paths: stickers.Select(sticker => sticker.Path).ToArray(),
                Category: source, Value: destination)).ConfigureAwait(true);
            await ReloadLibraryAsync(initial: false, selectPath: null, preferredTab: null, resetScroll: false)
                .ConfigureAwait(true);
            ShowToast($"已把 {stickers.Length} 张表情移动到“{destination}”");
        }
        catch (Exception error)
        {
            ShowToast("移动分类失败：" + error.Message);
        }
    }

    private async Task MoveManagerPathsToEdgeAsync(string[] paths, bool front)
    {
        if (paths.Length == 0) return;
        try
        {
            await RunLibraryEditAsync(new LibraryCommand("order_edge", Paths: paths, Kind: front ? "front" : "back"))
                .ConfigureAwait(true);
            await ReloadLibraryAsync(initial: false, selectPath: null, preferredTab: null, resetScroll: false)
                .ConfigureAwait(true);
            ShowToast(front ? "已移到最前" : "已移到最后");
        }
        catch (Exception error)
        {
            ShowToast("排序失败：" + error.Message);
        }
    }

    private async Task ExportManagerFilesAsync(string[] paths)
    {
        if (_operationOpen || _systemDialogOpen || paths.Length == 0) return;
        _focusHideTimer.Stop();
        _systemDialogOpen = true;
        string? folder = null;
        try
        {
            var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
            picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker, _hwnd);
            var picked = await picker.PickSingleFolderAsync();
            folder = picked?.Path;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            ShowToast("选择导出目录失败：" + error.Message);
        }
        finally
        {
            _systemDialogOpen = false;
            _pointerWasInside = false;
        }
        if (string.IsNullOrWhiteSpace(folder)) return;
        if (!_closed)
        {
            Activate();
            NativeMethods.SetForegroundWindow(_hwnd);
        }
        await RunRuntimeCommandAsync(
            "导出图片",
            "正在导出选中的图片…",
            new LibraryCommand("export_files", Paths: paths, Value: folder),
            reloadLibrary: false,
            SummarizeManagerExport);
    }

    private void OpenBatchTagAddDialog() => OpenBatchTagDialog(add: true);

    private void OpenBatchTagRemoveDialog() => OpenBatchTagDialog(add: false);

    private void OpenBatchTagDialog(bool add)
    {
        var stickers = ManagerBatchStickers();
        if (stickers.Length == 0)
        {
            ShowToast("先选择要操作的表情。");
            return;
        }
        _managerBatchTagPaths = stickers.Select(sticker => sticker.Path).ToArray();
        _dialogKind = add ? DialogKind.BatchTagsAdd : DialogKind.BatchTagsRemove;
        _dialogSticker = null;
        DialogTitle.Text = add ? "批量添加关键词" : "批量移除关键词";
        DialogMessage.Text = add
            ? $"为选中的 {stickers.Length} 张表情添加关键词，多个词用空格分隔；已有的词不会重复。"
            : $"从选中的 {stickers.Length} 张表情中移除这些关键词，多个词用空格分隔。";
        DialogInput.MaxLength = 200;
        DialogInput.PlaceholderText = "例如：早上好 开心 猫";
        DialogInput.Text = "";
        DialogConfirmButton.Content = add ? "添加" : "移除";
        ShowDialog();
    }

    private void OpenBatchDeleteDialog()
    {
        // Recompute even if the user pressed Delete during search debounce.
        var visible = ComputeManagerItems().Where(s => _managerSelectedNames.Contains(s.Name)).ToArray();
        int hidden = _managerSelectedNames.Count - visible.Length;
        if (visible.Length == 0)
        {
            ShowToast(hidden > 0 ? "选中的表情已被筛选隐藏，请先调整筛选条件。" : "先选择要删除的表情。");
            return;
        }
        _managerBatchDeletePaths = visible.Select(sticker => sticker.Path).ToArray();
        _dialogKind = DialogKind.BatchDelete;
        _dialogSticker = null;
        DialogTitle.Text = "批量删除";
        DialogMessage.Text = $"将当前可见的 {visible.Length} 张表情移至回收站？" +
            (hidden > 0 ? $" 另外 {hidden} 张隐藏的表情将保留。" : "");
        DeletePreviewNames.Text = string.Join("\n", visible.Select(s => s.Name));
        DialogConfirmButton.Content = $"删除 {visible.Length} 张";
        ShowDialog();
        DeletePreview.ChangeView(null, 0, null, true);
    }

    private async Task DeleteManagerBatchAsync(string[] paths)
    {
        if (_operationOpen || paths.Length == 0) return;
        string? favoritesError = null;
        await RunRuntimeCommandAsync(
            "批量删除",
            "正在删除选中的图片…",
            new LibraryCommand("delete", Paths: paths),
            reloadLibrary: true,
            result => SummarizeManagerBatchDelete(result, favoritesError),
            _ =>
            {
                bool changed = false;
                foreach (var path in paths)
                {
                    if (File.Exists(path)) continue;
                    string name = Path.GetFileName(path);
                    changed |= _favorites.Remove(name);
                    _managerSelectedNames.Remove(name);
                }
                if (changed) favoritesError = SavePreferences();
                UpdateManagerSelectionVisuals();
                UpdateManagerBatchBar();
            });
    }

    private async Task DeleteSingleStickerAsync(Sticker sticker)
    {
        if (_operationOpen)
        {
            ShowToast("另一个操作正在进行，请稍后再试。");
            return;
        }
        try
        {
            await RunLibraryEditAsync(new LibraryCommand("delete", Paths: new[] { sticker.Path })).ConfigureAwait(true);
        }
        catch (Exception error)
        {
            ShowToast("删除失败：" + error.Message);
            return;
        }
        string? favoriteError = null;
        if (!File.Exists(sticker.Path) && _favorites.Remove(sticker.Name))
            favoriteError = SavePreferences();
        await ReloadLibraryAsync(initial: false, selectPath: null, preferredTab: null, resetScroll: false)
            .ConfigureAwait(true);
        ShowToast(favoriteError is null ? "已删除这张表情" : "已删除，但收藏设置保存失败：" + favoriteError);
    }

    private async Task DeleteCategoryWithImagesAsync(string category)
    {
        if (_operationOpen) return;
        string? favoritesError = null;
        await RunRuntimeCommandAsync(
            "删除分类夹",
            "正在删除分类夹及其中所含的表情…",
            new LibraryCommand("remove_category", Category: category, DeleteImages: true),
            reloadLibrary: true,
            result => SummarizeCategoryDelete(result, favoritesError),
            _ =>
            {
                var existing = new HashSet<string>(_snapshot?.Images.Select(item => item.Name) ?? [],
                    StringComparer.OrdinalIgnoreCase);
                bool changed = false;
                foreach (var favorite in _favorites.Where(item => !existing.Contains(item)).ToArray())
                    changed |= _favorites.Remove(favorite);
                if (changed) favoritesError = SavePreferences();
                if (_managerSelectedNames.Count > 0)
                {
                    _managerSelectedNames.RemoveWhere(selected => !existing.Contains(selected));
                    UpdateManagerSelectionVisuals();
                    UpdateManagerBatchBar();
                }
            });
    }

    private static (string Title, string Message, string? Detail) SummarizeCategoryDelete(LibraryResult result,
        string? favoritesError)
    {
        var detail = new List<string>();
        if (result.Warnings is { Length: > 0 } warnings) detail.AddRange(warnings);
        if (!string.IsNullOrWhiteSpace(favoritesError)) detail.Add("收藏设置保存失败：" + favoritesError);
        string title = "删除分类夹完成" + (result.Failed > 0 ? "（部分失败）" : "");
        string message = $"已删除 {result.Count} 张表情，失败 {result.Failed} 张。";
        return (title, message, detail.Count == 0 ? null : string.Join("\n", detail));
    }

    private static (string Title, string Message, string? Detail) SummarizeManagerExport(LibraryResult result)
    {
        var detail = new List<string>();
        if (result.Warnings is { Length: > 0 } warnings) detail.AddRange(warnings);
        string title = "导出完成" + (result.Failed > 0 ? "（部分失败）" : "");
        string message = result.Failed > 0
            ? $"已导出 {result.Count} 张，失败 {result.Failed} 张。"
            : $"成功导出 {result.Count} 张表情。";
        return (title, message, detail.Count == 0 ? null : string.Join("\n", detail));
    }

    private static (string Title, string Message, string? Detail) SummarizeManagerBatchDelete(LibraryResult result,
        string? favoritesError)
    {
        var detail = new List<string>();
        if (result.Warnings is { Length: > 0 } warnings) detail.AddRange(warnings);
        if (!string.IsNullOrWhiteSpace(favoritesError)) detail.Add("收藏设置保存失败：" + favoritesError);
        string title = "批量删除完成" + (result.Failed > 0 ? "（部分失败）" : "");
        string message = $"已删除 {result.Count} 张，失败 {result.Failed} 张。";
        return (title, message, detail.Count == 0 ? null : string.Join("\n", detail));
    }

    private void UpdateManagerEmptyHint()
    {
        if (_managerItems.Count > 0)
        {
            ManagerEmptyHint.Visibility = Visibility.Collapsed;
            return;
        }
        ManagerEmptyHint.Visibility = Visibility.Visible;
        if (_managerSearch.Length > 0)
            ManagerEmptyHint.Text = $"没有找到包含“{_managerSearch}”的表情\n试试其他关键词，或清除搜索。";
        else if (_managerFilter != ManagerFilter.All)
            ManagerEmptyHint.Text = "当前筛选条件下没有表情\n点击工具栏的筛选按钮切换条件。";
        else if (_managerScope == ManagerFavoritesScope)
            ManagerEmptyHint.Text = "收藏夹还是空的\n右键任意表情，选择“加入收藏”。";
        else if(_managerScope.StartsWith(SmartPrefix,StringComparison.Ordinal))
            ManagerEmptyHint.Text = $"“{ScopeTitle}”暂时没有符合条件的表情";
        else if (_managerScope != ManagerAllScope)
            ManagerEmptyHint.Text = $"“{_managerScope}”里还没有表情\n右键一张表情，把它加入这个分类夹。";
        else
            ManagerEmptyHint.Text = "图库还是空的\n点击工具栏的导入按钮添加图片。";
    }

    private void UpdateManagerToolbar()
    {
        var dark = (Brush)Root.Resources["BodyInkBrush"];
        if (ManagerViewButton.Content is FontIcon viewIcon)
            viewIcon.Glyph = _managerGridView ? "\uE8A9" : "\uE8FD";
        ToolTipService.SetToolTip(ManagerViewButton, _managerGridView ? "切换到列表视图" : "切换到网格视图");
        if (ManagerFilterButton.Content is FontIcon filterIcon)
            filterIcon.Foreground = _managerFilter == ManagerFilter.All ? dark : _accentBrush;
        ToolTipService.SetToolTip(ManagerFilterButton,
            _managerFilter == ManagerFilter.All ? "筛选" : "筛选：" + FilterLabel(_managerFilter));
        if (ManagerSettingsButton.Content is FontIcon settingsIcon)
            settingsIcon.Foreground = _managerSettingsOpen ? _accentBrush : dark;
        ToolTipService.SetToolTip(ManagerSettingsButton, _managerSettingsOpen ? "返回表情库" : "设置");
        if (ManagerMultiSelectButton.Content is FontIcon multiIcon)
            multiIcon.Foreground = _managerMultiSelect || _managerCategorySelect ? _accentBrush : dark;
        ToolTipService.SetToolTip(ManagerMultiSelectButton,
            _managerMultiSelect || _managerCategorySelect ? "退出多选" : "批量选择");
    }

    private void UpdateManagerPageVisibility()
    {
        bool toolPage = _managerQqOpen || _managerSimilarityOpen || _managerExchangeOpen || _managerTelegramOpen || _managerWechatOpen || _managerAboutOpen;
        ManagerHeader.Visibility = toolPage ? Visibility.Collapsed : Visibility.Visible;
        ManagerBody.Visibility = toolPage ? Visibility.Collapsed : Visibility.Visible;
        ManagerQqPage.Visibility = _managerQqOpen ? Visibility.Visible : Visibility.Collapsed;
        ManagerSimilarityPage.Visibility = _managerSimilarityOpen ? Visibility.Visible : Visibility.Collapsed;
        ManagerExchangePage.Visibility = _managerExchangeOpen ? Visibility.Visible : Visibility.Collapsed;
        ManagerTelegramPage.Visibility = _managerTelegramOpen ? Visibility.Visible : Visibility.Collapsed;
        ManagerWechatPage.Visibility = _managerWechatOpen ? Visibility.Visible : Visibility.Collapsed;
        ManagerAboutPage.Visibility = _managerAboutOpen ? Visibility.Visible : Visibility.Collapsed;
        ManagerGalleryPage.Visibility = !toolPage && !_managerSettingsOpen ? Visibility.Visible : Visibility.Collapsed;
        ManagerSettingsPage.Visibility = !toolPage && _managerSettingsOpen ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------------------------------------------------------------- Exchange page

    private void OpenExchangePage()
    {
        if (_operationOpen) return;
        ExitManagerMultiSelect();
        if (_managerCategorySelect) ExitCategoryMultiSelect();
        if (_managerExchangeOpen && ManagerLayer.Visibility == Visibility.Visible) return;
        if (!IsManagerOpen) OpenManagerCore(null);
        else _managerSettingsOpen = false;
        _managerQqOpen = false;
        _managerSimilarityOpen = false;
        _managerTelegramOpen = false;
        _managerWechatOpen = false;
        CancelQqPreview();
        CancelSimilarityThumbs();
        _managerExchangeOpen = true;
        ExchangeCategoryOverlay.Visibility = Visibility.Collapsed;
        UpdateManagerPageVisibility();
        UpdateManagerToolbar();
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_managerExchangeOpen && ManagerLayer.Visibility == Visibility.Visible)
                ExchangeBackButton.Focus(FocusState.Programmatic);
        });
    }

    private void CloseExchangePage()
    {
        if (!_managerExchangeOpen) return;
        _managerExchangeOpen = false;
        _exchangePickerMode = null;
        ExchangeCategoryOverlay.Visibility = Visibility.Collapsed;
        UpdateManagerPageVisibility();
        UpdateManagerToolbar();
        FocusAfterOverlayClosed();
    }

    private void ExchangeBack_Click(object sender, RoutedEventArgs e) => CloseExchangePage();
    private void ExchangeImportZip_Click(object sender, RoutedEventArgs e) => _ = ImportResourcePackageAsync();
    private void ExchangeExportAll_Click(object sender, RoutedEventArgs e) => _ = ExportResourcePackageAsync(null);
    private void ExchangeSplitZip_Click(object sender, RoutedEventArgs e) => _ = SplitResourcePackageAsync();
    private void ExchangeImportImages_Click(object sender, RoutedEventArgs e) => _ = ImportLocalImagesAsync(folder: false);
    private void ExchangeImportFolder_Click(object sender, RoutedEventArgs e) => _ = ImportLocalImagesAsync(folder: true);
    private void ExchangeQq_Click(object sender, RoutedEventArgs e) => OpenQqPage();

    private void ExchangeExportSelected_Click(object sender, RoutedEventArgs e) =>
        OpenExchangeCategoryPicker("merge");

    private void ExchangeExportSeparate_Click(object sender, RoutedEventArgs e) =>
        OpenExchangeCategoryPicker("separate");

    private void OpenExchangeCategoryPicker(string mode)
    {
        if (_operationOpen || _systemDialogOpen) return;
        var categories = _snapshot?.Categories.Select(category => category.Name).ToArray() ?? [];
        if (categories.Length == 0)
        {
            ShowToast("没有可导出的分类夹。");
            return;
        }
        _exchangePickerMode = mode;
        ExchangeCategoryTitle.Text = mode == "separate" ? "按分类夹分别导出" : "导出指定分类夹";
        ExchangeCategoryList.Children.Clear();
        foreach (var category in categories)
        {
            var check = new CheckBox
            {
                Content = category,
                Tag = category,
                MinHeight = 34,
                FontFamily = _fontFamily,
                FontSize = 16,
                Foreground = (Brush)Root.Resources["BodyInkBrush"],
                Style = (Style)Root.Resources["PinkCheckBoxStyle"],
            };
            check.Checked += ExchangeCategoryCheck_Changed;
            check.Unchecked += ExchangeCategoryCheck_Changed;
            ExchangeCategoryList.Children.Add(check);
        }
        ExchangeCategoryConfirmButton.IsEnabled = false;
        ExchangeCategoryOverlay.Visibility = Visibility.Visible;
    }

    private void ExchangeCategoryCheck_Changed(object sender, RoutedEventArgs e)
    {
        ExchangeCategoryConfirmButton.IsEnabled =
            ExchangeCategoryList.Children.OfType<CheckBox>().Any(check => check.IsChecked == true);
    }

    private void ExchangeCategoryCancel_Click(object sender, RoutedEventArgs e)
    {
        ExchangeCategoryOverlay.Visibility = Visibility.Collapsed;
        _exchangePickerMode = null;
        if (_managerExchangeOpen) ExchangeBackButton.Focus(FocusState.Programmatic);
    }

    private async void ExchangeCategoryConfirm_Click(object sender, RoutedEventArgs e)
    {
        if (_exchangePickerMode is not { } mode) return;
        var chosen = ExchangeCategoryList.Children.OfType<CheckBox>()
            .Where(check => check.IsChecked == true)
            .Select(check => (string)check.Tag)
            .ToArray();
        ExchangeCategoryOverlay.Visibility = Visibility.Collapsed;
        _exchangePickerMode = null;
        if (chosen.Length == 0) return;
        if (mode == "separate") await ExportResourcePackagesSeparatelyAsync(chosen);
        else await ExportResourcePackageSelectionAsync(chosen);
    }

    // ---------------------------------------------------------------- LAN sync (ported from LanSyncDialog)

    private void ExchangeLan_Click(object sender, RoutedEventArgs e) => OpenLanSync();

    private void LanSyncOverlay_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && IsDescendantOf(source, LanSyncCard)) return;
        CloseLanSync();
    }

    private void OpenLanSync()
    {
        if (_operationOpen || LanSyncOverlay.Visibility == Visibility.Visible) return;
        _lanClosed = false;
        _lanDecision = null;
        _lanHost = null;
        LanSyncQr.Source = null;
        LanSyncQr.Visibility = Visibility.Collapsed;
        LanSyncAddresses.Text = "";
        LanSyncCode.Text = "";
        LanSyncCode.Visibility = Visibility.Collapsed;
        LanSyncStatus.Text = "正在开启连接…";
        SetLanApproval(false);
        SetLanActions(false);
        LanSyncOverlay.Visibility = Visibility.Visible;
        _ = RunLanSyncAsync();
    }

    private async Task RunLanSyncAsync()
    {
        try
        {
            using var host = await Task.Run(() => new LanSyncHost()).ConfigureAwait(true);
            if (_lanClosed) return;
            _lanHost = host;
            LanSyncQr.Source = await BuildLanQrAsync(host.QrContent).ConfigureAwait(true);
            LanSyncQr.Visibility = Visibility.Visible;
            LanSyncCode.Text = $"配对码：{host.Code}";
            LanSyncCode.Visibility = Visibility.Visible;
            LanSyncAddresses.Text = string.Join("\n", host.Addresses);
            LanSyncStatus.Text = host.CanDiscover ? "等待手机配对（2 分钟内有效）" : "自动发现不可用，请扫码或输入地址和配对码。";
            await host.Run(
                (code, token) => AskLanAsync("请核对手机上的校验码。", "校验码一致", code, token),
                LanExportAsync, LanImportAsync,
                message => PostLan(() => LanSyncStatus.Text = message),
                (transfer, token) => transfer switch
                {
                    LanTransfer.Sync => AskLanAsync("手机请求同步两端图库。", "允许同步", null, token),
                    LanTransfer.SendToPhone => AskLanAsync("手机请求接收电脑的资源包。", "允许发送", null, token),
                    _ => AskLanAsync("手机请求发送资源包到电脑。", "允许接收", null, token),
                },
                ready => PostLan(() =>
                {
                    if (ready) LanSyncCode.Visibility = Visibility.Collapsed;
                    SetLanActions(ready);
                }),
                (stream, status, token) => LanSynchronizeAsync(stream, status, token, host.StreamingSync),
                streamingSync: true).ConfigureAwait(true);
            if (!_lanClosed) LanSyncStatus.Text = "连接已结束。";
        }
        catch (Exception error)
        {
            if (!_lanClosed) LanSyncStatus.Text = $"连接已结束：{error.Message}";
        }
        finally
        {
            _lanHost = null;
            if (!_lanClosed)
            {
                LanSyncQr.Visibility = Visibility.Collapsed;
                LanSyncCode.Visibility = Visibility.Collapsed;
                SetLanApproval(false);
                SetLanActions(false);
            }
        }
    }

    private async Task<bool> AskLanAsync(string message, string label, string? verification, CancellationToken token)
    {
        var next = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = token.Register(() => next.TrySetResult(false));
        await RunOnUiAsync(() =>
        {
            if (_lanClosed || token.IsCancellationRequested)
            {
                next.TrySetResult(false);
                return;
            }
            _lanDecision = next;
            LanSyncQr.Visibility = Visibility.Collapsed;
            if (verification is not null)
            {
                LanSyncCode.Visibility = Visibility.Visible;
                LanSyncCode.Text = $"校验码：{verification}";
            }
            LanSyncStatus.Text = message;
            LanSyncApproveButton.Content = label;
            SetLanApproval(true);
        }).ConfigureAwait(false);
        try { return await next.Task.ConfigureAwait(false); }
        finally
        {
            await RunOnUiAsync(() =>
            {
                if (_lanClosed) return;
                _lanDecision = null;
                SetLanApproval(false);
                if (verification is not null && next.Task.IsCompletedSuccessfully && next.Task.Result)
                    LanSyncStatus.Text = "等待手机确认…";
            }).ConfigureAwait(false);
        }
    }

    private Task RunOnUiAsync(Action action)
    {
        if (DispatcherQueue.HasThreadAccess)
        {
            action();
            return Task.CompletedTask;
        }
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!DispatcherQueue.TryEnqueue(() =>
            {
                try { action(); tcs.TrySetResult(true); }
                catch (Exception error) { tcs.TrySetException(error); }
            }))
            tcs.TrySetException(new InvalidOperationException("无法切换到界面线程"));
        return tcs.Task;
    }

    private Task RunOnUiAsync(Func<Task> action)
    {
        if (DispatcherQueue.HasThreadAccess) return action();
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!DispatcherQueue.TryEnqueue(async () =>
            {
                try { await action(); tcs.TrySetResult(true); }
                catch (Exception error) { tcs.TrySetException(error); }
            }))
            tcs.TrySetException(new InvalidOperationException("无法切换到界面线程"));
        return tcs.Task;
    }

    private void PostLan(Action change) => DispatcherQueue.TryEnqueue(() =>
    {
        if (!_lanClosed) change();
    });

    private void SetLanApproval(bool visible) =>
        LanSyncDecisionButtons.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

    private void SetLanActions(bool visible)
    {
        LanSyncTransferButtons.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        LanSyncSendButton.Visibility = LanSyncReceiveButton.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        LanSyncSyncButton.Visibility = visible && _lanHost?.CanSync == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void LanSyncApprove_Click(object sender, RoutedEventArgs e) => _lanDecision?.TrySetResult(true);
    private void LanSyncDecline_Click(object sender, RoutedEventArgs e) => _lanDecision?.TrySetResult(false);
    private void LanSyncSync_Click(object sender, RoutedEventArgs e) => RequestLan(LanTransfer.Sync);
    private void LanSyncSend_Click(object sender, RoutedEventArgs e) => RequestLan(LanTransfer.SendToPhone);
    private void LanSyncReceive_Click(object sender, RoutedEventArgs e) => RequestLan(LanTransfer.ReceiveFromPhone);

    private void RequestLan(LanTransfer transfer)
    {
        if (_lanHost?.TryRequest(transfer) != true) return;
        SetLanActions(false);
        LanSyncStatus.Text = transfer == LanTransfer.Sync ? "等待手机确认同步…" : "等待手机确认传输…";
    }

    private void LanSyncClose_Click(object sender, RoutedEventArgs e) => CloseLanSync();

    private void CloseLanSync()
    {
        if (_lanClosed && LanSyncOverlay.Visibility != Visibility.Visible) return;
        _lanClosed = true;
        _lanDecision?.TrySetResult(false);
        _lanDecision = null;
        var host = _lanHost;
        _lanHost = null;
        host?.Cancel();
        LanSyncOverlay.Visibility = Visibility.Collapsed;
        LanSyncQr.Source = null;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (ManagerLayer.Visibility == Visibility.Visible) FocusManagerPageStart();
            else FocusSearchSink();
        });
    }

    private async Task LanExportAsync(string path, CancellationToken token)
    {
        var outcome = await Runtime.RunAsync(new LibraryCommand("export_zip", Value: path), false, token, null).ConfigureAwait(false);
        if (outcome.Result.Error is { } error) throw new InvalidOperationException(error);
    }

    private async Task<int> LanImportAsync(string path, CancellationToken token)
    {
        var outcome = await Runtime.RunAsync(new LibraryCommand("import_zip", Value: path), true, token, null).ConfigureAwait(false);
        if (outcome.Result.Error is { } error) throw new InvalidOperationException(error);
        var result = outcome.Result;
        PostLan(() => LanSyncStatus.Text = $"电脑导入完成：新增 {result.Count}，重复 {result.Skipped}，失败 {result.Failed}");
        try
        {
            await RunOnUiAsync(() => ReloadLibraryAsync(initial: false, selectPath: null, preferredTab: null, resetScroll: false))
                .ConfigureAwait(false);
        }
        catch (Exception)
        {
        }
        return result.Failed > 0 || (result.Warnings?.Length ?? 0) > 0 ? 2 : 1;
    }

    private async Task LanSynchronizeAsync(Stream stream, Action<string> status, CancellationToken token, bool streaming)
    {
        try { await Runtime.Synchronize(stream, status, token, streaming).ConfigureAwait(false); }
        finally
        {
            try
            {
                await RunOnUiAsync(() => ReloadLibraryAsync(initial: false, selectPath: null, preferredTab: null, resetScroll: false))
                    .ConfigureAwait(false);
            }
            catch (Exception)
            {
            }
        }
    }

    private static async Task<BitmapImage?> BuildLanQrAsync(string content)
    {
        try
        {
            var bytes = await Task.Run(() =>
            {
                using var generator = new QRCodeGenerator();
                using var qr = generator.CreateQrCode(content, QRCodeGenerator.ECCLevel.M);
                return new PngByteQRCode(qr).GetGraphic(6);
            }).ConfigureAwait(true);
            using var stream = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(bytes);
                await writer.StoreAsync();
                await writer.FlushAsync();
                writer.DetachStream();
            }
            stream.Seek(0);
            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(stream);
            return bitmap;
        }
        catch (Exception)
        {
            return null;
        }
    }

    // ---------------------------------------------------------------- About (ported from AboutPage)

    private void OpenAboutPage()
    {
        if (_operationOpen) return;
        ExitManagerMultiSelect();
        if (_managerCategorySelect) ExitCategoryMultiSelect();
        if (_managerAboutOpen && ManagerLayer.Visibility == Visibility.Visible) return;
        if (!IsManagerOpen) OpenManagerCore(null);
        else _managerSettingsOpen = false;
        _managerQqOpen = false;
        _managerSimilarityOpen = false;
        _managerExchangeOpen = false;
        _managerTelegramOpen = false;
        _managerWechatOpen = false;
        ExchangeCategoryOverlay.Visibility = Visibility.Collapsed;
        CancelQqPreview();
        CancelSimilarityThumbs();
        CancelTelegramPreview();
        CancelWechatPreview();
        _managerAboutOpen = true;
        _aboutRelease = null;
        AboutVersionText.Text = "版本 " + AboutPage.InstalledVersion;
        AboutStatusText.Text = "";
        AboutNotesText.Text = "";
        AboutDownloadUpdateButton.Visibility = Visibility.Collapsed;
        AboutCheckUpdateButton.IsEnabled = true;
        BuildAboutContent();
        UpdateManagerPageVisibility();
        UpdateManagerToolbar();
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_managerAboutOpen && ManagerLayer.Visibility == Visibility.Visible)
                AboutBackButton.Focus(FocusState.Programmatic);
        });
    }

    private void BuildAboutContent()
    {
        AboutFeaturesPanel.Children.Clear();
        foreach (var feature in AboutPageContent.Features)
        {
            var stack = new StackPanel { Spacing = 2 };
            stack.Children.Add(new TextBlock { Text = feature.Title, FontSize = 15, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = (Brush)Root.Resources["DeepRoseBrush"] });
            stack.Children.Add(new TextBlock { Text = feature.Detail, FontSize = 13, Foreground = (Brush)Root.Resources["BodyInkBrush"], TextWrapping = TextWrapping.Wrap });
            AboutFeaturesPanel.Children.Add(new Border
            {
                Padding = new Thickness(12, 10, 12, 10),
                Background = new SolidColorBrush(Color.FromArgb(255, 255, 248, 249)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(255, 240, 221, 225)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Child = stack,
            });
        }
        AboutCreditsPanel.Children.Clear();
        foreach (var credit in AboutPageContent.Credits)
        {
            var grid = new Grid { ColumnSpacing = 8 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var stack = new StackPanel { Spacing = 2 };
            stack.Children.Add(new TextBlock { Text = $"{credit.Name} · {credit.Author}", FontSize = 14, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = (Brush)Root.Resources["DeepRoseBrush"] });
            stack.Children.Add(new TextBlock { Text = credit.Detail, FontSize = 13, Foreground = (Brush)Root.Resources["BodyInkBrush"], TextWrapping = TextWrapping.Wrap });
            var link = new Button { Content = "访问仓库", FontSize = 14, Style = (Style)Root.Resources["GhostButtonStyle"], VerticalAlignment = VerticalAlignment.Center };
            string uri = credit.Uri;
            link.Click += (_, _) => OpenExternalLink(uri);
            Grid.SetColumn(stack, 0);
            Grid.SetColumn(link, 1);
            grid.Children.Add(stack);
            grid.Children.Add(link);
            AboutCreditsPanel.Children.Add(new Border
            {
                Padding = new Thickness(12, 10, 12, 10),
                Background = new SolidColorBrush(Color.FromArgb(255, 255, 248, 249)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(255, 240, 221, 225)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Child = grid,
            });
        }
    }

    private void CloseAboutPage()
    {
        if (!_managerAboutOpen) return;
        _managerAboutOpen = false;
        CancelAboutCheck();
        _managerSettingsOpen = false;
        UpdateManagerPageVisibility();
        UpdateManagerToolbar();
        FocusAfterOverlayClosed();
    }

    private void AboutBack_Click(object sender, RoutedEventArgs e) => CloseAboutPage();

    private void CancelAboutCheck()
    {
        var cts = _aboutCheckCts;
        _aboutCheckCts = null;
        cts?.Cancel();
    }

    private static void OpenExternalLink(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception)
        {
        }
    }

    private void AboutOpenProject_Click(object sender, RoutedEventArgs e) => OpenExternalLink("https://github.com/IxinorTyan/SuzuEmojy");

    private void AboutOpenAuthor_Click(object sender, RoutedEventArgs e) => OpenExternalLink("https://github.com/IxinorTyan");

    private void AboutOpenReleases_Click(object sender, RoutedEventArgs e) => OpenExternalLink(WindowsReleaseService.Releases);

    private void AboutOpenLicense_Click(object sender, RoutedEventArgs e) => OpenExternalLink("https://github.com/IxinorTyan/SuzuEmojy/blob/main/LICENSE");

    private void AboutCopyGroup_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var package = new DataPackage();
            package.SetText("834586488");
            Clipboard.SetContent(package);
            AboutStatusText.Text = "已复制 QQ 交流群号：834586488";
        }
        catch (Exception error)
        {
            AboutStatusText.Text = "复制群号失败：" + error.Message;
        }
    }

    private async void AboutCheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_aboutCheckCts is not null || !_managerAboutOpen) return;
        var cts = new CancellationTokenSource(TimeSpan.FromSeconds(38));
        _aboutCheckCts = cts;
        AboutCheckUpdateButton.IsEnabled = false;
        AboutDownloadUpdateButton.Visibility = Visibility.Collapsed;
        _aboutRelease = null;
        AboutStatusText.Text = "检查更新：正在检查…";
        AboutNotesText.Text = "";
        try
        {
            var updates = new WindowsReleaseService(_store.DataRoot);
            var release = await updates.Check(AboutPage.InstalledVersion, cts.Token).ConfigureAwait(true);
            if (!ReferenceEquals(_aboutCheckCts, cts) || !_managerAboutOpen) return;
            if (release is null)
            {
                AboutStatusText.Text = "检查更新：没有可用的 Windows 2.x 更新。";
            }
            else
            {
                _aboutRelease = release;
                AboutStatusText.Text = "发现新版本：" + release.Version;
                AboutNotesText.Text = release.Notes;
                if (release.Name is not null) AboutDownloadUpdateButton.Visibility = Visibility.Visible;
            }
        }
        catch (OperationCanceledException)
        {
            if (ReferenceEquals(_aboutCheckCts, cts) && _managerAboutOpen)
                AboutStatusText.Text = "检查更新失败：检查更新超时。";
        }
        catch (Exception)
        {
            if (ReferenceEquals(_aboutCheckCts, cts) && _managerAboutOpen)
                AboutStatusText.Text = "检查更新失败：暂时无法读取发布信息，可以重试或打开发布页。";
        }
        finally
        {
            cts.Dispose();
            if (ReferenceEquals(_aboutCheckCts, cts))
            {
                _aboutCheckCts = null;
                AboutCheckUpdateButton.IsEnabled = true;
            }
        }
    }

    private async void AboutDownloadUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_aboutRelease is not { Name: { } name } release || _operationOpen) return;
        string? path = null;
        _focusHideTimer.Stop();
        _systemDialogOpen = true;
        try
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.Downloads,
                SuggestedFileName = Path.GetFileNameWithoutExtension(name),
            };
            picker.FileTypeChoices.Add("ZIP 压缩包", new List<string> { ".zip" });
            InitializeWithWindow.Initialize(picker, _hwnd);
            var file = await picker.PickSaveFileAsync();
            path = file?.Path;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            AboutStatusText.Text = "选择保存位置失败：" + error.Message;
            return;
        }
        finally
        {
            _systemDialogOpen = false;
            _pointerWasInside = false;
            if (!_closed)
            {
                Activate();
                NativeMethods.SetForegroundWindow(_hwnd);
            }
        }
        if (string.IsNullOrWhiteSpace(path)) return;
        ShowOperation("下载更新", "正在校验发布信息…");
        var token = _operationCts!.Token;
        var updates = new WindowsReleaseService(_store.DataRoot);
        try
        {
            _ = await updates.Save(AboutPage.InstalledVersion, release.Version, path,
                new RuntimeProgressSink(OnOperationProgress), token).ConfigureAwait(true);
            FinishOperation("下载及校验完成", "请解压到新目录；不会覆盖当前安装或图库。", "文件：" + path);
            AboutStatusText.Text = "下载及校验完成：请解压到新目录；不会覆盖当前安装或图库。";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            FinishOperation("操作已取消", "下载更新已取消。", null);
        }
        catch (Exception error)
        {
            FinishOperation("下载更新失败", "可以重试或打开发布页。", error.Message);
            AboutStatusText.Text = "下载更新失败：可以重试或打开发布页。";
        }
    }

    // ---------------------------------------------------------------- WeChat (ported from ExternalStickerPage wechat branch)

    private void ExchangeWechat_Click(object sender, RoutedEventArgs e) => OpenWechatPage();

    private void OpenWechatPage()
    {
        if (_operationOpen) return;
        ExitManagerMultiSelect();
        if (_managerCategorySelect) ExitCategoryMultiSelect();
        if (_managerWechatOpen && ManagerLayer.Visibility == Visibility.Visible) return;
        if (!IsManagerOpen) OpenManagerCore(null);
        else _managerSettingsOpen = false;
        _managerQqOpen = false;
        _managerSimilarityOpen = false;
        _managerExchangeOpen = false;
        _managerTelegramOpen = false;
        _managerWechatOpen = false;
        _managerAboutOpen = false;
        ExchangeCategoryOverlay.Visibility = Visibility.Collapsed;
        CancelQqPreview();
        CancelSimilarityThumbs();
        CancelTelegramPreview();
        _managerWechatOpen = true;
        ResetWechatPage();
        UpdateManagerPageVisibility();
        UpdateManagerToolbar();
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_managerWechatOpen && ManagerLayer.Visibility == Visibility.Visible)
                WechatBackButton.Focus(FocusState.Programmatic);
        });
        _ = DiscoverWechatAsync(null);
    }

    private void CloseWechatPage()
    {
        if (!_managerWechatOpen) return;
        _managerWechatOpen = false;
        _wechatGeneration++;
        _wechatDiscovering = false;
        CancelWechatPreview();
        _managerSettingsOpen = false;
        UpdateManagerPageVisibility();
        UpdateManagerToolbar();
        FocusAfterOverlayClosed();
    }

    private void ResetWechatPage()
    {
        _wechatGeneration++;
        _wechatDiscovering = false;
        CancelWechatPreview();
        _wechatSources = [];
        _wechatDirectory = null;
        _wechatAccount = null;
        _wechatKind = null;
        _wechatRows.Clear();
        _wechatUpdating = true;
        try
        {
            WechatAccountBox.ItemsSource = null;
            WechatKindBox.ItemsSource = null;
            WechatCategoryBox.ItemsSource = null;
            WechatDirectoryBox.Text = "";
            WechatFormatBox.ItemsSource = new[] { "自动", "原始格式", "GIF", "PNG" };
            WechatFormatBox.SelectedIndex = 0;
            var categories = new List<string> { "（不指定分类夹）" };
            if (_snapshot is not null) categories.AddRange(_snapshot.Categories.Select(category => category.Name));
            WechatCategoryBox.ItemsSource = categories;
            int selected = 0;
            if (IsManagerOpen && ManagerInCategoryScope)
            {
                int found = categories.FindIndex(name => string.Equals(name, _managerScope, StringComparison.Ordinal));
                if (found >= 0) selected = found;
            }
            WechatCategoryBox.SelectedIndex = categories.Count > 1 ? selected : 0;
        }
        finally
        {
            _wechatUpdating = false;
        }
        WechatResultsGrid.ItemsSource = null;
        WechatStatusText.Text = "";
        WechatSummaryText.Text = "尚未扫描出表情";
        UpdateWechatControls();
    }

    private void WechatBack_Click(object sender, RoutedEventArgs e) => CloseWechatPage();

    private void CancelWechatPreview()
    {
        var cts = _wechatPreviewCts;
        _wechatPreviewCts = null;
        cts?.Cancel();
    }

    private string WechatFormatKey() => WechatFormatBox.SelectedIndex switch
    {
        1 => "original",
        2 => "gif",
        3 => "png",
        _ => "auto",
    };

    private LibraryCommand WechatRequest(string action, string[]? paths = null, ExternalSticker[]? items = null,
        string? category = null, string? destination = null, string? format = null) =>
        new(action, Paths: paths, Value: _wechatDirectory, Account: _wechatAccount, Kind: _wechatKind ?? "all",
            Items: items, Category: category, Destination: destination, OutputFormat: format);

    private ExternalSticker[] WechatSelectedItems() =>
        WechatResultsGrid.SelectedItems.OfType<QqStickerRow>().Select(row => row.Item).ToArray();

    private void WechatResults_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateWechatSelection();

    private void UpdateWechatSelection()
    {
        if (WechatImportSelectedButton is null) return;
        int selected = WechatResultsGrid?.SelectedItems?.Count ?? 0;
        WechatImportSelectedButton.IsEnabled = selected > 0;
        WechatExportSelectedButton.IsEnabled = selected > 0;
        WechatSummaryText.Text = _wechatRows.Count == 0
            ? "尚未扫描出表情"
            : $"共 {_wechatRows.Count} 张，已选 {selected} 张";
        UpdateWechatControls();
    }

    private void UpdateWechatControls()
    {
        if (WechatScanButton is null) return;
        bool idle = !_wechatDiscovering && !_operationOpen;
        bool hasSource = _wechatSources.Length > 0;
        bool hasResults = _wechatRows.Count > 0;
        WechatScanButton.IsEnabled = idle && hasSource && _wechatAccount is not null && _wechatKind is not null;
        WechatChooseDataButton.IsEnabled = idle;
        WechatAutoFindButton.IsEnabled = idle;
        WechatImportAllButton.IsEnabled = idle && hasResults;
        WechatExportAllButton.IsEnabled = idle && hasResults;
        WechatSelectAllButton.IsEnabled = idle && hasResults;
        WechatInvertButton.IsEnabled = idle && hasResults;
        WechatClearSelectionButton.IsEnabled = idle && hasResults;
    }

    private void WechatChooseData_Click(object sender, RoutedEventArgs e)
    {
        if (_systemDialogOpen || _operationOpen || _wechatDiscovering) return;
        _ = ChooseWechatDataAsync();
    }

    private async Task ChooseWechatDataAsync()
    {
        _focusHideTimer.Stop();
        _systemDialogOpen = true;
        string? folder = null;
        try
        {
            var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker, _hwnd);
            var picked = await picker.PickSingleFolderAsync();
            folder = picked?.Path;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (_managerWechatOpen) WechatStatusText.Text = "选择微信缓存目录失败：" + error.Message;
        }
        finally
        {
            _systemDialogOpen = false;
            _pointerWasInside = false;
        }
        if (!string.IsNullOrWhiteSpace(folder) && _managerWechatOpen) await DiscoverWechatAsync(folder);
    }

    private void WechatAutoFind_Click(object sender, RoutedEventArgs e)
    {
        if (_wechatDiscovering || _operationOpen) return;
        _ = DiscoverWechatAsync(null);
    }

    private async Task DiscoverWechatAsync(string? directory)
    {
        if (_wechatDiscovering || _operationOpen || !_managerWechatOpen) return;
        int generation = _wechatGeneration;
        _wechatDiscovering = true;
        UpdateWechatControls();
        WechatStatusText.Text = "正在查找微信缓存…";
        try
        {
            var outcome = await Runtime.RunAsync(new LibraryCommand("wx_discover", Value: directory), false).ConfigureAwait(true);
            if (generation != _wechatGeneration || !_managerWechatOpen) return;
            if (!string.IsNullOrWhiteSpace(outcome.Result.Error))
            {
                WechatStatusText.Text = outcome.Result.Error;
                return;
            }
            if (string.IsNullOrWhiteSpace(_wechatDirectory) && outcome.Result.Destination is { Length: > 0 } destination)
            {
                _wechatDirectory = destination;
                WechatDirectoryBox.Text = destination;
            }
            _wechatSources = outcome.Result.Sources ?? [];
            PopulateWechatAccountBox();
            WechatStatusText.Text = _wechatSources.Length == 0
                ? "未找到微信缓存，可手动选择缓存目录。"
                : $"已找到 {_wechatSources.Length} 个微信账号，请选择账号和缓存分组后开始扫描。";
        }
        catch (Exception error)
        {
            if (generation == _wechatGeneration && _managerWechatOpen)
                WechatStatusText.Text = "查找微信缓存失败：" + error.Message;
        }
        finally
        {
            if (generation == _wechatGeneration)
            {
                _wechatDiscovering = false;
                UpdateWechatControls();
            }
        }
    }

    private void PopulateWechatAccountBox()
    {
        _wechatUpdating = true;
        try
        {
            var choices = _wechatSources.Select(source => new QqChoice(source.Key, source.Key)).ToArray();
            WechatAccountBox.ItemsSource = choices;
            _wechatAccount = choices.Length > 0 ? choices[0].Key : null;
            WechatAccountBox.SelectedIndex = choices.Length > 0 ? 0 : -1;
            PopulateWechatKindBox();
        }
        finally
        {
            _wechatUpdating = false;
        }
    }

    private void PopulateWechatKindBox()
    {
        var source = _wechatSources.FirstOrDefault(account => string.Equals(account.Key, _wechatAccount, StringComparison.Ordinal));
        var options = source?.Options ?? [];
        var choices = options.Select(option => new QqChoice(option.Key, option.Label)).ToArray();
        WechatKindBox.ItemsSource = choices;
        _wechatKind = choices.Length > 0 ? choices[0].Key : null;
        WechatKindBox.SelectedIndex = choices.Length > 0 ? 0 : -1;
    }

    private void WechatAccount_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_wechatUpdating) return;
        _wechatAccount = (WechatAccountBox.SelectedItem as QqChoice)?.Key;
        _wechatUpdating = true;
        try { PopulateWechatKindBox(); }
        finally { _wechatUpdating = false; }
        ClearWechatResults();
        UpdateWechatControls();
    }

    private void WechatKind_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_wechatUpdating) return;
        _wechatKind = (WechatKindBox.SelectedItem as QqChoice)?.Key;
        ClearWechatResults();
        UpdateWechatControls();
    }

    private async void WechatScan_Click(object sender, RoutedEventArgs e)
    {
        if (_wechatDiscovering || _operationOpen || !_managerWechatOpen) return;
        if (_wechatDirectory is null || _wechatAccount is null || _wechatKind is null)
        {
            ShowToast("请先选择微信账号和缓存分组。");
            return;
        }
        ResetWechatResultsOnly();
        WechatStatusText.Text = "正在扫描微信缓存…";
        await RunRuntimeCommandAsync(
            "扫描微信表情",
            "正在扫描微信缓存…",
            WechatRequest("wx_scan"),
            reloadLibrary: false,
            SummarizeWechatScan,
            OnWechatScanned);
    }

    private void ResetWechatResultsOnly()
    {
        CancelWechatPreview();
        _wechatRows.Clear();
        WechatResultsGrid.ItemsSource = null;
        UpdateWechatSelection();
    }

    private static (string Title, string Message, string? Detail) SummarizeWechatScan(LibraryResult result)
    {
        if (result.Error is { } error) return ("微信扫描失败", error, null);
        var detail = result.Warnings is { Length: > 0 } warnings ? string.Join("\n", warnings) : null;
        int count = result.Items?.Length ?? 0;
        return ("微信扫描完成", count > 0 ? $"共找到 {count} 张表情。" : "未找到微信表情。", detail);
    }

    private void OnWechatScanned(LibraryResult result)
    {
        if (!_managerWechatOpen || result.Error is not null) return;
        CancelWechatPreview();
        _wechatRows.Clear();
        foreach (var item in result.Items ?? []) _wechatRows.Add(new QqStickerRow(item));
        WechatResultsGrid.ItemsSource = null;
        WechatResultsGrid.ItemsSource = _wechatRows;
        UpdateWechatSelection();
        if (_wechatRows.Count == 0)
        {
            WechatStatusText.Text = "未找到微信表情。";
            return;
        }
        if (result.Warnings is { Length: > 0 } warnings) WechatStatusText.Text = string.Join("\n", warnings);
        StartWechatPreviewLoading();
    }

    private void StartWechatPreviewLoading()
    {
        CancelWechatPreview();
        if (_wechatRows.Count == 0 || _wechatDirectory is null) return;
        var cts = new CancellationTokenSource();
        _wechatPreviewCts = cts;
        _ = LoadWechatPreviewsAsync(_wechatRows.ToArray(), cts);
    }

    private async Task LoadWechatPreviewsAsync(QqStickerRow[] rows, CancellationTokenSource cts)
    {
        var token = cts.Token;
        int loaded = 0;
        try
        {
            for (int offset = 0; offset < rows.Length; offset += 18)
            {
                token.ThrowIfCancellationRequested();
                var batch = rows.Skip(offset).Take(18).ToArray();
                var outcome = await Runtime.RunAsync(
                    WechatRequest("wx_previews", items: batch.Select(row => row.Item).ToArray()), false, token, null)
                    .ConfigureAwait(true);
                if (token.IsCancellationRequested || !_managerWechatOpen) break;
                if (!string.IsNullOrWhiteSpace(outcome.Result.Error))
                    throw new InvalidOperationException(outcome.Result.Error);
                foreach (var preview in outcome.Result.Previews ?? [])
                {
                    var row = batch.FirstOrDefault(item =>
                        string.Equals(item.Item.Id, preview.Id, StringComparison.OrdinalIgnoreCase));
                    if (row is null) continue;
                    var image = await WpfImageBridge.FromWpfBitmapAsync(preview.Still, 160).ConfigureAwait(true);
                    if (token.IsCancellationRequested) break;
                    if (image is not null)
                    {
                        row.Preview = image;
                        loaded++;
                    }
                }
                if (!token.IsCancellationRequested)
                    WechatStatusText.Text = $"正在加载预览：{Math.Min(offset + 18, rows.Length)} / {rows.Length}";
            }
            if (!token.IsCancellationRequested && _managerWechatOpen)
                WechatStatusText.Text = $"预览加载完成：{loaded} / {rows.Length}";
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            if (_managerWechatOpen && !token.IsCancellationRequested)
                WechatStatusText.Text = "加载预览失败：" + error.Message;
        }
        finally
        {
            if (ReferenceEquals(_wechatPreviewCts, cts)) _wechatPreviewCts = null;
            cts.Dispose();
        }
    }

    private void ClearWechatResults()
    {
        CancelWechatPreview();
        _wechatRows.Clear();
        WechatResultsGrid.ItemsSource = null;
        UpdateWechatSelection();
    }

    private void WechatSelectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var row in _wechatRows) WechatResultsGrid.SelectedItems.Add(row);
        UpdateWechatSelection();
    }

    private void WechatInvert_Click(object sender, RoutedEventArgs e)
    {
        var selected = WechatResultsGrid.SelectedItems.OfType<QqStickerRow>().ToHashSet();
        var next = _wechatRows.Where(row => !selected.Contains(row)).ToArray();
        WechatResultsGrid.SelectedItems.Clear();
        foreach (var row in next) WechatResultsGrid.SelectedItems.Add(row);
        UpdateWechatSelection();
    }

    private void WechatClearSelection_Click(object sender, RoutedEventArgs e)
    {
        WechatResultsGrid.SelectedItems.Clear();
        UpdateWechatSelection();
    }

    private string? WechatTargetCategory()
    {
        if (WechatCategoryBox.SelectedIndex <= 0) return null;
        return WechatCategoryBox.SelectedItem as string;
    }

    private async void WechatImportSelected_Click(object sender, RoutedEventArgs e) => await WechatImportAsync(all: false);

    private async void WechatImportAll_Click(object sender, RoutedEventArgs e) => await WechatImportAsync(all: true);

    private async Task WechatImportAsync(bool all)
    {
        if (_operationOpen || !_managerWechatOpen || _wechatDirectory is null || _wechatAccount is null || _wechatKind is null) return;
        var items = all ? _wechatRows.Select(row => row.Item).ToArray() : WechatSelectedItems();
        if (items.Length == 0) return;
        string? category = WechatTargetCategory();
        await RunRuntimeCommandAsync(
            "导入微信表情",
            "正在导入微信表情…",
            WechatRequest("wx_import", paths: items.Select(item => item.Id).ToArray(), category: category),
            reloadLibrary: true,
            SummarizeWechatImport);
    }

    private static (string Title, string Message, string? Detail) SummarizeWechatImport(LibraryResult result)
    {
        if (result.Error is { } error) return ("导入微信表情失败", error, null);
        var detail = result.Warnings is { Length: > 0 } warnings ? string.Join("\n", warnings) : null;
        string title = "导入微信表情完成" + (result.Failed > 0 ? "（部分失败）" : "");
        return (title, $"导入 {result.Count} 张，重复 {result.Skipped} 张，失败 {result.Failed} 张。", detail);
    }

    private async void WechatExportSelected_Click(object sender, RoutedEventArgs e) => await WechatExportAsync(all: false);

    private async void WechatExportAll_Click(object sender, RoutedEventArgs e) => await WechatExportAsync(all: true);

    private async Task WechatExportAsync(bool all)
    {
        if (_operationOpen || !_managerWechatOpen || _wechatDirectory is null || _wechatAccount is null || _wechatKind is null) return;
        var items = all ? _wechatRows.Select(row => row.Item).ToArray() : WechatSelectedItems();
        if (items.Length == 0) return;
        string? folder = await PickTelegramFolderAsync();
        if (string.IsNullOrWhiteSpace(folder))
        {
            ShowToast("没有选择保存位置。");
            return;
        }
        await RunRuntimeCommandAsync(
            "导出微信表情",
            "正在导出微信表情…",
            WechatRequest("wx_export", items: items, destination: folder, format: WechatFormatKey()),
            reloadLibrary: false,
            SummarizeWechatExport);
    }

    private static (string Title, string Message, string? Detail) SummarizeWechatExport(LibraryResult result)
    {
        if (result.Error is { } error) return ("导出微信表情失败", error, null);
        var detail = new List<string>();
        if (!string.IsNullOrWhiteSpace(result.Destination)) detail.Add("导出目录：" + result.Destination);
        if (result.Warnings is { Length: > 0 } warnings) detail.AddRange(warnings);
        string title = "导出微信表情完成" + (result.Failed > 0 ? "（部分失败）" : "");
        return (title, $"导出 {result.Count} 张，跳过 {result.Skipped} 张，失败 {result.Failed} 张。",
            detail.Count == 0 ? null : string.Join("\n", detail));
    }

    // ---------------------------------------------------------------- Telegram (ported from ExternalStickerPage)

    private void ExchangeTelegram_Click(object sender, RoutedEventArgs e) => OpenTelegramPage();

    private void OpenTelegramPage()
    {
        if (_operationOpen) return;
        ExitManagerMultiSelect();
        if (_managerCategorySelect) ExitCategoryMultiSelect();
        if (_managerTelegramOpen && ManagerLayer.Visibility == Visibility.Visible) return;
        if (!IsManagerOpen) OpenManagerCore(null);
        else _managerSettingsOpen = false;
        _managerQqOpen = false;
        _managerSimilarityOpen = false;
        _managerExchangeOpen = false;
        ExchangeCategoryOverlay.Visibility = Visibility.Collapsed;
        CancelQqPreview();
        CancelSimilarityThumbs();
        _managerTelegramOpen = true;
        ResetTelegramPage();
        UpdateManagerPageVisibility();
        UpdateManagerToolbar();
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_managerTelegramOpen && ManagerLayer.Visibility == Visibility.Visible)
                TelegramBackButton.Focus(FocusState.Programmatic);
        });
    }

    private void CloseTelegramPage()
    {
        if (!_managerTelegramOpen) return;
        _managerTelegramOpen = false;
        CancelTelegramPreview();
        _managerSettingsOpen = false;
        UpdateManagerPageVisibility();
        UpdateManagerToolbar();
        FocusAfterOverlayClosed();
    }

    private void ResetTelegramPage()
    {
        CancelTelegramPreview();
        _telegramRows.Clear();
        _telegramPackName = null;
        _telegramPackTitle = null;
        _telegramPackUrl = null;
        _telegramPackageId = null;
        _telegramPackageFolder = null;
        TelegramResultsGrid.ItemsSource = null;
        TelegramSourceBox.Text = "";
        TelegramTokenBox.Password = "";
        TelegramApiProxyBox.Text = "";
        TelegramNetworkProxyBox.Text = "";
        TelegramFormatBox.ItemsSource = new[] { "自动", "原始格式", "PNG", "GIF" };
        TelegramFormatBox.SelectedIndex = 0;
        TelegramZipCheck.IsChecked = true;
        TelegramStatusText.Text = "";
        TelegramSummaryText.Text = "请输入贴纸包链接或包名后解析。";
        TelegramBatchOverlay.Visibility = Visibility.Collapsed;
        TelegramBatchLinksBox.Text = "";
        TelegramBatchFolderBox.Text = "";
        TelegramBatchStatusText.Text = "";
        TelegramBatchStartButton.IsEnabled = true;
        UpdateTelegramSelection();
    }

    private void TelegramBack_Click(object sender, RoutedEventArgs e) => CloseTelegramPage();

    private void CancelTelegramPreview()
    {
        var cts = _telegramPreviewCts;
        _telegramPreviewCts = null;
        cts?.Cancel();
    }

    private string TelegramFormatKey() => TelegramFormatBox.SelectedIndex switch
    {
        1 => "original",
        2 => "png",
        3 => "gif",
        _ => "auto",
    };

    private LibraryCommand TelegramRequest(string action, string[]? paths = null, ExternalSticker[]? items = null,
        string? value = null, string kind = "all", string? destination = null, string? format = null, bool zip = false,
        string[]? links = null, string? packageId = null, string? sourceUrl = null, bool overwrite = false) =>
        new(action, Paths: paths, Value: value ?? _telegramPackName, Items: items, Kind: kind, Destination: destination,
            OutputFormat: format, ZipOutput: zip, Links: links, PackageId: packageId, SourceUrl: sourceUrl,
            OverwritePackage: overwrite, BotToken: TelegramTokenBox.Password, ApiProxy: TelegramApiProxyBox.Text,
            NetworkProxy: TelegramNetworkProxyBox.Text);

    private ExternalSticker[] TelegramSelectedItems() =>
        TelegramResultsGrid.SelectedItems.OfType<QqStickerRow>().Select(row => row.Item).ToArray();

    private void TelegramResults_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateTelegramSelection();

    private void UpdateTelegramSelection()
    {
        if (TelegramDownloadSelectedButton is null) return;
        int selected = TelegramResultsGrid?.SelectedItems?.Count ?? 0;
        TelegramDownloadSelectedButton.IsEnabled = selected > 0;
        TelegramImportSelectedButton.IsEnabled = selected > 0;
        TelegramSummaryText.Text = _telegramPackName is null
            ? "请输入贴纸包链接或包名后解析。"
            : $"{(_telegramPackTitle is { Length: > 0 } title ? title : _telegramPackName)} · 共 {_telegramRows.Count} 张，已选 {selected} 张";
    }

    private void TelegramSelectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var row in _telegramRows) TelegramResultsGrid.SelectedItems.Add(row);
        UpdateTelegramSelection();
    }

    private void TelegramInvert_Click(object sender, RoutedEventArgs e)
    {
        var selected = TelegramResultsGrid.SelectedItems.OfType<QqStickerRow>().ToHashSet();
        var next = _telegramRows.Where(row => !selected.Contains(row)).ToArray();
        TelegramResultsGrid.SelectedItems.Clear();
        foreach (var row in next) TelegramResultsGrid.SelectedItems.Add(row);
        UpdateTelegramSelection();
    }

    private void TelegramClearSelection_Click(object sender, RoutedEventArgs e)
    {
        TelegramResultsGrid.SelectedItems.Clear();
        UpdateTelegramSelection();
    }

    private void TelegramReset_Click(object sender, RoutedEventArgs e)
    {
        TelegramTokenBox.Password = "";
        TelegramApiProxyBox.Text = "";
        TelegramNetworkProxyBox.Text = "";
        TelegramStatusText.Text = "已恢复默认网络设置。";
    }

    private async void TelegramParse_Click(object sender, RoutedEventArgs e) => await ParseTelegramAsync();

    private async Task ParseTelegramAsync()
    {
        if (_operationOpen || !_managerTelegramOpen) return;
        string input = TelegramSourceBox.Text.Trim();
        if (input.Length == 0)
        {
            ShowToast("请输入 Telegram 贴纸包链接或包名");
            return;
        }
        CancelTelegramPreview();
        ClearTelegramResults();
        TelegramStatusText.Text = "正在解析贴纸包…";
        await RunRuntimeCommandAsync(
            "解析贴纸包",
            "正在解析贴纸包…",
            TelegramRequest("tg_parse", value: input),
            reloadLibrary: false,
            SummarizeTelegramParse,
            OnTelegramParsed);
    }

    private static (string Title, string Message, string? Detail) SummarizeTelegramParse(LibraryResult result)
    {
        if (result.Error is { } error) return ("解析贴纸包失败", error, null);
        int count = result.Items?.Length ?? 0;
        string title = result.SourceTitle is { Length: > 0 } name && name != result.SourceName
            ? $"{name}（{result.SourceName}）"
            : result.SourceName ?? "贴纸包";
        return ("解析贴纸包完成", count > 0 ? $"{title} · 共 {count} 张贴纸" : "贴纸包没有贴纸", null);
    }

    private void OnTelegramParsed(LibraryResult result)
    {
        if (!_managerTelegramOpen || result.Error is not null) return;
        _telegramPackName = result.SourceName;
        _telegramPackTitle = result.SourceTitle;
        _telegramPackUrl = result.SourceUrl;
        ClearTelegramResults();
        foreach (var item in result.Items ?? []) _telegramRows.Add(new QqStickerRow(item));
        TelegramResultsGrid.ItemsSource = _telegramRows;
        UpdateTelegramSelection();
        if (_telegramRows.Count == 0)
        {
            TelegramStatusText.Text = "贴纸包没有贴纸";
            return;
        }
        TelegramStatusText.Text = "正在加载预览…";
        StartTelegramPreviewLoading();
    }

    private void ClearTelegramResults()
    {
        CancelTelegramPreview();
        _telegramRows.Clear();
        TelegramResultsGrid.ItemsSource = null;
        UpdateTelegramSelection();
    }

    private void StartTelegramPreviewLoading()
    {
        CancelTelegramPreview();
        if (_telegramRows.Count == 0 || _telegramPackName is null) return;
        var cts = new CancellationTokenSource();
        _telegramPreviewCts = cts;
        var rows = _telegramRows.ToArray();
        _ = LoadTelegramPreviewsAsync(rows, cts);
    }

    private async Task LoadTelegramPreviewsAsync(QqStickerRow[] rows, CancellationTokenSource cts)
    {
        var token = cts.Token;
        int loaded = 0;
        try
        {
            for (int offset = 0; offset < rows.Length; offset += 18)
            {
                token.ThrowIfCancellationRequested();
                var batch = rows.Skip(offset).Take(18).ToArray();
                var command = TelegramRequest("tg_previews", items: batch.Select(row => row.Item).ToArray());
                var outcome = await Runtime.RunAsync(command, false, token, null).ConfigureAwait(true);
                if (token.IsCancellationRequested || !_managerTelegramOpen) break;
                if (!string.IsNullOrWhiteSpace(outcome.Result.Error))
                    throw new InvalidOperationException(outcome.Result.Error);
                foreach (var preview in outcome.Result.Previews ?? [])
                {
                    var row = batch.FirstOrDefault(item =>
                        string.Equals(item.Item.Id, preview.Id, StringComparison.OrdinalIgnoreCase));
                    if (row is null) continue;
                    var image = await WpfImageBridge.FromWpfBitmapAsync(preview.Still, 160).ConfigureAwait(true);
                    if (token.IsCancellationRequested) break;
                    if (image is not null)
                    {
                        row.Preview = image;
                        loaded++;
                    }
                }
                if (!token.IsCancellationRequested)
                    TelegramStatusText.Text = $"正在加载预览：{Math.Min(offset + 18, rows.Length)} / {rows.Length}";
            }
            if (!token.IsCancellationRequested && _managerTelegramOpen)
                TelegramStatusText.Text = $"预览加载完成：{loaded} / {rows.Length}";
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            if (_managerTelegramOpen && !token.IsCancellationRequested)
                TelegramStatusText.Text = "加载预览失败：" + error.Message;
        }
        finally
        {
            if (ReferenceEquals(_telegramPreviewCts, cts)) _telegramPreviewCts = null;
            cts.Dispose();
        }
    }

    private async void TelegramTest_Click(object sender, RoutedEventArgs e)
    {
        if (_operationOpen || !_managerTelegramOpen) return;
        await RunRuntimeCommandAsync(
            "测试连通性",
            "正在测试连通性…",
            TelegramRequest("tg_test_connection"),
            reloadLibrary: false,
            result => result.Error is { } error
                ? ("测试连通性失败", error, null)
                : ("测试连通性完成", "Telegram 连接成功。", null));
    }

    private async void TelegramDownloadSelected_Click(object sender, RoutedEventArgs e) =>
        await DownloadTelegramAsync(all: false, toLibrary: false);

    private async void TelegramDownloadAll_Click(object sender, RoutedEventArgs e) =>
        await DownloadTelegramAsync(all: true, toLibrary: false);

    private async void TelegramImportSelected_Click(object sender, RoutedEventArgs e) =>
        await DownloadTelegramAsync(all: false, toLibrary: true);

    private async void TelegramImportAll_Click(object sender, RoutedEventArgs e) =>
        await DownloadTelegramAsync(all: true, toLibrary: true);

    private async Task DownloadTelegramAsync(bool all, bool toLibrary)
    {
        if (_operationOpen || !_managerTelegramOpen) return;
        if (_telegramPackName is null || _telegramRows.Count == 0)
        {
            ShowToast("请先解析贴纸包。");
            return;
        }
        var items = all ? _telegramRows.Select(row => row.Item).ToArray() : TelegramSelectedItems();
        if (items.Length == 0) return;
        if (toLibrary)
        {
            await RunRuntimeCommandAsync(
                "入库 TG 贴纸",
                "正在下载并入库…",
                TelegramRequest("tg_download", items: items, kind: "library", format: "auto"),
                reloadLibrary: true,
                SummarizeTelegramImportResult);
            return;
        }
        string? folder = await PickTelegramFolderAsync();
        if (string.IsNullOrWhiteSpace(folder))
        {
            ShowToast("没有选择保存位置。");
            return;
        }
        await RunRuntimeCommandAsync(
            "下载 TG 贴纸",
            "正在下载贴纸…",
            TelegramRequest("tg_download", items: items, kind: "files", destination: folder,
                format: TelegramFormatKey(), zip: TelegramZipCheck.IsChecked == true),
            reloadLibrary: false,
            SummarizeTelegramDownloadResult);
    }

    private static (string Title, string Message, string? Detail) SummarizeTelegramDownloadResult(LibraryResult result)
    {
        if (result.Error is { } error) return ("下载 TG 贴纸失败", error, null);
        var detail = new List<string>();
        if (!string.IsNullOrWhiteSpace(result.Destination)) detail.Add("保存位置：" + result.Destination);
        if (result.Warnings is { Length: > 0 } warnings) detail.AddRange(warnings);
        string title = "下载完成" + (result.Failed > 0 ? "（部分失败）" : "");
        return (title, $"下载 {result.Count} 张，失败 {result.Failed} 张。", detail.Count == 0 ? null : string.Join("\n", detail));
    }

    private static (string Title, string Message, string? Detail) SummarizeTelegramImportResult(LibraryResult result)
    {
        if (result.Error is { } error) return ("入库 TG 贴纸失败", error, null);
        string title = "入库 TG 贴纸完成" + (result.Failed > 0 ? "（部分失败）" : "");
        return (title, $"导入 {result.Count} 张，重复 {result.Skipped} 张，失败 {result.Failed} 张。", null);
    }

    private void TelegramExportPackage_Click(object sender, RoutedEventArgs e)
    {
        if (_telegramPackName is null || _telegramPackUrl is null || _telegramRows.Count == 0)
        {
            ShowToast("请先解析贴纸包。");
            return;
        }
        if (_operationOpen) return;
        _telegramPackageId = null;
        _telegramPackageFolder = null;
        _dialogKind = DialogKind.TelegramPackageId;
        _dialogSticker = null;
        DialogTitle.Text = "导出为资源包";
        DialogMessage.Text = "请输入资源包 ID（同时作为分类夹名称和 ZIP 文件名）：";
        DialogInput.Text = _telegramPackTitle ?? _telegramPackName ?? "TG";
        DialogConfirmButton.Content = "下一步";
        ShowDialog();
    }

    private async Task ExportTelegramPackageAsync(string id, string folder, bool overwrite)
    {
        if (_telegramPackName is null || _telegramPackUrl is null) return;
        await RunRuntimeCommandAsync(
            "导出资源包",
            "正在导出资源包…",
            TelegramRequest("tg_single_package", items: _telegramRows.Select(row => row.Item).ToArray(),
                destination: folder, packageId: id, sourceUrl: _telegramPackUrl, overwrite: overwrite),
            reloadLibrary: true,
            SummarizeTelegramPackageResult);
    }

    private static (string Title, string Message, string? Detail) SummarizeTelegramPackageResult(LibraryResult result)
    {
        if (result.Error is { } error) return ("资源包导出失败", error, null);
        var detail = new List<string>();
        if (!string.IsNullOrWhiteSpace(result.Destination)) detail.Add("资源包：" + result.Destination);
        if (result.Warnings is { Length: > 0 } warnings) detail.AddRange(warnings);
        string title = "资源包导出完成" + (result.Failed > 0 ? "（部分失败）" : "");
        string message = $"处理成功 {result.Count + result.Skipped} 张，重复合并 {result.Skipped} 张，获取失败跳过 {result.Failed} 张。";
        return (title, message, detail.Count == 0 ? null : string.Join("\n", detail));
    }

    private async Task<string?> PickTelegramFolderAsync()
    {
        if (_systemDialogOpen || _operationOpen) return null;
        _focusHideTimer.Stop();
        _systemDialogOpen = true;
        try
        {
            var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker, _hwnd);
            var picked = await picker.PickSingleFolderAsync();
            return picked?.Path;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            ShowToast("选择保存位置失败：" + error.Message);
            return null;
        }
        finally
        {
            _systemDialogOpen = false;
            _pointerWasInside = false;
            if (!_closed)
            {
                Activate();
                NativeMethods.SetForegroundWindow(_hwnd);
            }
        }
    }

    private void TelegramBatch_Click(object sender, RoutedEventArgs e)
    {
        if (_operationOpen) return;
        TelegramBatchOverlay.Visibility = Visibility.Visible;
        TelegramBatchStatusText.Text = "";
        TelegramBatchStartButton.IsEnabled = true;
        DispatcherQueue.TryEnqueue(() => TelegramBatchLinksBox.Focus(FocusState.Programmatic));
    }

    private async void TelegramBatchBrowse_Click(object sender, RoutedEventArgs e)
    {
        string? folder = await PickTelegramFolderAsync();
        if (!string.IsNullOrWhiteSpace(folder)) TelegramBatchFolderBox.Text = folder;
    }

    private void TelegramBatchCancel_Click(object sender, RoutedEventArgs e)
    {
        if (OperationLayer.Visibility == Visibility.Visible) return;
        TelegramBatchOverlay.Visibility = Visibility.Collapsed;
    }

    private async void TelegramBatchStart_Click(object sender, RoutedEventArgs e)
    {
        if (_operationOpen || !_managerTelegramOpen) return;
        var links = TelegramBatchLinksBox.Text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim()).Where(line => line.Length > 0).ToArray();
        string destination = TelegramBatchFolderBox.Text.Trim();
        if (links.Length == 0)
        {
            TelegramBatchStatusText.Text = "请输入至少一个 TG 链接。";
            return;
        }
        if (destination.Length == 0)
        {
            TelegramBatchStatusText.Text = "请选择保存目录。";
            return;
        }
        TelegramBatchStartButton.IsEnabled = false;
        TelegramBatchStatusText.Text = "正在批量打包…";
        await RunRuntimeCommandAsync(
            "批量打包 Telegram 贴纸",
            "正在批量打包…",
            TelegramRequest("tg_batch_package", links: links, destination: destination),
            reloadLibrary: true,
            SummarizeTelegramBatchResult,
            OnTelegramBatchCompleted);
        if (!_closed && TelegramBatchStartButton is not null) TelegramBatchStartButton.IsEnabled = true;
    }

    private static (string Title, string Message, string? Detail) SummarizeTelegramBatchResult(LibraryResult result)
    {
        if (result.Error is { } error) return ("批量打包失败", error, null);
        var detail = new List<string>();
        foreach (var row in result.BatchRows ?? [])
            detail.Add($"{(row.Index + 1).ToString(CultureInfo.InvariantCulture)}. [{row.Status}] {row.Message}");
        string title = "批量打包完成" + (result.Failed > 0 ? "（部分失败）" : "");
        string message = $"成功 {result.Count} 包，失败 {result.Failed} 包，取消 {result.Cancelled} 包。";
        if (!string.IsNullOrWhiteSpace(result.Destination)) detail.Insert(0, "保存位置：" + result.Destination);
        return (title, message, detail.Count == 0 ? null : string.Join("\n", detail));
    }

    private void OnTelegramBatchCompleted(LibraryResult result)
    {
        if (!_managerTelegramOpen || TelegramBatchStatusText is null) return;
        if (result.Error is { } error)
        {
            TelegramBatchStatusText.Text = error;
            return;
        }
        var lines = new List<string>
        {
            $"成功 {result.Count} 包，失败 {result.Failed} 包，取消 {result.Cancelled} 包。",
        };
        if (!string.IsNullOrWhiteSpace(result.Destination)) lines.Add("保存位置：" + result.Destination);
        foreach (var row in result.BatchRows ?? [])
            lines.Add($"{(row.Index + 1).ToString(CultureInfo.InvariantCulture)}. [{row.Status}] {row.Message}");
        TelegramBatchStatusText.Text = string.Join("\n", lines);
    }

    // ---------------------------------------------------------------- QQ cache import

    private void OpenQqPage()
    {
        if (_operationOpen) return;
        ExitManagerMultiSelect();
        if (_managerCategorySelect) ExitCategoryMultiSelect();
        if (!IsManagerOpen) OpenManagerCore(null);
        else _managerSettingsOpen = false;
        _managerSimilarityOpen = false;
        _managerExchangeOpen = false;
        _managerTelegramOpen = false;
        _managerWechatOpen = false;
        ExchangeCategoryOverlay.Visibility = Visibility.Collapsed;
        CancelSimilarityThumbs();
        _managerQqOpen = true;
        ResetQqPage();
        PopulateQqCategoryBox();
        UpdateManagerPageVisibility();
        UpdateManagerToolbar();
        UpdateQqControls();
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_managerQqOpen && ManagerLayer.Visibility == Visibility.Visible)
                QqBackButton.Focus(FocusState.Programmatic);
        });
        _ = DiscoverQqAsync(null);
    }

    private void CloseQqPage()
    {
        if (!_managerQqOpen) return;
        _managerQqOpen = false;
        _managerSettingsOpen = false;
        _qqGeneration++;
        _qqDiscovering = false;
        CancelQqPreview();
        UpdateManagerPageVisibility();
        UpdateManagerToolbar();
        FocusAfterOverlayClosed();
    }

    private void ResetQqPage()
    {
        _qqGeneration++;
        _qqDiscovering = false;
        CancelQqPreview();
        _qqSources = [];
        _qqDirectory = null;
        _qqAccount = null;
        _qqKind = null;
        _qqUpdating = true;
        try
        {
            QqAccountBox.ItemsSource = null;
            QqKindBox.ItemsSource = null;
            QqDirectoryBox.Text = "";
            QqCategoryBox.ItemsSource = null;
        }
        finally
        {
            _qqUpdating = false;
        }
        QqResultsGrid.ItemsSource = null;
        _qqRows.Clear();
        QqStatusText.Text = "";
        QqSummaryText.Text = "尚未扫描出表情";
        UpdateQqControls();
    }

    private void CancelQqPreview()
    {
        StopQqDetailPreview();
        var cts = _qqPreviewCts;
        _qqPreviewCts = null;
        cts?.Cancel();
    }

    private void QqResultsGrid_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (!_managerQqOpen || _operationOpen) return;
        if (FindQqRow(e.OriginalSource as DependencyObject) is not { } row) return;
        e.Handled = true;
        ShowQqDetailPreview(row);
    }

    private static QqStickerRow? FindQqRow(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is FrameworkElement { DataContext: QqStickerRow row }) return row;
            source = VisualTreeHelper.GetParent(source);
        }
        return null;
    }

    private void QqPreviewOverlay_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && IsDescendantOf(source, QqPreviewCard)) return;
        StopQqDetailPreview();
    }

    private void QqPreviewClose_Click(object sender, RoutedEventArgs e) => StopQqDetailPreview();

    private void ShowQqDetailPreview(QqStickerRow row)
    {
        StopQqDetailPreview();
        QqPreviewTitle.Text = row.Label;
        QqPreviewInfo.Text = string.Join("\n", new[] { row.Details, row.Item.Animated ? "正在加载动图预览…" : "正在加载预览…" }
            .Where(text => !string.IsNullOrWhiteSpace(text)));
        QqPreviewImage.Source = row.Preview;
        QqPreviewOverlay.Visibility = Visibility.Visible;
        var cts = new CancellationTokenSource();
        _qqDetailCts = cts;
        _ = LoadQqDetailPreviewAsync(row, cts);
    }

    private async Task LoadQqDetailPreviewAsync(QqStickerRow row, CancellationTokenSource cts)
    {
        try
        {
            if (_qqDirectory is null || _qqAccount is null || _qqKind is null)
            {
                QqPreviewInfo.Text = "预览加载失败：缺少扫描信息";
                return;
            }
            var outcome = await Runtime.RunAsync(
                new LibraryCommand("qq_detail", Value: _qqDirectory, Account: _qqAccount, Kind: _qqKind,
                    Items: new[] { row.Item }),
                false, cts.Token, null).ConfigureAwait(true);
            if (cts.IsCancellationRequested || !ReferenceEquals(_qqDetailCts, cts)) return;
            if (!string.IsNullOrWhiteSpace(outcome.Result.Error))
            {
                QqPreviewInfo.Text = outcome.Result.Error;
                return;
            }
            var preview = outcome.Result.Previews?.FirstOrDefault(item =>
                string.Equals(item.Id, row.Item.Id, StringComparison.OrdinalIgnoreCase));
            if (preview is null)
            {
                QqPreviewInfo.Text = string.Join("\n", new[] { row.Details, "预览加载失败" }
                    .Where(text => !string.IsNullOrWhiteSpace(text)));
                return;
            }
            var still = await WpfImageBridge.FromWpfBitmapAsync(preview.Still, 320).ConfigureAwait(true);
            if (cts.IsCancellationRequested || !ReferenceEquals(_qqDetailCts, cts)) return;
            if (still is not null) QqPreviewImage.Source = still;
            if (preview.Native is { HasMotion: true } frames)
            {
                QqPreviewInfo.Text = string.Join("\n", new[] { row.Details, "动图预览" }
                    .Where(text => !string.IsNullOrWhiteSpace(text)));
                StartQqDetailAnimation(frames, cts);
            }
            else
            {
                QqPreviewInfo.Text = string.Join("\n", new[] { row.Details, row.Item.Animated ? "静态首帧" : "" }
                    .Where(text => !string.IsNullOrWhiteSpace(text)));
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            if (ReferenceEquals(_qqDetailCts, cts))
                QqPreviewInfo.Text = "预览加载失败：" + error.Message;
        }
    }

    private void StartQqDetailAnimation(SuzuEmojy.Windows.Controls.PreviewFrames frames, CancellationTokenSource cts)
    {
        _qqDetailFrames = frames;
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = frames.Delay;
        timer.IsRepeating = false;
        timer.Tick += async (_, _) => await AdvanceQqDetailFrameAsync(cts);
        _qqDetailTimer = timer;
        timer.Start();
    }

    private async Task AdvanceQqDetailFrameAsync(CancellationTokenSource cts)
    {
        if (cts.IsCancellationRequested || !ReferenceEquals(_qqDetailCts, cts) || _qqDetailFrames is not { } frames) return;
        try
        {
            if (!frames.Advance()) return;
            if (frames.Current is System.Windows.Media.Imaging.BitmapSource source)
            {
                var image = await WpfImageBridge.FromWpfBitmapAsync(source, 320).ConfigureAwait(true);
                if (cts.IsCancellationRequested || !ReferenceEquals(_qqDetailCts, cts)) return;
                if (image is not null) QqPreviewImage.Source = image;
            }
            if (!cts.IsCancellationRequested && ReferenceEquals(_qqDetailCts, cts) && _qqDetailTimer is { } timer)
            {
                timer.Interval = frames.Delay;
                timer.Start();
            }
        }
        catch (Exception)
        {
        }
    }

    private void StopQqDetailPreview()
    {
        var cts = _qqDetailCts;
        _qqDetailCts = null;
        cts?.Cancel();
        cts?.Dispose();
        _qqDetailTimer?.Stop();
        _qqDetailTimer = null;
        _qqDetailFrames = null;
        if (QqPreviewOverlay is not null) QqPreviewOverlay.Visibility = Visibility.Collapsed;
        if (QqPreviewImage is not null) QqPreviewImage.Source = null;
    }

    private void PopulateQqCategoryBox()
    {
        var categories = new List<string> { "（不指定分类夹）" };
        if (_snapshot is not null)
            categories.AddRange(_snapshot.Categories.Select(category => category.Name));
        _qqUpdating = true;
        try
        {
            QqCategoryBox.ItemsSource = categories;
            int selected = 0;
            if (IsManagerOpen && ManagerInCategoryScope)
            {
                int found = categories.FindIndex(name => string.Equals(name, _managerScope, StringComparison.Ordinal));
                if (found >= 0) selected = found;
            }
            QqCategoryBox.SelectedIndex = categories.Count > 1 ? selected : 0;
        }
        finally
        {
            _qqUpdating = false;
        }
    }

    private async Task DiscoverQqAsync(string? directory)
    {
        if (_qqDiscovering || _operationOpen || !_managerQqOpen) return;
        int generation = _qqGeneration;
        _qqDiscovering = true;
        UpdateQqControls();
        QqStatusText.Text = "正在查找 QQ 缓存…";
        try
        {
            var outcome = await Runtime.RunAsync(new LibraryCommand("qq_discover", Value: directory),
                false, CancellationToken.None, null).ConfigureAwait(true);
            if (generation != _qqGeneration || !_managerQqOpen) return;
            if (!string.IsNullOrWhiteSpace(outcome.Result.Error))
                throw new InvalidOperationException(outcome.Result.Error);
            if (!string.IsNullOrWhiteSpace(outcome.Result.Destination))
            {
                _qqDirectory = outcome.Result.Destination;
                QqDirectoryBox.Text = _qqDirectory;
            }
            _qqSources = outcome.Result.Sources ?? [];
            PopulateQqAccounts();
            QqStatusText.Text = _qqSources.Length == 0
                ? (directory is null
                    ? "未自动找到 QQ 缓存，请点击“选择数据目录…”指定 Tencent Files 目录。"
                    : "该目录下没有找到有效的 QQ 缓存账号和分组。")
                : $"已找到 {_qqSources.Length} 个 QQ 账号，请选择账号和缓存分组后开始扫描。";
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            if (generation == _qqGeneration && _managerQqOpen)
                QqStatusText.Text = "查找 QQ 缓存失败：" + error.Message;
        }
        finally
        {
            if (generation == _qqGeneration)
            {
                _qqDiscovering = false;
                if (_managerQqOpen) UpdateQqControls();
            }
        }
    }

    private void PopulateQqAccounts()
    {
        _qqUpdating = true;
        try
        {
            var choices = _qqSources
                .Select(source => new QqChoice(source.Key, source.Key))
                .ToArray();
            QqAccountBox.ItemsSource = choices;
            QqAccountBox.SelectedIndex = choices.Length > 0 ? 0 : -1;
            _qqAccount = choices.Length > 0 ? choices[0].Key : null;
            PopulateQqKinds();
        }
        finally
        {
            _qqUpdating = false;
            UpdateQqControls();
        }
    }

    private void PopulateQqKinds()
    {
        var source = _qqSources.FirstOrDefault(account => string.Equals(account.Key, _qqAccount, StringComparison.Ordinal));
        var choices = (source?.Options ?? [])
            .Select(option => new QqChoice(option.Key, option.Label))
            .ToArray();
        QqKindBox.ItemsSource = choices;
        QqKindBox.SelectedIndex = choices.Length > 0 ? 0 : -1;
        _qqKind = choices.Length > 0 ? choices[0].Key : null;
    }

    private void UpdateQqControls()
    {
        if (QqBackButton is null) return;
        bool idle = !_qqDiscovering && !_operationOpen;
        bool hasSource = _qqSources.Length > 0;
        bool hasResults = _qqRows.Count > 0;
        int selected = QqResultsGrid.SelectedItems.Count;
        QqBackButton.IsEnabled = true;
        QqAutoFindButton.IsEnabled = idle;
        QqChooseDataButton.IsEnabled = idle;
        QqAccountBox.IsEnabled = idle && hasSource;
        QqKindBox.IsEnabled = idle && hasSource;
        QqCategoryBox.IsEnabled = idle;
        QqScanButton.IsEnabled = idle && hasSource && _qqAccount is not null && _qqKind is not null;
        QqImportSelectedButton.IsEnabled = idle && selected > 0;
        QqImportAllButton.IsEnabled = idle && hasResults;
        QqExportSelectedButton.IsEnabled = idle && selected > 0;
        QqExportAllButton.IsEnabled = idle && hasResults;
        QqRecycleSelectedButton.IsEnabled = idle && selected > 0;
        QqSelectAllButton.IsEnabled = idle && hasResults;
        QqInvertSelectionButton.IsEnabled = idle && hasResults;
        QqSummaryText.Text = hasResults ? $"共 {_qqRows.Count} 张，已选 {selected} 张" : "尚未扫描出表情";
    }

    private void QqBack_Click(object sender, RoutedEventArgs e) => CloseQqPage();

    private void QqAccount_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_qqUpdating) return;
        _qqAccount = (QqAccountBox.SelectedItem as QqChoice)?.Key;
        _qqUpdating = true;
        try
        {
            PopulateQqKinds();
        }
        finally
        {
            _qqUpdating = false;
        }
        ClearQqResults();
        UpdateQqControls();
    }

    private void QqKind_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_qqUpdating) return;
        _qqKind = (QqKindBox.SelectedItem as QqChoice)?.Key;
        ClearQqResults();
        UpdateQqControls();
    }

    private void QqResults_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateQqControls();

    private async void QqAutoFind_Click(object sender, RoutedEventArgs e)
    {
        if (_qqDiscovering || _operationOpen) return;
        ResetQqPage();
        PopulateQqCategoryBox();
        await DiscoverQqAsync(null);
    }

    private async void QqChooseData_Click(object sender, RoutedEventArgs e)
    {
        if (_systemDialogOpen || _operationOpen || _qqDiscovering) return;
        _focusHideTimer.Stop();
        _systemDialogOpen = true;
        string? folder = null;
        try
        {
            var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker, _hwnd);
            var picked = await picker.PickSingleFolderAsync();
            folder = picked?.Path;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (_managerQqOpen) QqStatusText.Text = "选择 QQ 数据目录失败：" + error.Message;
        }
        finally
        {
            _systemDialogOpen = false;
            _pointerWasInside = false;
        }
        if (string.IsNullOrWhiteSpace(folder) || !_managerQqOpen) return;
        if (!_closed)
        {
            Activate();
            NativeMethods.SetForegroundWindow(_hwnd);
        }
        ResetQqPage();
        PopulateQqCategoryBox();
        QqDirectoryBox.Text = folder;
        await DiscoverQqAsync(folder);
    }

    private async void QqScan_Click(object sender, RoutedEventArgs e) => await ScanQqAsync();

    private async void QqImportSelected_Click(object sender, RoutedEventArgs e) => await ImportQqAsync(all: false);

    private async void QqImportAll_Click(object sender, RoutedEventArgs e) => await ImportQqAsync(all: true);

    private async void QqExportSelected_Click(object sender, RoutedEventArgs e) => await ExportQqAsync(all: false);

    private async void QqExportAll_Click(object sender, RoutedEventArgs e) => await ExportQqAsync(all: true);

    private void QqRecycleSelected_Click(object sender, RoutedEventArgs e)
    {
        if (_operationOpen) return;
        var items = SelectedQqItems();
        if (items.Length == 0)
        {
            QqStatusText.Text = "请先选择要清理的 QQ 缓存。";
            return;
        }
        _qqRecycleItems = items;
        _dialogKind = DialogKind.QqRecycle;
        _dialogSticker = null;
        DialogTitle.Text = "清理 QQ 缓存";
        DialogMessage.Text =
            $"确定将选中的 {items.Length} 个 QQ 缓存文件移到 Windows 回收站吗？\n\n这不会删除图库中的副本，也不会删除未选中的缓存文件。";
        DialogConfirmButton.Content = "移到回收站";
        ShowDialog();
    }

    private void QqSelectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var row in _qqRows)
        {
            if (!QqResultsGrid.SelectedItems.Contains(row))
                QqResultsGrid.SelectedItems.Add(row);
        }
    }

    private void QqInvertSelection_Click(object sender, RoutedEventArgs e)
    {
        var selected = new HashSet<object>(QqResultsGrid.SelectedItems.Cast<object>());
        QqResultsGrid.SelectedItems.Clear();
        foreach (var row in _qqRows)
        {
            if (!selected.Contains(row))
                QqResultsGrid.SelectedItems.Add(row);
        }
    }

    private async Task ScanQqAsync()
    {
        if (_operationOpen) return;
        if (_qqDirectory is null || _qqAccount is null || _qqKind is null)
        {
            QqStatusText.Text = "请先选择 QQ 账号和缓存分组。";
            return;
        }
        ClearQqResults();
        QqStatusText.Text = "正在扫描 QQ 缓存…";
        await RunRuntimeCommandAsync(
            "扫描 QQ 缓存",
            "正在扫描 QQ 缓存…",
            new LibraryCommand("qq_scan", Value: _qqDirectory, Account: _qqAccount, Kind: _qqKind),
            reloadLibrary: false,
            SummarizeQqScan,
            OnQqScanCompleted);
    }

    private void OnQqScanCompleted(LibraryResult result)
    {
        if (!_managerQqOpen) return;
        var items = result.Items ?? [];
        SetQqResults(items);
        if (items.Length == 0)
        {
            QqStatusText.Text = "未找到 QQ 表情。";
            return;
        }
        QqStatusText.Text = $"扫描完成，共找到 {items.Length} 张表情。";
        StartQqPreviewLoading();
    }

    private async Task ImportQqAsync(bool all)
    {
        if (_operationOpen) return;
        if (_qqDirectory is null || _qqAccount is null || _qqKind is null) return;
        var items = all ? AllQqItems() : SelectedQqItems();
        if (items.Length == 0)
        {
            QqStatusText.Text = all ? "没有可导入的 QQ 表情。" : "请先选择要导入的 QQ 表情。";
            return;
        }
        string? category = QqCategoryBox.SelectedIndex > 0 ? QqCategoryBox.SelectedItem as string : null;
        var paths = items.Select(item => item.Id).ToArray();
        await RunRuntimeCommandAsync(
            "导入 QQ 表情",
            all ? "正在导入全部 QQ 表情…" : "正在导入选中的 QQ 表情…",
            new LibraryCommand("qq_import", Value: _qqDirectory, Account: _qqAccount, Kind: _qqKind,
                Paths: paths, Category: category),
            reloadLibrary: true,
            SummarizeQqImport);
    }

    private async Task ExportQqAsync(bool all)
    {
        if (_operationOpen || _systemDialogOpen) return;
        if (_qqDirectory is null || _qqAccount is null || _qqKind is null) return;
        var items = all ? AllQqItems() : SelectedQqItems();
        if (items.Length == 0)
        {
            QqStatusText.Text = all ? "没有可导出的 QQ 表情。" : "请先选择要导出的 QQ 表情。";
            return;
        }
        _focusHideTimer.Stop();
        _systemDialogOpen = true;
        string? folder = null;
        try
        {
            var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker, _hwnd);
            var picked = await picker.PickSingleFolderAsync();
            folder = picked?.Path;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (_managerQqOpen) QqStatusText.Text = "选择导出目录失败：" + error.Message;
        }
        finally
        {
            _systemDialogOpen = false;
            _pointerWasInside = false;
        }
        if (string.IsNullOrWhiteSpace(folder) || !_managerQqOpen) return;
        if (!_closed)
        {
            Activate();
            NativeMethods.SetForegroundWindow(_hwnd);
        }
        await RunRuntimeCommandAsync(
            "导出 QQ 表情",
            all ? "正在导出全部 QQ 表情…" : "正在导出选中的 QQ 表情…",
            new LibraryCommand("qq_export", Value: _qqDirectory, Account: _qqAccount, Kind: _qqKind,
                Items: items, Destination: folder),
            reloadLibrary: false,
            SummarizeQqExport);
    }

    private async Task RecycleQqAsync(ExternalSticker[] items)
    {
        if (_operationOpen || _qqDirectory is null || _qqAccount is null || _qqKind is null) return;
        await RunRuntimeCommandAsync(
            "清理 QQ 缓存",
            "正在将所选 QQ 缓存移到回收站…",
            new LibraryCommand("qq_recycle", Value: _qqDirectory, Account: _qqAccount, Kind: _qqKind, Items: items),
            reloadLibrary: false,
            SummarizeQqRecycle,
            RemoveQqRows);
    }

    private void RemoveQqRows(LibraryResult result)
    {
        var removed = result.RemovedIds;
        if (removed is not { Length: > 0 }) return;
        var ids = new HashSet<string>(removed, StringComparer.OrdinalIgnoreCase);
        var gone = _qqRows.Where(row => ids.Contains(row.Item.Id)).ToArray();
        if (gone.Length == 0) return;
        QqResultsGrid.ItemsSource = null;
        foreach (var row in gone) _qqRows.Remove(row);
        QqResultsGrid.ItemsSource = _qqRows;
        UpdateQqControls();
        QqStatusText.Text = $"已清理 {gone.Length} 个 QQ 缓存文件。";
    }

    private void ClearQqResults()
    {
        CancelQqPreview();
        QqResultsGrid.ItemsSource = null;
        _qqRows.Clear();
        QqSummaryText.Text = "尚未扫描出表情";
        UpdateQqControls();
    }

    private void SetQqResults(ExternalSticker[] items)
    {
        CancelQqPreview();
        QqResultsGrid.ItemsSource = null;
        _qqRows.Clear();
        foreach (var item in items) _qqRows.Add(new QqStickerRow(item));
        QqResultsGrid.ItemsSource = _qqRows;
        UpdateQqControls();
    }

    private ExternalSticker[] SelectedQqItems() =>
        QqResultsGrid.SelectedItems.OfType<QqStickerRow>().Select(row => row.Item).ToArray();

    private ExternalSticker[] AllQqItems() => _qqRows.Select(row => row.Item).ToArray();

    private void StartQqPreviewLoading()
    {
        CancelQqPreview();
        if (_qqRows.Count == 0 || _qqDirectory is null || _qqAccount is null || _qqKind is null) return;
        var cts = new CancellationTokenSource();
        _qqPreviewCts = cts;
        var rows = _qqRows.ToArray();
        _ = LoadQqPreviewsAsync(rows, _qqDirectory, _qqAccount, _qqKind, cts);
    }

    private async Task LoadQqPreviewsAsync(QqStickerRow[] rows, string directory, string account, string kind,
        CancellationTokenSource cts)
    {
        var token = cts.Token;
        int loaded = 0;
        try
        {
            for (int offset = 0; offset < rows.Length; offset += 18)
            {
                token.ThrowIfCancellationRequested();
                var batch = rows.Skip(offset).Take(18).ToArray();
                var outcome = await Runtime.RunAsync(
                    new LibraryCommand("qq_previews", Value: directory, Account: account, Kind: kind,
                        Items: batch.Select(row => row.Item).ToArray()),
                    false, token, null).ConfigureAwait(true);
                if (token.IsCancellationRequested || !_managerQqOpen) break;
                if (!string.IsNullOrWhiteSpace(outcome.Result.Error))
                    throw new InvalidOperationException(outcome.Result.Error);
                var previews = outcome.Result.Previews ?? [];
                foreach (var preview in previews)
                {
                    var row = batch.FirstOrDefault(item =>
                        string.Equals(item.Item.Id, preview.Id, StringComparison.OrdinalIgnoreCase));
                    if (row is null) continue;
                    var image = await WpfImageBridge.FromWpfBitmapAsync(preview.Still, 160).ConfigureAwait(true);
                    if (token.IsCancellationRequested) break;
                    if (image is not null)
                    {
                        row.Preview = image;
                        loaded++;
                    }
                }
                if (!token.IsCancellationRequested)
                    QqStatusText.Text = $"正在加载预览：{Math.Min(offset + 18, rows.Length)} / {rows.Length}";
            }
            if (!token.IsCancellationRequested && _managerQqOpen)
                QqStatusText.Text = $"预览加载完成：{loaded} / {rows.Length}";
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            if (_managerQqOpen && !token.IsCancellationRequested)
                QqStatusText.Text = "加载预览失败：" + error.Message;
        }
        finally
        {
            if (ReferenceEquals(_qqPreviewCts, cts)) _qqPreviewCts = null;
            cts.Dispose();
        }
    }

    private static (string Title, string Message, string? Detail) SummarizeQqScan(LibraryResult result)
    {
        var count = result.Items?.Length ?? 0;
        return ("QQ 扫描完成", count > 0 ? $"共找到 {count} 张表情。" : "未找到 QQ 表情。", null);
    }

    private static (string Title, string Message, string? Detail) SummarizeQqImport(LibraryResult result)
    {
        var detail = new List<string>();
        if (result.Cancelled > 0) detail.Add("操作被取消；已经导入的表情会保留。");
        if (result.Warnings is { Length: > 0 } warnings) detail.AddRange(warnings);
        string title = "导入 QQ 表情完成" + (result.Failed > 0 ? "（部分失败）" : "");
        string message = $"导入 {result.Count} 张，重复 {result.Skipped} 张，失败 {result.Failed} 张。";
        return (title, message, detail.Count == 0 ? null : string.Join("\n", detail));
    }

    private static (string Title, string Message, string? Detail) SummarizeQqExport(LibraryResult result)
    {
        var detail = new List<string>();
        if (!string.IsNullOrWhiteSpace(result.Destination)) detail.Add("导出目录：" + result.Destination);
        if (result.Warnings is { Length: > 0 } warnings) detail.AddRange(warnings);
        string title = "导出 QQ 表情完成" + (result.Failed > 0 ? "（部分失败）" : "");
        string message = $"导出 {result.Count} 张，失败 {result.Failed} 张。";
        return (title, message, detail.Count == 0 ? null : string.Join("\n", detail));
    }

    private static (string Title, string Message, string? Detail) SummarizeQqRecycle(LibraryResult result)
    {
        var detail = new List<string>();
        if (result.Warnings is { Length: > 0 } warnings) detail.AddRange(warnings);
        string title = "清理 QQ 缓存完成" + (result.Failed > 0 ? "（部分失败）" : "");
        string message = $"已移到回收站 {result.Count} 张，失败 {result.Failed} 张。";
        return (title, message, detail.Count == 0 ? null : string.Join("\n", detail));
    }

    // ---------------------------------------------------------------- Similarity

    private void OpenSimilarityPage()
    {
        if (_operationOpen) return;
        ExitManagerMultiSelect();
        if (_managerCategorySelect) ExitCategoryMultiSelect();
        if (_managerSimilarityOpen && ManagerLayer.Visibility == Visibility.Visible) return;
        if (!IsManagerOpen) OpenManagerCore(null);
        else _managerSettingsOpen = false;
        _managerQqOpen = false;
        _managerExchangeOpen = false;
        _managerTelegramOpen = false;
        _managerWechatOpen = false;
        ExchangeCategoryOverlay.Visibility = Visibility.Collapsed;
        CancelQqPreview();
        _managerSimilarityOpen = true;
        ResetSimilarityPage();
        UpdateManagerPageVisibility();
        UpdateManagerToolbar();
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_managerSimilarityOpen && ManagerLayer.Visibility == Visibility.Visible)
                SimilarityBackButton.Focus(FocusState.Programmatic);
        });
    }

    private void CloseSimilarityPage()
    {
        if (!_managerSimilarityOpen) return;
        _managerSimilarityOpen = false;
        _managerSettingsOpen = false;
        StopSimilarityViewer();
        StopSimilarityRematch();
        _similarityHasScanned = false;
        CancelSimilarityThumbs();
        UpdateManagerPageVisibility();
        UpdateManagerToolbar();
        FocusAfterOverlayClosed();
    }

    private void ResetSimilarityPage()
    {
        StopSimilarityViewer();
        StopSimilarityRematch();
        _similarityHasScanned = false;
        CancelSimilarityThumbs();
        _similarityGroups = [];
        _similarityEntries = [];
        _similaritySelected.Clear();
        _similarityCheckBoxes.Clear();
        SimilarityResultsPanel.Children.Clear();
        SimilarityEmptyHint.Visibility = Visibility.Visible;
        SimilarityStatusText.Text = "选择范围后点击“开始扫描”。";
        PopulateSimilarityChoices();
        SimilarityThresholdSlider.Value = 6;
        SimilarityThresholdValue.Text = "6";
        UpdateSimilarityControls();
    }

    private void PopulateSimilarityChoices()
    {
        _similarityPopulating = true;
        try
        {
            var scopes = new List<string> { "全部资源" };
            if (_snapshot is not null) scopes.AddRange(_snapshot.Categories.Select(category => category.Name));
            SimilarityScopeBox.ItemsSource = scopes;
            int selected = 0;
            if (IsManagerOpen && ManagerInCategoryScope)
            {
                int found = scopes.FindIndex(name => string.Equals(name, _managerScope, StringComparison.Ordinal));
                if (found >= 0) selected = found;
            }
            SimilarityScopeBox.SelectedIndex = scopes.Count > 1 ? selected : 0;
            SimilarityKindBox.ItemsSource = new[] { "全部图片", "仅静态图", "仅动图" };
            SimilarityKindBox.SelectedIndex = 0;
        }
        finally
        {
            _similarityPopulating = false;
        }
    }

    private void SimilarityFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_similarityPopulating || !_managerSimilarityOpen) return;
        bool wasScanned = _similarityHasScanned;
        StopSimilarityRematch();
        ClearSimilarityResults();
        _similarityHasScanned = false;
        if (wasScanned)
        {
            _similarityHasScanned = true;
            EnsureSimilarityRematchTimer();
            _similarityRematchTimer!.Stop();
            SimilarityStatusText.Text = "筛选条件已变化，正在重新扫描…";
            _similarityRematchTimer.Start();
        }
        else
        {
            SimilarityStatusText.Text = "选择范围后点击“开始扫描”。";
        }
    }

    private void CancelSimilarityThumbs()
    {
        var cts = _similarityThumbCts;
        _similarityThumbCts = null;
        cts?.Cancel();
    }

    private void SimilarityBack_Click(object sender, RoutedEventArgs e) => CloseSimilarityPage();

    private void SimilarityThreshold_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (SimilarityThresholdValue is null) return;
        SimilarityThresholdValue.Text = ((int)Math.Round(e.NewValue)).ToString(CultureInfo.InvariantCulture);
        if (!_similarityHasScanned || !_managerSimilarityOpen || _operationOpen) return;
        EnsureSimilarityRematchTimer();
        _similarityRematchTimer!.Stop();
        _similarityRematchTimer.Start();
    }

    private void EnsureSimilarityRematchTimer()
    {
        if (_similarityRematchTimer is not null) return;
        _similarityRematchTimer = DispatcherQueue.CreateTimer();
        _similarityRematchTimer.Interval = TimeSpan.FromMilliseconds(180);
        _similarityRematchTimer.IsRepeating = false;
        _similarityRematchTimer.Tick += (_, _) => _ = RematchSimilarityAsync();
    }

    private void StopSimilarityRematch()
    {
        _similarityRematchTimer?.Stop();
        var cts = _similarityRematchCts;
        _similarityRematchCts = null;
        cts?.Cancel();
    }

    private LibraryCommand BuildSimilarityCommand()
    {
        string? category = SimilarityScopeBox.SelectedIndex > 0 ? SimilarityScopeBox.SelectedItem as string : null;
        string kind = SimilarityKindBox.SelectedIndex switch
        {
            1 => "static",
            2 => "animated",
            _ => "all",
        };
        int threshold = (int)Math.Round(SimilarityThresholdSlider.Value);
        return new LibraryCommand("similarity", Category: category, Kind: kind, Threshold: threshold);
    }

    private async Task RematchSimilarityAsync()
    {
        if (!_managerSimilarityOpen || _operationOpen || !_similarityHasScanned) return;
        StopSimilarityRematch();
        var cts = new CancellationTokenSource();
        _similarityRematchCts = cts;
        SimilarityStatusText.Text = "正在按新阈值重新匹配…";
        try
        {
            var outcome = await Runtime.RunAsync(BuildSimilarityCommand(), false, cts.Token, null).ConfigureAwait(true);
            if (cts.IsCancellationRequested || !_managerSimilarityOpen || !ReferenceEquals(_similarityRematchCts, cts)) return;
            if (!string.IsNullOrWhiteSpace(outcome.Result.Error))
            {
                SimilarityStatusText.Text = outcome.Result.Error;
                return;
            }
            _similarityGroups = outcome.Result.SimilarityGroups ?? [];
            RebuildSimilarityResults();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            if (!cts.IsCancellationRequested) SimilarityStatusText.Text = "重新匹配失败：" + error.Message;
        }
        finally
        {
            if (ReferenceEquals(_similarityRematchCts, cts)) _similarityRematchCts = null;
            cts.Dispose();
        }
    }

    private async void SimilarityScan_Click(object sender, RoutedEventArgs e) => await ScanSimilarityAsync();

    private async Task ScanSimilarityAsync()
    {
        if (_operationOpen || !_managerSimilarityOpen) return;
        StopSimilarityRematch();
        _similarityHasScanned = false;
        var command = BuildSimilarityCommand();
        ClearSimilarityResults();
        SimilarityStatusText.Text = "正在扫描相似图片…";
        await RunRuntimeCommandAsync(
            "扫描相似图片",
            "正在扫描相似图片…",
            command,
            reloadLibrary: false,
            SummarizeSimilarityScan,
            OnSimilarityScanCompleted);
    }

    private void OnSimilarityScanCompleted(LibraryResult result)
    {
        if (!_managerSimilarityOpen) return;
        _similarityHasScanned = true;
        _similarityGroups = result.SimilarityGroups ?? [];
        RebuildSimilarityResults();
    }

    private void ClearSimilarityResults()
    {
        StopSimilarityViewer();
        CancelSimilarityThumbs();
        _similarityGroups = [];
        _similarityEntries = [];
        _similaritySelected.Clear();
        _similarityCheckBoxes.Clear();
        SimilarityResultsPanel.Children.Clear();
        SimilarityEmptyHint.Visibility = Visibility.Visible;
        UpdateSimilarityControls();
    }

    private void RebuildSimilarityResults()
    {
        StopSimilarityViewer();
        CancelSimilarityThumbs();
        _similaritySelected.Clear();
        _similarityCheckBoxes.Clear();
        _similarityEntries = [];
        SimilarityResultsPanel.Children.Clear();
        var cts = new CancellationTokenSource();
        _similarityThumbCts = cts;
        int groups = 0, total = 0;
        var entries = new List<SimilarityEntry>();
        foreach (var group in _similarityGroups)
        {
            if (group.Length < 2) continue;
            groups++;
            total += group.Length;
            for (int i = 0; i < group.Length; i++) entries.Add(new SimilarityEntry(group[i], groups, i));
            SimilarityResultsPanel.Children.Add(BuildSimilarityGroup(group, groups, cts.Token));
        }
        _similarityEntries = entries.ToArray();
        SimilarityEmptyHint.Visibility = groups == 0 ? Visibility.Visible : Visibility.Collapsed;
        SimilarityStatusText.Text = groups == 0
            ? "没有找到相似图片。"
            : $"找到 {groups} 组，共 {total} 张候选图片。";
        UpdateSimilarityControls();
    }

    private UIElement BuildSimilarityGroup(SimilarityImage[] group, int number, CancellationToken token)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        foreach (var image in group)
        {
            var picture = new Image { Stretch = Stretch.Uniform };
            var frame = new Border
            {
                Width = 148,
                Height = 112,
                Background = new SolidColorBrush(Color.FromArgb(255, 248, 233, 236)),
                CornerRadius = new CornerRadius(8),
                Child = picture,
            };
            ToolTipService.SetToolTip(frame, "点击查看大图");
            frame.Tapped += (_, args) =>
            {
                args.Handled = true;
                OpenSimilarityViewer(image.Path);
            };
            var check = new CheckBox
            {
                Tag = image.Path,
                IsChecked = false,
                Width = 30,
                Height = 30,
                MinHeight = 0,
                Padding = new Thickness(0),
                Margin = new Thickness(4),
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Left,
                Style = (Style)Root.Resources["PinkCheckBoxStyle"],
            };
            AutomationProperties.SetName(check, "选择删除 " + Path.GetFileName(image.Path));
            check.Click += SimilarityCheck_Click;
            var pictureArea = new Grid();
            pictureArea.Children.Add(frame);
            pictureArea.Children.Add(check);
            var name = new TextBlock
            {
                Text = Path.GetFileName(image.Path),
                FontSize = 13,
                Foreground = (Brush)Root.Resources["BodyInkBrush"],
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(1, 6, 1, 0),
            };
            var details = new TextBlock
            {
                Text = SimilarityDetails(image),
                FontSize = 11,
                Foreground = (Brush)Root.Resources["MutedRoseBrush"],
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var content = new StackPanel { Spacing = 1 };
            content.Children.Add(pictureArea);
            content.Children.Add(name);
            content.Children.Add(details);
            var card = new Border
            {
                Width = 160,
                Padding = new Thickness(5),
                Background = new SolidColorBrush(Color.FromArgb(255, 255, 248, 249)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(255, 240, 221, 225)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Child = content,
            };
            ToolTipService.SetToolTip(card, image.Path);
            row.Children.Add(card);
            _similarityCheckBoxes.Add(check);
            _ = LoadSimilarityThumbAsync(picture, image.Path, token);
        }
        var header = new TextBlock
        {
            Text = $"第 {number} 组 · {group.Length} 张",
            FontSize = 15,
            Foreground = (Brush)Root.Resources["DeepRoseBrush"],
        };
        var scroller = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollMode = ScrollMode.Enabled,
            VerticalScrollMode = ScrollMode.Disabled,
            Content = row,
        };
        var contentStack = new StackPanel { Spacing = 8 };
        var groupActions = new StackPanel { Orientation=Orientation.Horizontal,Spacing=14 };
        header.VerticalAlignment=VerticalAlignment.Center;
        groupActions.Children.Add(header);
        var compare=new Button { Content="并排对比与合并", CornerRadius=new CornerRadius(10) };
        compare.Click+=(_,_)=>_ = CompareGroupAsync(group,false);
        groupActions.Children.Add(compare);
        contentStack.Children.Add(groupActions);
        contentStack.Children.Add(scroller);
        return new Border
        {
            Padding = new Thickness(12),
            Background = new SolidColorBrush(Color.FromArgb(255, 255, 248, 249)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(255, 240, 221, 225)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Child = contentStack,
        };
    }

    private static string SimilarityDetails(SimilarityImage image)
    {
        string text = $"{image.Width} × {image.Height} · {image.Size / 1024.0:F1} KB";
        return image.Animated ? text + " · 动图" : text;
    }

    private async Task LoadSimilarityThumbAsync(Image target, string path, CancellationToken token)
    {
        try
        {
            var bitmap = await _thumbnails.LoadAsync(path, 320, token).ConfigureAwait(true);
            if (bitmap is null || token.IsCancellationRequested) return;
            target.Source = bitmap;
        }
        catch (Exception)
        {
            // A missing or unreadable thumbnail keeps the card's pink placeholder.
        }
    }

    private void SimilarityCheck_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { Tag: string path } check) return;
        bool marked = check.IsChecked == true;
        if (marked) _similaritySelected.Add(path);
        else _similaritySelected.Remove(path);
        SyncSimilarityViewerMark(path, marked);
        UpdateSimilarityControls();
    }

    private void SimilarityClearSelection_Click(object sender, RoutedEventArgs e)
    {
        foreach (var check in _similarityCheckBoxes) check.IsChecked = false;
        _similaritySelected.Clear();
        _similarityMarkSyncing = true;
        if (SimilarityViewerMark is not null) SimilarityViewerMark.IsChecked = false;
        _similarityMarkSyncing = false;
        UpdateSimilarityControls();
    }

    private void SyncSimilarityViewerMark(string path, bool marked)
    {
        if (!_similarityViewerOpen || _similarityViewerIndex < 0 || _similarityViewerIndex >= _similarityEntries.Length) return;
        if (!string.Equals(_similarityEntries[_similarityViewerIndex].Image.Path, path, StringComparison.OrdinalIgnoreCase)) return;
        _similarityMarkSyncing = true;
        SimilarityViewerMark.IsChecked = marked;
        _similarityMarkSyncing = false;
    }

    private void OpenSimilarityViewer(string path)
    {
        if (_operationOpen || !_managerSimilarityOpen) return;
        int index = Array.FindIndex(_similarityEntries, entry =>
            string.Equals(entry.Image.Path, path, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return;
        StopSimilarityRematch();
        _similarityViewerOpen = true;
        SimilarityViewerOverlay.Visibility = Visibility.Visible;
        _ = ShowSimilarityViewerEntryAsync(index);
    }

    private async Task ShowSimilarityViewerEntryAsync(int index)
    {
        if (index < 0 || index >= _similarityEntries.Length) return;
        CancelSimilarityViewerLoad();
        var cts = new CancellationTokenSource();
        _similarityViewerCts = cts;
        _similarityViewerIndex = index;
        var entry = _similarityEntries[index];
        var item = entry.Image;
        SimilarityViewerPrevButton.IsEnabled = index > 0;
        SimilarityViewerNextButton.IsEnabled = index + 1 < _similarityEntries.Length;
        SimilarityViewerTitle.Text = $"相似图片预览 · {index + 1} / {_similarityEntries.Length}";
        var categories = _snapshot?.Images
            .FirstOrDefault(sticker => string.Equals(sticker.Path, item.Path, StringComparison.OrdinalIgnoreCase))
            ?.Categories ?? [];
        var details = new List<string>
        {
            $"第 {entry.GroupNumber} 组 · 第 {entry.IndexInGroup + 1} 张 · {Path.GetFileName(item.Path)}",
            $"{item.Width} × {item.Height} · {item.Size / 1024.0:F1} KB" +
                (item.Animated ? $" · {item.Duration / 1000.0:F2} 秒 · 动图" : ""),
            categories.Length == 0 ? "无分类夹" : "分类夹：" + string.Join(", ", categories),
        };
        SimilarityViewerDetails.Text = string.Join("\n", details);
        _similarityMarkSyncing = true;
        SimilarityViewerMark.IsChecked = _similaritySelected.Contains(item.Path);
        _similarityMarkSyncing = false;
        SimilarityViewerImage.Source = null;
        try
        {
            var bitmap = await _thumbnails.LoadAsync(item.Path, 720, cts.Token).ConfigureAwait(true);
            if (cts.IsCancellationRequested || !_similarityViewerOpen || _similarityViewerIndex != index) return;
            SimilarityViewerImage.Source = bitmap;
        }
        catch (Exception)
        {
        }
    }

    private void CancelSimilarityViewerLoad()
    {
        var cts = _similarityViewerCts;
        _similarityViewerCts = null;
        cts?.Cancel();
    }

    private void MoveSimilarityViewer(int step)
    {
        if (!_similarityViewerOpen || _similarityEntries.Length == 0) return;
        int next = Math.Clamp(_similarityViewerIndex + step, 0, _similarityEntries.Length - 1);
        if (next != _similarityViewerIndex) _ = ShowSimilarityViewerEntryAsync(next);
    }

    private void ToggleSimilarityViewerMark()
    {
        if (!_similarityViewerOpen || _similarityViewerIndex < 0 || _similarityViewerIndex >= _similarityEntries.Length) return;
        SimilarityViewerMark.IsChecked = SimilarityViewerMark.IsChecked != true;
        SimilarityViewerMark_Click(SimilarityViewerMark, new RoutedEventArgs());
    }

    private void SimilarityViewerMark_Click(object sender, RoutedEventArgs e)
    {
        if (_similarityMarkSyncing || !_similarityViewerOpen || _similarityViewerIndex < 0 ||
            _similarityViewerIndex >= _similarityEntries.Length) return;
        string path = _similarityEntries[_similarityViewerIndex].Image.Path;
        bool marked = SimilarityViewerMark.IsChecked == true;
        if (marked) _similaritySelected.Add(path);
        else _similaritySelected.Remove(path);
        foreach (var check in _similarityCheckBoxes)
        {
            if (check.Tag is string tag && string.Equals(tag, path, StringComparison.OrdinalIgnoreCase))
                check.IsChecked = marked;
        }
        UpdateSimilarityControls();
    }

    private void SimilarityViewerClose_Click(object sender, RoutedEventArgs e) => StopSimilarityViewer();

    private void SimilarityViewerPrev_Click(object sender, RoutedEventArgs e) => MoveSimilarityViewer(-1);

    private void SimilarityViewerNext_Click(object sender, RoutedEventArgs e) => MoveSimilarityViewer(1);

    private void SimilarityViewerOverlay_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && IsDescendantOf(source, SimilarityViewerCard)) return;
        StopSimilarityViewer();
    }

    private void StopSimilarityViewer()
    {
        _similarityViewerOpen = false;
        _similarityViewerIndex = -1;
        CancelSimilarityViewerLoad();
        if (SimilarityViewerOverlay is not null) SimilarityViewerOverlay.Visibility = Visibility.Collapsed;
        if (SimilarityViewerImage is not null) SimilarityViewerImage.Source = null;
    }

    private void SimilarityDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_operationOpen || _similaritySelected.Count == 0) return;
        var paths = _similaritySelected.ToArray();
        _similarityDeletePaths = paths;
        _dialogKind = DialogKind.SimilarityDelete;
        _dialogSticker = null;
        DialogTitle.Text = "删除相似图片";
        DialogMessage.Text =
            $"确定从图库删除选中的 {paths.Length} 张图片吗？\n\n可从回收站恢复图片、分类、标签及收藏。";
        DialogConfirmButton.Content = "删除";
        ShowDialog();
    }

    private async Task DeleteSimilarityImagesAsync(string[] paths)
    {
        if (_operationOpen || paths.Length == 0) return;
        string? favoritesError = null;
        await RunRuntimeCommandAsync(
            "删除相似图片",
            "正在删除选中的相似图片…",
            new LibraryCommand("delete", Paths: paths),
            reloadLibrary: true,
            result => SummarizeSimilarityDelete(result, favoritesError),
            _ =>
            {
                bool changed = false;
                foreach (var path in paths)
                {
                    if (File.Exists(path)) continue;
                    changed |= _favorites.Remove(Path.GetFileName(path));
                }
                if (changed) favoritesError = SavePreferences();
                RefreshSimilarityGroupsAfterDelete();
            });
    }

    private void RefreshSimilarityGroupsAfterDelete()
    {
        _similarityGroups = _similarityGroups
            .Select(group => group.Where(image => File.Exists(image.Path)).ToArray())
            .Where(group => group.Length > 1)
            .ToArray();
        if (_managerSimilarityOpen) RebuildSimilarityResults();
    }

    private void UpdateSimilarityControls()
    {
        if (SimilarityScanButton is null) return;
        bool idle = !_operationOpen;
        SimilarityScanButton.IsEnabled = idle;
        SimilarityScopeBox.IsEnabled = idle;
        SimilarityKindBox.IsEnabled = idle;
        SimilarityThresholdSlider.IsEnabled = idle;
        SimilarityClearSelectionButton.IsEnabled = idle && _similaritySelected.Count > 0;
        SimilarityDeleteButton.IsEnabled = idle && _similaritySelected.Count > 0;
        SimilaritySelectionText.Text = _similaritySelected.Count > 0
            ? $"已选择 {_similaritySelected.Count} 张"
            : "未选择图片";
    }

    private static (string Title, string Message, string? Detail) SummarizeSimilarityScan(LibraryResult result)
    {
        var groups = result.SimilarityGroups ?? [];
        int total = groups.Sum(group => group.Length);
        var detail = new List<string>();
        if (result.Warnings is { Length: > 0 } warnings) detail.AddRange(warnings);
        string message = groups.Length > 0
            ? $"找到 {groups.Length} 组，共 {total} 张候选图片。"
            : "没有找到相似图片。";
        if (result.Failed > 0) message += $" {result.Failed} 张图片无法计算特征。";
        string title = "相似图片扫描完成";
        return (title, message, detail.Count == 0 ? null : string.Join("\n", detail));
    }

    private static (string Title, string Message, string? Detail) SummarizeSimilarityDelete(LibraryResult result,
        string? favoritesError)
    {
        var detail = new List<string>();
        if (result.Warnings is { Length: > 0 } warnings) detail.AddRange(warnings);
        if (!string.IsNullOrWhiteSpace(favoritesError))
            detail.Add("收藏设置保存失败：" + favoritesError);
        string title = "删除相似图片完成" + (result.Failed > 0 ? "（部分失败）" : "");
        string message = $"已删除 {result.Count} 张，失败 {result.Failed} 张。";
        return (title, message, detail.Count == 0 ? null : string.Join("\n", detail));
    }

    private void UpdateManagerLabels()
    {
        DpiButton.Content = DpiButtonLabel();
        RatioButton.Content = $"切换图文比例（当前：{SizeModeName}）";
        if (_hotkeyStates.TryGetValue(GlobalHotkeyKey, out var mainHotkey) && mainHotkey.Registered)
            HotkeyHint.Text = $"当前全局热键 {HotkeyChord.FormatDisplay(mainHotkey.Chord)}：隐藏后可随时唤回。";
        else if (_hotkeyStates.TryGetValue(GlobalHotkeyKey, out var failedMain) && failedMain.Chord.Length > 0)
            HotkeyHint.Text = $"{HotkeyLabel(GlobalHotkeyKey)} {HotkeyChord.FormatDisplay(failedMain.Chord)} 未生效：{failedMain.Error}。";
        else
            HotkeyHint.Text = "唤醒快捷键未设置：可在下方录入新的组合键。";
    }

    private const string StartupRunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupValueName = "SuzuEmojy.WinUI";

    private Dictionary<string, JsonElement> ReadConfigDocument()
    {
        try
        {
            string path = Path.Combine(_store.DataRoot, "config.json");
            if (!File.Exists(path)) return new Dictionary<string, JsonElement>();
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var result = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            if (document.RootElement.ValueKind == JsonValueKind.Object)
                foreach (var property in document.RootElement.EnumerateObject())
                    result[property.Name] = property.Value.Clone();
            return result;
        }
        catch (Exception)
        {
            return new Dictionary<string, JsonElement>();
        }
    }

    private static bool ConfigFlag(Dictionary<string, JsonElement> config, string key, bool fallback) =>
        config.TryGetValue(key, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : fallback;

    private static int ConfigNumber(Dictionary<string, JsonElement> config, string key, int fallback) =>
        config.TryGetValue(key, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number)
            ? number
            : fallback;

    private static string ConfigString(Dictionary<string, JsonElement> config, string key, string fallback) =>
        config.TryGetValue(key, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? fallback
            : fallback;

    private const string StartupApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    private static bool IsStartupEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(StartupRunKey, false);
            if (key?.GetValue(StartupValueName) is not string value || value.Length == 0) return false;
            using var approved = Registry.CurrentUser.OpenSubKey(StartupApprovedKey, false);
            if (approved?.GetValue(StartupValueName) is byte[] { Length: > 0 } bytes)
                return (bytes[0] & 0x01) == 0;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void SetStartupEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(StartupRunKey, true)
            ?? throw new InvalidOperationException("无法打开开机启动注册表项。");
        try
        {
            using var approved = Registry.CurrentUser.CreateSubKey(StartupApprovedKey, true);
            if (!enabled)
            {
                key.DeleteValue(StartupValueName, false);
                approved?.DeleteValue(StartupValueName, false);
                return;
            }
            string executable = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "SuzuEmojy.WinUI.exe");
            key.SetValue(StartupValueName, $"\"{executable}\" --autostart", RegistryValueKind.String);
            var state = new byte[12];
            state[0] = 0x02;
            approved?.SetValue(StartupValueName, state, RegistryValueKind.Binary);
        }
        catch
        {
            key.DeleteValue(StartupValueName, false);
            throw;
        }
    }

    private async Task SaveRuntimeSettingsAsync(Dictionary<string, object> changes)
    {
        try
        {
            var saved = await Runtime.SaveSettingsAsync(changes).ConfigureAwait(true);
            if (_snapshot!=null) _snapshot=_snapshot with { Settings=saved };
            ReadRuntimeOptions(saved);
            ApplyPinning();
            ApplyVisualOptions();
            BuildTabs();
            RebuildStickerGrid();
            if (IsManagerOpen) { RefreshManagerSidebar(); RefreshManagerGallery(resetScroll: false); }
            ShowToast("设置已保存");
        }
        catch (Exception error)
        {
            ReadRuntimeOptions(ReadConfigDocument());
            ApplyPinning();
            ApplyVisualOptions();
            LoadManagerSettings();
            ShowToast("保存设置失败：" + error.Message);
        }
    }

    private void ExtendedSettingCheck_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { Tag: string tag } check) return;
        bool value = check.IsChecked == true;
        if (tag == "always_on_top")
        {
            NativeMethods.SetWindowPos(_hwnd, new IntPtr(value ? -1 : -2), 0, 0, 0, 0,
                NativeMethods.SwpNoMove | NativeMethods.SwpNoSize | NativeMethods.SwpNoActivate);
            _ = SaveRuntimeSettingsAsync(new Dictionary<string, object> { ["always_on_top"] = value });
        }
        else if (tag is "use_system_font" or "disable_animations" or "show_sidebar_tooltip" or "convert_static_to_gif")
        {
            _ = SaveRuntimeSettingsAsync(new Dictionary<string, object> { [tag] = value });
        }
    }

    private void StartupCheck_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox check) return;
        bool enabled = check.IsChecked == true;
        try
        {
            SetStartupEnabled(enabled);
            ShowToast(enabled ? "已开启开机自启动" : "已关闭开机自启动");
        }
        catch (Exception error)
        {
            check.IsChecked = !enabled;
            ShowToast("设置开机自启动失败：" + error.Message);
        }
    }

    private async void SaveExtendedSettings_Click(object sender, RoutedEventArgs e)
    {
        static int ClampNumber(TextBox? box, int fallback, int low, int high)
        {
            if (box is null || !int.TryParse(box.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
                return fallback;
            return Math.Clamp(value, low, high);
        }
        int previewSize = ClampNumber(SettingsPreviewSizeBox, 320, 80, 800);
        int previewDelay = ClampNumber(SettingsPreviewDelayBox, 500, 0, 5000);
        int quickWidth = ClampNumber(SettingsQuickWidthBox, 360, 250, 800);
        int quickHeight = ClampNumber(SettingsQuickHeightBox, 480, 150, 1000);
        int recentLimit = ClampNumber(SettingsRecentLimitBox, 30, 1, LibrarySnapshot.MaxRecentLimit);
        int thumbnailSize = ClampNumber(SettingsThumbnailSizeBox, 120, 40, 300);
        SettingsPreviewSizeBox.Text = previewSize.ToString(CultureInfo.InvariantCulture);
        SettingsPreviewDelayBox.Text = previewDelay.ToString(CultureInfo.InvariantCulture);
        SettingsQuickWidthBox.Text = quickWidth.ToString(CultureInfo.InvariantCulture);
        SettingsQuickHeightBox.Text = quickHeight.ToString(CultureInfo.InvariantCulture);
        SettingsRecentLimitBox.Text = recentLimit.ToString(CultureInfo.InvariantCulture);
        SettingsThumbnailSizeBox.Text = thumbnailSize.ToString(CultureInfo.InvariantCulture);
        string language = (SettingsLanguageBox.SelectedItem as QqChoice)?.Key ?? "zh";
        string appearance = SettingsAppearanceBox.SelectedIndex switch
        {
            1 => "light",
            2 => "dark",
            _ => "system",
        };
        await SaveRuntimeSettingsAsync(new Dictionary<string, object>
        {
            ["language"] = language,
            ["appearance_mode"] = appearance,
            ["preview_size"] = previewSize,
            ["preview_delay"] = previewDelay,
            ["quick_panel_width"] = quickWidth,
            ["quick_panel_height"] = quickHeight,
            ["recent_limit"] = recentLimit,
            ["thumbnail_size"] = thumbnailSize,
        });
        RegisterConfiguredHotkeys();
        UpdateManagerLabels();
    }

    private async void Maintenance_Click(object sender, RoutedEventArgs e)
    {
        if (_operationOpen) return;
        await RunRuntimeCommandAsync(
            "旧图库维护",
            "正在备份旧数据、迁移到 SQLite 并补全索引…",
            new LibraryCommand("maintain_library"),
            reloadLibrary: true,
            SummarizeMaintenance);
    }

    private async void WarmIndexes_Click(object sender, RoutedEventArgs e)
    {
        if (_operationOpen) return;
        await RunRuntimeCommandAsync("预热索引", "正在预热图库索引…", new LibraryCommand("warm_indexes"),
            reloadLibrary: false, SummarizeWarmIndexes);
    }

    private async void WarmImportIndexes_Click(object sender, RoutedEventArgs e)
    {
        if (_operationOpen) return;
        await RunRuntimeCommandAsync("预热导入索引", "正在预热导入索引…", new LibraryCommand("warm_import_indexes"),
            reloadLibrary: false, SummarizeWarmIndexes);
    }

    private static (string Title, string Message, string? Detail) SummarizeWarmIndexes(LibraryResult result)
    {
        if (result.Error is { } error) return ("索引预热失败", error, null);
        return ("索引预热完成", $"已处理 {result.Count} 项，失败 {result.Failed} 项。", null);
    }

    private static (string Title, string Message, string? Detail) SummarizeMaintenance(LibraryResult result)
    {
        if (result.Error is { } error) return ("旧图库维护失败", error, null);
        var detail = result.Warnings is { Length: > 0 } warnings ? string.Join("\n", warnings) : null;
        string title = "旧图库维护完成" + (result.Failed > 0 ? "（部分失败）" : "");
        return (title, $"已处理 {result.Count} 项，失败 {result.Failed} 项。", detail);
    }

    private void OpenAbout_Click(object sender, RoutedEventArgs e) => OpenAboutPage();

    private void LoadManagerSettings()
    {
        CancelHotkeyRecording();
        _settingsInitializing = true;
        try
        {
            HideMouseLeaveCheck.IsChecked = _preferences.HideOnMouseLeave;
            HideFocusLostCheck.IsChecked = _preferences.HideOnFocusLost;
            HideDoubleClickBlankCheck.IsChecked = _preferences.HideOnDoubleClickBlank;
            HideDoubleClickPlaceholderCheck.IsChecked = _preferences.HideOnDoubleClickPlaceholder;
            HideAfterInsertCheck.IsChecked = _preferences.HideAfterInsert;
            RoundCornersCheck.IsChecked = _preferences.RoundCorners;
            var config = ReadConfigDocument();
            AlwaysOnTopCheck.IsChecked = ConfigFlag(config, "always_on_top", true);
            StartupCheck.IsChecked = IsStartupEnabled();
            var languages = UiLanguage.Options.Select(option => new QqChoice(option.Key, option.Label)).ToArray();
            SettingsLanguageBox.ItemsSource = languages;
            string language = UiLanguage.Normalize(ConfigString(config, "language", "zh"));
            SettingsLanguageBox.SelectedItem = languages.FirstOrDefault(item => item.Key == language) ?? languages.FirstOrDefault();
            string appearance = ConfigString(config, "appearance_mode", "system");
            SettingsAppearanceBox.ItemsSource = new[] { "跟随系统", "浅色模式", "深色模式" };
            SettingsAppearanceBox.SelectedIndex = appearance is "light" ? 1 : appearance is "dark" ? 2 : 0;
            SettingsPreviewSizeBox.Text = ConfigNumber(config, "preview_size", 320).ToString(CultureInfo.InvariantCulture);
            SettingsPreviewDelayBox.Text = ConfigNumber(config, "preview_delay", 500).ToString(CultureInfo.InvariantCulture);
            SettingsQuickWidthBox.Text = ConfigNumber(config, "quick_panel_width", 360).ToString(CultureInfo.InvariantCulture);
            SettingsQuickHeightBox.Text = ConfigNumber(config, "quick_panel_height", 480).ToString(CultureInfo.InvariantCulture);
            SettingsRecentLimitBox.Text = ConfigNumber(config, "recent_limit", 30).ToString(CultureInfo.InvariantCulture);
            SettingsThumbnailSizeBox.Text = ConfigNumber(config, "thumbnail_size", 120).ToString(CultureInfo.InvariantCulture);
            UseSystemFontCheck.IsChecked = ConfigFlag(config, "use_system_font", false);
            DisableAnimationsCheck.IsChecked = ConfigFlag(config, "disable_animations", false);
            ShowSidebarTooltipCheck.IsChecked = ConfigFlag(config, "show_sidebar_tooltip", true);
            ConvertStaticGifCheck.IsChecked = ConfigFlag(config, "convert_static_to_gif", true);
        }
        finally
        {
            _settingsInitializing = false;
        }
        RefreshHotkeyRecorderUi();
        UpdateManagerLabels();
    }

    private void SettingCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (_settingsInitializing || sender is not CheckBox check || check.Tag is not string tag) return;
        bool value = check.IsChecked == true;
        switch (tag)
        {
            case "mouse_leave":
                _preferences = _preferences with { HideOnMouseLeave = value };
                _pointerWasInside = false;
                if (value) _mouseLeaveTimer.Start();
                else _mouseLeaveTimer.Stop();
                break;
            case "focus_lost":
                _preferences = _preferences with { HideOnFocusLost = value };
                break;
            case "double_click_blank":
                _preferences = _preferences with { HideOnDoubleClickBlank = value };
                break;
            case "double_click_placeholder":
                _preferences = _preferences with { HideOnDoubleClickPlaceholder = value };
                break;
            case "after_insert":
                _preferences = _preferences with { HideAfterInsert = value };
                break;
            case "round_corners":
                _preferences = _preferences with { RoundCorners = value };
                NativeMethods.ApplyWindowCorners(_hwnd, value);
                break;
        }
        string? saveError = SavePreferences();
        if (saveError is not null) ShowToast("设置已应用，但保存失败：" + saveError);
    }

    private void ManagerSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_managerSearchComposing) return;
        _managerSearch = ManagerSearchBox.Text.Trim();
        if (_managerSettingsOpen)
        {
            _managerSettingsOpen = false;
            UpdateManagerPageVisibility();
            UpdateManagerToolbar();
        }
        if (_managerSearchTimer is null)
        {
            _managerSearchTimer = DispatcherQueue.CreateTimer();
            _managerSearchTimer.Interval = TimeSpan.FromMilliseconds(300);
            _managerSearchTimer.IsRepeating = false;
            _managerSearchTimer.Tick += (_, _) => RefreshManagerGallery(resetScroll: true);
        }
        _managerSearchTimer.Stop();
        _managerSearchTimer.Start();
    }

    private void ManagerSearchBox_TextCompositionStarted(TextBox sender, TextCompositionStartedEventArgs args) =>
        _managerSearchComposing = true;

    private void ManagerSearchBox_TextCompositionEnded(TextBox sender, TextCompositionEndedEventArgs args)
    {
        _managerSearchComposing=false;
        _managerSearch=sender.Text.Trim();
        RefreshManagerGallery(true);
    }

    private void ManagerView_Click(object sender, RoutedEventArgs e)
    {
        _managerGridView = !_managerGridView;
        _managerSettingsOpen = false;
        UpdateManagerPageVisibility();
        UpdateManagerToolbar();
        RefreshManagerGallery(resetScroll: true);
        InstallManageMenu();
    }

    private void ManagerFilter_Click(object sender, RoutedEventArgs e)
    {
        var menu = CreateMenu();
        foreach (ManagerFilter option in Enum.GetValues<ManagerFilter>())
        {
            var captured = option;
            var item = new ToggleMenuFlyoutItem
            {
                Text = FilterLabel(option),
                IsChecked = _managerFilter == option,
                FontSize = 19,
                FontFamily = _fontFamily,
                Foreground = (Brush)Root.Resources["BodyInkBrush"],
            };
            item.Click += (_, _) =>
            {
                _managerFilter = captured;
                _managerSettingsOpen = false;
                UpdateManagerPageVisibility();
                UpdateManagerToolbar();
                RefreshManagerGallery(resetScroll: true);
            };
            menu.Items.Add(item);
        }
        menu.ShowAt(ManagerFilterButton);
    }

    private void ManagerSearch_Click(object sender, RoutedEventArgs e)
    {
        _managerSettingsOpen = false;
        UpdateManagerPageVisibility();
        UpdateManagerToolbar();
        ManagerSearchBox.Focus(FocusState.Programmatic);
        ManagerSearchBox.SelectAll();
    }

    private void ManagerImport_Click(object sender, RoutedEventArgs e)
    {
        BuildImportMenu().ShowAt(ManagerImportButton);
    }

    private void ManagerSettings_Click(object sender, RoutedEventArgs e)
    {
        CancelHotkeyRecording();
        if (!_managerSettingsOpen)
        {
            ExitManagerMultiSelect();
            if (_managerCategorySelect) ExitCategoryMultiSelect();
        }
        _managerSettingsOpen = !_managerSettingsOpen;
        UpdateManagerPageVisibility();
        UpdateManagerToolbar();
        if (_managerSettingsOpen)
        {
            LoadManagerSettings();
            DispatcherQueue.TryEnqueue(() => BackToGalleryButton.Focus(FocusState.Programmatic));
        }
        else
        {
            DispatcherQueue.TryEnqueue(() => ManagerSearchBox.Focus(FocusState.Programmatic));
        }
    }

    private void ManagerBackToGallery_Click(object sender, RoutedEventArgs e)
    {
        CancelHotkeyRecording();
        _managerSettingsOpen = false;
        UpdateManagerPageVisibility();
        UpdateManagerToolbar();
        DispatcherQueue.TryEnqueue(() => ManagerSearchBox.Focus(FocusState.Programmatic));
    }

    private void ManagerMenu_Click(object sender, RoutedEventArgs e)
    {
        BuildPrimaryMenu().ShowAt(ManagerMenuButton);
    }

    private static string FilterLabel(ManagerFilter filter) => filter switch
    {
        ManagerFilter.Uncategorized => "仅未分类",
        ManagerFilter.Tagged => "仅有标签",
        ManagerFilter.Untagged => "仅无标签",
        ManagerFilter.Animated => "仅动图",
        ManagerFilter.Still => "仅静态图",
        _ => "全部表情",
    };

    private MenuFlyout BuildImportMenu()
    {
        var menu = CreateMenu();
        menu.Items.Add(CreateMenuItem("从剪贴板添加图片", () => _ = TryImportClipboardAsync(explicitRequest: true)));
        menu.Items.Add(CreateMenuItem("导入本地图片…", () => _ = ImportLocalImagesAsync(folder: false)));
        menu.Items.Add(CreateMenuItem("导入文件夹（自动扫描并分类）…", () => _ = ImportLocalImagesAsync(folder: true)));
        menu.Items.Add(CreateMenuItem("导入资源包（.zip）…", () => _ = ImportResourcePackageAsync()));
        menu.Items.Add(CreateMenuItem("导入导出页…", OpenExchangePage));
        menu.Items.Add(CreateMenuItem("扫描 QQ 聊天表情…", OpenQqPage));
        return menu;
    }

    private MenuFlyout BuildPrimaryMenu()
    {
        var menu = CreateMenu();
        menu.Items.Add(CreateMenuItem("打开表情库", OpenManager));
        menu.Items.Add(CreateMenuItem("全部表情", () => OpenManagerScope(ManagerAllScope)));
        menu.Items.Add(CreateMenuItem("收藏", () => OpenManagerScope(ManagerFavoritesScope)));
        if (_snapshot is not null)
        {
            foreach (var category in _snapshot.Categories)
            {
                string name = category.Name;
                if (!_tabNames.Contains(name, StringComparer.Ordinal)) continue;
                menu.Items.Add(CreateMenuItem(name, () => OpenManagerScope(name)));
            }
        }
        menu.Items.Add(CreateMenuItem("新建分类夹…", OpenCategoryDialog));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(CreateMenuItem(_managerGridView ? "切换视图：网格 → 列表" : "切换视图：列表 → 网格",
            OpenManagerToggleView));
        var filters = new MenuFlyoutSubItem
        {
            Text = "筛选",
            FontSize = 19,
            FontFamily = _fontFamily,
            Foreground = (Brush)Root.Resources["BodyInkBrush"],
        };
        foreach (ManagerFilter option in Enum.GetValues<ManagerFilter>())
        {
            var captured = option;
            filters.Items.Add(CreateMenuItem((_managerFilter == option ? "✓ " : "") + FilterLabel(option),
                () => OpenManagerFilter(captured)));
        }
        menu.Items.Add(filters);
        menu.Items.Add(CreateMenuItem("搜索（聚焦搜索框）", OpenManagerSearch));
        menu.Items.Add(CreateMenuItem("从剪贴板添加图片", () => _ = TryImportClipboardAsync(explicitRequest: true)));
        menu.Items.Add(CreateMenuItem("导入本地图片…", () => _ = ImportLocalImagesAsync(folder: false)));
        menu.Items.Add(CreateMenuItem("导入文件夹（自动扫描并分类）…", () => _ = ImportLocalImagesAsync(folder: true)));
        var packages = new MenuFlyoutSubItem
        {
            Text = "资源包（.zip）",
            FontSize = 19,
            FontFamily = _fontFamily,
            Foreground = (Brush)Root.Resources["BodyInkBrush"],
        };
        packages.Items.Add(CreateMenuItem("导入资源包…", () => _ = ImportResourcePackageAsync()));
        packages.Items.Add(CreateMenuItem("导出全部资源包…", () => _ = ExportResourcePackageAsync(null)));
        if (IsManagerOpen && ManagerInCategoryScope &&
            _tabNames.Contains(_managerScope, StringComparer.Ordinal))
        {
            string category = _managerScope;
            packages.Items.Add(CreateMenuItem($"导出当前分类夹“{category}”…", () => _ = ExportResourcePackageAsync(category)));
        }
        packages.Items.Add(CreateMenuItem("切分资源包…", () => _ = SplitResourcePackageAsync()));
        menu.Items.Add(packages);
        menu.Items.Add(CreateMenuItem("导入导出页…", OpenExchangePage));
        menu.Items.Add(CreateMenuItem("局域网同步…", OpenLanSync));
        menu.Items.Add(CreateMenuItem("下载 TG 贴纸…", OpenTelegramPage));
        menu.Items.Add(CreateMenuItem("扫描微信聊天表情…", OpenWechatPage));
        menu.Items.Add(CreateMenuItem("扫描 QQ 聊天表情…", OpenQqPage));
        menu.Items.Add(CreateMenuItem("用剪贴板图片搜索…", () => _ = SearchByImageAsync(null)));
        menu.Items.Add(CreateMenuItem("相似图片去重…", OpenSimilarityPage));
        menu.Items.Add(CreateMenuItem("回收站与撤销…", () => _ = OpenRecoveryAsync()));
        menu.Items.Add(CreateMenuItem("本地 AI 标签…", () => _ = SuggestLocalTagsAsync()));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(CreateMenuItem("编辑选中表情的标签…", EditSelectedStickerTags));
        menu.Items.Add(CreateMenuItem(RatioMenuLabel(), () => ChangeSizeMode(NextSizeMode(_sizeMode))));
        menu.Items.Add(CreateMenuItem("设置（隐藏 / 面板 DPI / 圆角）", OpenManagerSettings));
        menu.Items.Add(CreateMenuItem("关于 SuzuEmojy…", OpenAboutPage));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(CreateMenuItem("退出 SuzuEmojy", Close));
        return menu;
    }

    private void InstallManageMenu()
    {
        ManageButton.ContextFlyout = BuildPrimaryMenu();
    }

    private void EditSelectedStickerTags()
    {
        var sticker = ManagerSelectedSticker ?? CurrentSticker;
        if (sticker is null)
        {
            ShowToast("先选中一张表情，再编辑标签。");
            return;
        }
        OpenTagDialog(sticker);
    }

    private void ToggleFavorite(Sticker item)
    {
        bool added = !_favorites.Contains(item.Name);
        if (added) _favorites.Add(item.Name);
        else _favorites.Remove(item.Name);
        string? saveError = SavePreferences();
        if (IsManagerOpen)
        {
            RefreshManagerSidebar();
            if (_managerScope == ManagerFavoritesScope) RefreshManagerGallery(resetScroll: false);
        }
        ShowToast(saveError is null
            ? (added ? "已加入收藏" : "已取消收藏")
            : "收藏已更新，但保存失败：" + saveError);
    }

    private MenuFlyout BuildManagerItemMenu(Sticker item, int index)
    {
        var menu = CreateMenu();
        menu.Items.Add(CreateMenuItem("发送 / 复制", () => _ = InsertStickerAsync(item)));
        menu.Items.Add(CreateMenuItem("添加 / 编辑标签…", () => OpenTagDialog(item)));
        menu.Items.Add(CreateMenuItem("查找相似版本…", () => _ = SearchByImageAsync(item)));
        menu.Items.Add(CreateMenuItem("识别图中文字…", () => _ = RecognizeTextAsync(item)));
        menu.Items.Add(CreateMenuItem("批量选择…", () => EnterManagerMultiSelect(index)));
        menu.Items.Add(CreateMenuItem("移到最前", () => _ = MoveManagerPathsToEdgeAsync([item.Path], front: true)));
        menu.Items.Add(CreateMenuItem("移到最后", () => _ = MoveManagerPathsToEdgeAsync([item.Path], front: false)));
        menu.Items.Add(CreateMenuItem(_favorites.Contains(item.Name) ? "取消收藏" : "加入收藏", () => ToggleFavorite(item)));
        menu.Items.Add(new MenuFlyoutSeparator());

        MenuFlyoutSubItem Submenu(string text) => new()
        {
            Text = text,
            FontSize = 19,
            FontFamily = _fontFamily,
            Foreground = (Brush)Root.Resources["BodyInkBrush"],
        };
        MenuFlyoutItem Note(string text) => new()
        {
            Text = text,
            IsEnabled = false,
            FontSize = 19,
            FontFamily = _fontFamily,
            Foreground = (Brush)Root.Resources["BodyInkBrush"],
        };

        var categories = _snapshot?.Categories.Select(category => category.Name).ToArray() ?? [];
        string? source = ManagerInCategoryScope ? _managerScope : null;
        var available = categories
            .Where(name => source is null || !string.Equals(name, source, StringComparison.Ordinal))
            .ToList();
        var join = Submenu("添加到分类夹");
        if (available.Count == 0)
        {
            join.Items.Add(Note("（没有可加入的分类夹）"));
        }
        else
        {
            foreach (var name in available)
            {
                string captured = name;
                join.Items.Add(CreateMenuItem(name, () => _ = AddToCategoryAsync(item, captured)));
            }
        }
        join.IsEnabled = available.Count > 0;
        menu.Items.Add(join);

        if (source is not null)
        {
            string sourceName = source;
            var destinations = categories
                .Where(name => !string.Equals(name, sourceName, StringComparison.Ordinal))
                .ToList();
            var move = Submenu("移动到分类夹");
            if (destinations.Count == 0)
            {
                move.Items.Add(Note("（没有可移动到的分类夹）"));
            }
            else
            {
                foreach (var name in destinations)
                {
                    string captured = name;
                    move.Items.Add(CreateMenuItem(name, () => _ = MoveToCategoryAsync(item, sourceName, captured)));
                }
            }
            move.IsEnabled = destinations.Count > 0;
            menu.Items.Add(move);
            menu.Items.Add(CreateMenuItem($"设为 '{sourceName}' 的分类夹图标",
                () => _ = SetCategoryIconFromStickerAsync(item, sourceName)));
            menu.Items.Add(CreateMenuItem($"从分类夹 '{sourceName}' 移出",
                () => _ = RemoveFromCategoryAsync(item, sourceName)));
        }
        menu.Items.Add(CreateMenuItem("复制文件路径", () => CopyFilePath(item)));
        menu.Items.Add(CreateMenuItem("在资源管理器中显示", () => RevealInExplorer(item)));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(CreateMenuItem("导出…", () => _ = ExportManagerFilesAsync([item.Path])));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(CreateDeleteMenuItem(item));
        return menu;
    }

    private async Task MoveToCategoryAsync(Sticker item, string source, string destination)
    {
        try
        {
            await RunLibraryEditAsync(new LibraryCommand("move", Paths: new[] { item.Path }, Category: source,
                Value: destination)).ConfigureAwait(true);
            await ReloadLibraryAsync(initial: false, selectPath: item.Name, preferredTab: null, resetScroll: false)
                .ConfigureAwait(true);
            ShowToast($"已移动到“{destination}”");
        }
        catch (Exception error)
        {
            ShowToast("移动分类失败：" + error.Message);
        }
    }

    private async Task SetCategoryIconFromStickerAsync(Sticker item, string category)
    {
        try
        {
            await RunLibraryEditAsync(new LibraryCommand("category_icon", Paths: new[] { item.Path },
                Category: category)).ConfigureAwait(true);
            await ReloadLibraryAsync(initial: false, selectPath: item.Name, preferredTab: null, resetScroll: false)
                .ConfigureAwait(true);
            ShowToast($"已设为“{category}”的分类夹图标");
        }
        catch (Exception error)
        {
            ShowToast("设置分类夹图标失败：" + error.Message);
        }
    }

    private MenuFlyoutItem CreateDeleteMenuItem(Sticker item)
    {
        var delete = CreateMenuItem("移至回收站", () => OpenDeleteDialog(item));
        delete.Foreground = (Brush)Root.Resources["DangerInkBrush"];
        return delete;
    }

    private async Task ImportLocalImagesAsync(bool folder)
    {
        if (_systemDialogOpen || _operationOpen) return;
        _focusHideTimer.Stop();
        _systemDialogOpen = true;
        var paths = new List<string>();
        bool picked;
        try
        {
            if (folder)
            {
                var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
                picker.FileTypeFilter.Add("*");
                InitializeWithWindow.Initialize(picker, _hwnd);
                var pickedFolder = await picker.PickSingleFolderAsync();
                picked = pickedFolder is not null;
                if (pickedFolder is not null) paths.Add(pickedFolder.Path);
            }
            else
            {
                var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
                foreach (var extension in ImportableExtensions) picker.FileTypeFilter.Add(extension);
                InitializeWithWindow.Initialize(picker, _hwnd);
                var files = await picker.PickMultipleFilesAsync();
                picked = files is { Count: > 0 };
                if (files is not null)
                    foreach (var file in files)
                        if (!string.IsNullOrEmpty(file.Path)) paths.Add(file.Path);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            ShowToast("选择文件失败：" + error.Message);
            return;
        }
        finally
        {
            _systemDialogOpen = false;
            _pointerWasInside = false;
        }
        if (!picked || paths.Count == 0)
        {
            ShowToast("没有可导入的文件。");
            return;
        }
        if (!_closed)
        {
            Activate();
            NativeMethods.SetForegroundWindow(_hwnd);
        }
        string? targetCategory = folder
            ? null
            : IsManagerOpen && ManagerInCategoryScope
                ? _managerScope
                : null;
        await RunRuntimeCommandAsync(
            folder ? "导入文件夹" : "导入图片",
            folder ? "正在扫描目录并导入…" : "正在导入图片…",
            new LibraryCommand("import", Paths: paths.ToArray(), Category: targetCategory),
            reloadLibrary: true,
            SummarizeImportResult);
    }

    private async Task ImportResourcePackageAsync()
    {
        if (_systemDialogOpen || _operationOpen) return;
        _focusHideTimer.Stop();
        _systemDialogOpen = true;
        string? path = null;
        try
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            picker.FileTypeFilter.Add(".zip");
            InitializeWithWindow.Initialize(picker, _hwnd);
            var file = await picker.PickSingleFileAsync();
            path = file?.Path;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            ShowToast("选择资源包失败：" + error.Message);
            return;
        }
        finally
        {
            _systemDialogOpen = false;
            _pointerWasInside = false;
        }
        if (string.IsNullOrWhiteSpace(path))
        {
            ShowToast("没有选择资源包。");
            return;
        }
        if (!_closed)
        {
            Activate();
            NativeMethods.SetForegroundWindow(_hwnd);
        }
        await RunRuntimeCommandAsync(
            "导入资源包",
            "正在读取并校验资源包…",
            new LibraryCommand("import_zip", Value: path),
            reloadLibrary: true,
            SummarizeResourceImport);
    }

    private Task ExportResourcePackageAsync(string? category) =>
        ExportResourcePackageCategoriesAsync(
            category is null ? null : new[] { category },
            category is null ? "SuzuEmojy-资源包" : "SuzuEmojy-" + category);

    private Task ExportResourcePackageSelectionAsync(string[] categories) =>
        ExportResourcePackageCategoriesAsync(categories, "SuzuEmojy-资源包");

    private async Task ExportResourcePackageCategoriesAsync(string[]? categories, string suggestedName)
    {
        if (_systemDialogOpen || _operationOpen) return;
        _focusHideTimer.Stop();
        _systemDialogOpen = true;
        string? path = null;
        try
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = SafeFileStem(suggestedName),
            };
            picker.FileTypeChoices.Add("ZIP 资源包", new List<string> { ".zip" });
            InitializeWithWindow.Initialize(picker, _hwnd);
            var file = await picker.PickSaveFileAsync();
            path = file?.Path;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            ShowToast("选择保存位置失败：" + error.Message);
            return;
        }
        finally
        {
            _systemDialogOpen = false;
            _pointerWasInside = false;
        }
        if (string.IsNullOrWhiteSpace(path))
        {
            ShowToast("没有选择保存位置。");
            return;
        }
        if (!_closed)
        {
            Activate();
            NativeMethods.SetForegroundWindow(_hwnd);
        }
        await RunRuntimeCommandAsync(
            "导出资源包",
            "正在准备导出…",
            new LibraryCommand("export_zip", Value: path, Categories: categories),
            reloadLibrary: false,
            SummarizeExportResult);
    }

    private async Task ExportResourcePackagesSeparatelyAsync(string[] categories)
    {
        if (_systemDialogOpen || _operationOpen) return;
        _focusHideTimer.Stop();
        _systemDialogOpen = true;
        string? folder = null;
        try
        {
            var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker, _hwnd);
            var picked = await picker.PickSingleFolderAsync();
            folder = picked?.Path;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            ShowToast("选择保存位置失败：" + error.Message);
            return;
        }
        finally
        {
            _systemDialogOpen = false;
            _pointerWasInside = false;
        }
        if (string.IsNullOrWhiteSpace(folder))
        {
            ShowToast("没有选择保存位置。");
            return;
        }
        if (!_closed)
        {
            Activate();
            NativeMethods.SetForegroundWindow(_hwnd);
        }
        await RunRuntimeCommandAsync(
            "按分类夹分别导出",
            "正在分别导出资源包…",
            new LibraryCommand("export_category_zips", Destination: folder, Categories: categories),
            reloadLibrary: false,
            SummarizeSeparateExportResult);
    }

    private async Task SplitResourcePackageAsync()
    {
        if (_systemDialogOpen || _operationOpen) return;
        _focusHideTimer.Stop();
        _systemDialogOpen = true;
        string? source = null;
        string? destination = null;
        try
        {
            var open = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            open.FileTypeFilter.Add(".zip");
            InitializeWithWindow.Initialize(open, _hwnd);
            var file = await open.PickSingleFileAsync();
            source = file?.Path;
            if (string.IsNullOrWhiteSpace(source)) return;

            var folder = new FolderPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            folder.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(folder, _hwnd);
            var picked = await folder.PickSingleFolderAsync();
            destination = picked?.Path;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            ShowToast("选择资源包或保存位置失败：" + error.Message);
            return;
        }
        finally
        {
            _systemDialogOpen = false;
            _pointerWasInside = false;
        }
        if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(destination))
        {
            ShowToast("需要同时选择资源包和分卷保存目录。");
            return;
        }
        if (!_closed)
        {
            Activate();
            NativeMethods.SetForegroundWindow(_hwnd);
        }
        await RunRuntimeCommandAsync(
            "切分资源包",
            "正在校验并切分资源包…",
            new LibraryCommand("split_zip", Value: source, Destination: destination),
            reloadLibrary: false,
            SummarizeSplitResult);
    }

    private static string SafeFileStem(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(value
            .Where(ch => !char.IsControl(ch) && Array.IndexOf(invalid, ch) < 0)
            .ToArray()).Trim();
        if (cleaned.Length == 0) return "资源包";
        return cleaned.Length > 60 ? cleaned[..60] : cleaned;
    }

    private static (string Title, string Message, string? Detail) SummarizeImportResult(LibraryResult result)
    {
        var detail = new List<string>();
        string title;
        string message;
        if (result.FolderStats is { } stats)
        {
            title = "目录导入完成";
            message = $"目录：{stats.FolderName}\n成功导入 {result.Count} 张，跳过重复 {result.Skipped} 张，失败 {result.Failed} 张。";
            detail.Add($"扫描文件总数：{stats.TotalFiles}");
            detail.Add($"其中图片文件：{stats.ImageCount}");
            detail.Add($"忽略非图片文件：{stats.NonImages}");
            detail.Add($"扫描子目录：{stats.Subdirs}");
            if (stats.Issues is { Length: > 0 } issues)
                detail.AddRange(issues);
            if (stats.IssueCount > (stats.Issues?.Length ?? 0))
                detail.Add($"另有 {stats.IssueCount - (stats.Issues?.Length ?? 0)} 条问题");
        }
        else
        {
            title = "导入完成";
            message = $"成功导入 {result.Count} 张，跳过重复 {result.Skipped} 张，失败 {result.Failed} 张。";
        }
        if (result.Failed > 0) title += "（部分失败）";
        if (result.Cancelled > 0) detail.Add("操作被取消；已经完成的导入会保留。");
        if (result.Warnings is { Length: > 0 } warnings) detail.AddRange(warnings);
        return (title, message, detail.Count == 0 ? null : string.Join("\n", detail));
    }

    private static (string Title, string Message, string? Detail) SummarizeResourceImport(LibraryResult result)
    {
        var detail = new List<string>();
        if (result.Cancelled > 0) detail.Add("操作被取消；已经完成的导入会保留。");
        if (result.Warnings is { Length: > 0 } warnings) detail.AddRange(warnings);
        string title = "导入资源包完成" + (result.Failed > 0 ? "（部分失败）" : "");
        string message = $"成功导入 {result.Count} 张，跳过重复 {result.Skipped} 张，失败 {result.Failed} 张。";
        return (title, message, detail.Count == 0 ? null : string.Join("\n", detail));
    }

    private static (string Title, string Message, string? Detail) SummarizeExportResult(LibraryResult result)
    {
        var detail = new List<string>();
        if (!string.IsNullOrWhiteSpace(result.Destination)) detail.Add("资源包：" + result.Destination);
        if (result.Warnings is { Length: > 0 } warnings) detail.AddRange(warnings);
        string title = "导出完成" + (result.Failed > 0 ? "（部分失败）" : "");
        string message = $"已导出 {result.Count} 张表情，跳过 {result.Skipped} 张，失败 {result.Failed} 张。";
        return (title, message, detail.Count == 0 ? null : string.Join("\n", detail));
    }

    private static (string Title, string Message, string? Detail) SummarizeSeparateExportResult(LibraryResult result)
    {
        var detail = new List<string>();
        if (!string.IsNullOrWhiteSpace(result.Destination)) detail.Add("保存位置：" + result.Destination);
        if (result.Warnings is { Length: > 0 } warnings) detail.AddRange(warnings);
        string title = "导出完成" + (result.Failed > 0 ? "（部分失败）" : "");
        string message = $"已导出 {result.Count} 个分类夹资源包，跳过 {result.Skipped} 张。";
        return (title, message, detail.Count == 0 ? null : string.Join("\n", detail));
    }

    private static (string Title, string Message, string? Detail) SummarizeSplitResult(LibraryResult result)
    {
        var detail = new List<string>();
        if (!string.IsNullOrWhiteSpace(result.Destination)) detail.Add("保存位置：" + result.Destination);
        if (result.Warnings is { Length: > 0 } warnings) detail.AddRange(warnings);
        string title = "分卷完成" + (result.Failed > 0 ? "（部分失败）" : "");
        string message = $"已生成 {result.Count} 个分卷资源包，每卷不超过 100 MB。";
        return (title, message, detail.Count == 0 ? null : string.Join("\n", detail));
    }

    // ---------------------------------------------------------------- drag & drop

    private void OnManagerCardDragStarting(Sticker item, DragStartingEventArgs args)
    {
        if (_operationOpen || _managerMultiSelect || _managerCategorySelect || _managerSettingsOpen ||
            _managerQqOpen || _managerSimilarityOpen || _managerExchangeOpen || _managerTelegramOpen || _managerWechatOpen || _managerAboutOpen || !IsManagerOpen)
        {
            args.Cancel = true;
            return;
        }
        _dragGalleryPath = item.Path;
        args.AllowedOperations = DataPackageOperation.Copy;
        args.Data.RequestedOperation = DataPackageOperation.Copy;
        args.Data.Properties[GalleryDragKey] = item.Path;
        var deferral = args.GetDeferral();
        _ = PopulateDragFileAsync(args.Data, item.Path, deferral);
    }

    private async Task PopulateDragFileAsync(DataPackage data, string path, DragOperationDeferral deferral)
    {
        try
        {
            StorageFile? file = null;
            try
            {
                file = await StorageFile.GetFileFromPathAsync(path);
            }
            catch (Exception error) when (error is UnauthorizedAccessException or COMException)
            {
                // StorageFile path access is limited to app-accessible folders; stage a copy under LocalAppData.
                var cacheDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SuzuEmojy", "drop-cache", Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(cacheDir);
                _dragOutCacheDir = cacheDir;
                var cachePath = Path.Combine(cacheDir, Path.GetFileName(path));
                File.Copy(path, cachePath, true);
                file = await StorageFile.GetFileFromPathAsync(cachePath);
            }
            data.SetStorageItems(new[] { file });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or COMException
            or ArgumentException or InvalidOperationException)
        {
        }
        finally
        {
            deferral.Complete();
        }
    }

    private void OnCategoryDragStarting(string category, DragStartingEventArgs args)
    {
        if (_operationOpen || _managerCategorySelect || _managerSettingsOpen || _managerQqOpen ||
            _managerSimilarityOpen || _managerExchangeOpen || !IsManagerOpen)
        {
            args.Cancel = true;
            return;
        }
        _dragCategoryName = category;
        args.AllowedOperations = DataPackageOperation.Move;
        args.Data.RequestedOperation = DataPackageOperation.Move;
        args.Data.Properties[CategoryDragKey] = category;
    }

    private void EndGalleryDrag()
    {
        var cacheDir = _dragOutCacheDir;
        _dragOutCacheDir = null;
        if (cacheDir is not null)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(15000);
                    if (Directory.Exists(cacheDir)) Directory.Delete(cacheDir, true);
                }
                catch
                {
                }
            });
        }
        _dragGalleryPath = null;
        _galleryDragPointerInside = false;
        _galleryDragScrollTimer.Stop();
        HideGalleryInsertion();
    }

    private void EndCategoryDrag()
    {
        _dragCategoryName = null;
        _sidebarDragOrderName = null;
        _sidebarDragTargetIndex = -1;
        ClearSidebarDropHover();
    }

    private static bool TryGetInternalPath(DataPackageView view, out string path)
    {
        path = "";
        try
        {
            if (view.Properties.ContainsKey(GalleryDragKey) && view.Properties[GalleryDragKey] is string value &&
                value.Length > 0)
            {
                path = value;
                return true;
            }
        }
        catch (Exception error) when (error is COMException or ArgumentException or InvalidOperationException)
        {
        }
        return false;
    }

    private static bool TryGetInternalCategory(DataPackageView view, out string category)
    {
        category = "";
        try
        {
            if (view.Properties.ContainsKey(CategoryDragKey) && view.Properties[CategoryDragKey] is string value &&
                value.Length > 0)
            {
                category = value;
                return true;
            }
        }
        catch (Exception error) when (error is COMException or ArgumentException or InvalidOperationException)
        {
        }
        return false;
    }

    private static bool IsExternalDropData(DataPackageView view)
    {
        try
        {
            return view.Contains(StandardDataFormats.StorageItems) ||
                   view.Contains(StandardDataFormats.Bitmap) ||
                   view.Contains(StandardDataFormats.WebLink) ||
                   view.Contains(StandardDataFormats.Html) ||
                   view.Contains(StandardDataFormats.Text) ||
                   view.Contains("text/uri-list") ||
                   view.Contains("UniformResourceLocatorW") ||
                   view.Contains("UniformResourceLocator");
        }
        catch (Exception error) when (error is COMException or InvalidOperationException)
        {
            return false;
        }
    }

    private bool DragBlockedForGallery =>
        _operationOpen || _managerMultiSelect || _managerCategorySelect || _managerSettingsOpen ||
        _managerQqOpen || _managerSimilarityOpen || _managerExchangeOpen || _managerTelegramOpen || _managerWechatOpen || _managerAboutOpen || !IsManagerOpen || ManagerLayer.Visibility != Visibility.Visible;

    private void ManagerGalleryPage_DragOver(object sender, DragEventArgs e)
    {
        if (DragBlockedForGallery)
        {
            e.AcceptedOperation = DataPackageOperation.None;
            return;
        }
        if (TryGetInternalPath(e.DataView, out _))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.Handled = true;
            _galleryDragPointerInside = true;
            _galleryDragViewport = e.GetPosition(ManagerGalleryScroll);
            UpdateGalleryInsertionFromViewport();
            UpdateGalleryAutoscroll();
            return;
        }
        if (IsExternalDropData(e.DataView))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.Handled = true;
        }
    }

    private void ManagerGalleryPage_DragLeave(object sender, DragEventArgs e)
    {
        var position = e.GetPosition(ManagerGalleryPage);
        if (position.X < 0 || position.Y < 0 || position.X > ManagerGalleryPage.ActualWidth ||
            position.Y > ManagerGalleryPage.ActualHeight)
        {
            _galleryDragPointerInside = false;
            _galleryDragScrollTimer.Stop();
            HideGalleryInsertion();
        }
    }

    private async void ManagerGalleryPage_Drop(object sender, DragEventArgs e)
    {
        try
        {
            if (DragBlockedForGallery)
            {
                e.AcceptedOperation = DataPackageOperation.None;
                return;
            }
            var view = e.DataView;
            if (TryGetInternalPath(view, out var path))
            {
                e.AcceptedOperation = DataPackageOperation.Copy;
                e.Handled = true;
                int anchorIndex = _galleryDragAnchorIndex;
                bool after = _galleryDragAnchorAfter;
                EndGalleryDrag();
                if (anchorIndex < 0 || anchorIndex >= _managerItems.Count || _snapshot is null) return;
                string anchor = _managerItems[anchorIndex].Path;
                if (LibraryOrder.IsAnchorNoOp(_snapshot.Images, path, anchor, after, item => item.Path,
                        StringComparer.OrdinalIgnoreCase))
                    return;
                await ReorderGalleryAnchorAsync(path, anchor, after).ConfigureAwait(true);
                return;
            }
            if (!IsExternalDropData(view)) return;
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.Handled = true;
            EndGalleryDrag();
            ExternalDropData data;
            var deferral = e.GetDeferral();
            try
            {
                data = await ExtractExternalDropAsync(view);
            }
            finally
            {
                deferral.Complete();
            }
            string? category = ManagerInCategoryScope ? _managerScope : null;
            await ImportDroppedAsync(data, category).ConfigureAwait(true);
        }
        catch (Exception error)
        {
            ShowToast("拖放处理失败：" + error.Message);
            EndGalleryDrag();
        }
    }

    private async Task ReorderGalleryAnchorAsync(string source, string anchor, bool after)
    {
        try
        {
            await RunLibraryEditAsync(new LibraryCommand("order_anchor", Paths: new[] { source, anchor },
                Kind: after ? "after" : "before")).ConfigureAwait(true);
            await ReloadLibraryAsync(initial: false, selectPath: null, preferredTab: null, resetScroll: false)
                .ConfigureAwait(true);
        }
        catch (Exception error)
        {
            ShowToast("排序失败：" + error.Message);
        }
    }

    private void UpdateGalleryInsertionFromViewport()
    {
        if (_dragGalleryPath is null || _managerItems.Count == 0 || _managerCards.Count == 0)
        {
            HideGalleryInsertion();
            return;
        }
        double x = _galleryDragViewport.X + ManagerGalleryScroll.HorizontalOffset - 20;
        double y = _galleryDragViewport.Y + ManagerGalleryScroll.VerticalOffset - 14;
        if (!TryLocateGallerySlot(new Point(x, y), out var slot))
        {
            HideGalleryInsertion();
            return;
        }
        ShowGalleryInsertion(slot);
    }

    private bool TryLocateGallerySlot(Point pointer, out GalleryDragSlot slot)
    {
        slot = default;
        int count = _managerItems.Count;
        if (count == 0) return false;
        if (_managerGridView)
        {
            double rowStride = ManagerTileHeight + 2;
            (double Left, double Top, double Width, double Height) Bounds(int index) =>
                (index % ManagerColumns * ManagerColumnWidth, index / ManagerColumns * rowStride,
                    ManagerTileWidth, ManagerTileHeight);
            var last = Bounds(count - 1);
            if (pointer.Y > last.Top + last.Height + 10)
            {
                slot = new GalleryDragSlot(count - 1, true, last.Left + last.Width - 6, last.Top + 8, 4,
                    last.Height - 16);
                return true;
            }
            int lastRow = (count - 1) / ManagerColumns;
            int row = Math.Clamp((int)Math.Floor(pointer.Y / rowStride), 0, lastRow);
            int start = row * ManagerColumns;
            int end = Math.Min(count, start + ManagerColumns);
            var first = Bounds(start);
            var lastInRow = Bounds(end - 1);
            if (pointer.X < first.Left - 10 || pointer.X > lastInRow.Left + lastInRow.Width + 10 ||
                pointer.Y < first.Top - 10 || pointer.Y > lastInRow.Top + lastInRow.Height + 10)
                return false;
            int lo = start;
            while (lo < end)
            {
                var tile = Bounds(lo);
                if (pointer.X < tile.Left + tile.Width / 2) break;
                lo++;
            }
            bool hasBefore = lo > start;
            bool hasAfter = lo < end;
            var before = hasBefore ? Bounds(lo - 1) : default;
            var afterRect = hasAfter ? Bounds(lo) : default;
            var span = hasAfter ? afterRect : before;
            double leading = hasAfter ? afterRect.Left : 0;
            double trailing = hasBefore ? before.Left + before.Width : 0;
            double axis = !hasBefore ? leading - 3 : !hasAfter ? trailing + 3 : (leading + trailing) / 2;
            bool insertAfter = !hasAfter || (hasBefore && pointer.X <= axis);
            int anchor = Math.Clamp(insertAfter ? lo - 1 : lo, 0, count - 1);
            double inset = Math.Min(10, span.Height / 6);
            slot = new GalleryDragSlot(anchor, insertAfter, axis - 2, span.Top + inset, 4,
                Math.Max(8, span.Height - 2 * inset));
            return true;
        }
        else
        {
            (double Left, double Top, double Width, double Height) Bounds(int index) =>
                (0, index * 68.0, ManagerListWidth, 68);
            var last = Bounds(count - 1);
            if (pointer.Y > last.Top + last.Height + 10)
            {
                slot = new GalleryDragSlot(count - 1, true, 8, last.Top + last.Height - 4, ManagerListWidth - 16, 4);
                return true;
            }
            var first = Bounds(0);
            if (pointer.X < -10 || pointer.X > first.Width + 10 || pointer.Y < first.Top - 10)
                return false;
            int lo = Math.Clamp((int)Math.Floor(pointer.Y / 68 + 0.5), 0, count);
            bool hasBefore = lo > 0;
            bool hasAfter = lo < count;
            var before = hasBefore ? Bounds(lo - 1) : default;
            var afterRect = hasAfter ? Bounds(lo) : default;
            var span = hasAfter ? afterRect : before;
            double leading = hasAfter ? afterRect.Top : 0;
            double trailing = hasBefore ? before.Top + before.Height : 0;
            double axis = !hasBefore ? leading - 3 : !hasAfter ? trailing + 3 : (leading + trailing) / 2;
            bool insertAfter = !hasAfter || (hasBefore && pointer.Y <= axis);
            int anchor = Math.Clamp(insertAfter ? lo - 1 : lo, 0, count - 1);
            double inset = Math.Min(10, span.Width / 6);
            slot = new GalleryDragSlot(anchor, insertAfter, span.Left + inset, axis - 2,
                Math.Max(8, span.Width - 2 * inset), 4);
            return true;
        }
    }

    private void ShowGalleryInsertion(GalleryDragSlot slot)
    {
        _galleryDragAnchorIndex = slot.AnchorIndex;
        _galleryDragAnchorAfter = slot.After;
        try
        {
            var origin = ManagerGalleryHost.TransformToVisual(ManagerGalleryPage).TransformPoint(new Point(0, 0));
            ManagerGalleryInsertLine.Width = Math.Max(3, slot.Width);
            ManagerGalleryInsertLine.Height = Math.Max(3, slot.Height);
            ManagerGalleryInsertLine.Margin = new Thickness(origin.X + slot.Left, origin.Y + slot.Top, 0, 0);
            ManagerGalleryInsertLine.Visibility = Visibility.Visible;
        }
        catch (ArgumentException)
        {
            ManagerGalleryInsertLine.Visibility = Visibility.Collapsed;
        }
    }

    private void HideGalleryInsertion()
    {
        _galleryDragAnchorIndex = -1;
        _galleryDragAnchorAfter = false;
        if (ManagerGalleryInsertLine is not null)
            ManagerGalleryInsertLine.Visibility = Visibility.Collapsed;
    }

    private void UpdateGalleryAutoscroll()
    {
        if (_dragGalleryPath is null || !_galleryDragPointerInside)
        {
            _galleryDragScrollTimer.Stop();
            return;
        }
        double height = ManagerGalleryScroll.ActualHeight;
        if (height <= 0) return;
        const double edge = 56;
        double y = _galleryDragViewport.Y;
        bool nearTop = y < edge && ManagerGalleryScroll.VerticalOffset > 0.5;
        bool nearBottom = y > height - edge &&
                          ManagerGalleryScroll.VerticalOffset < ManagerGalleryScroll.ScrollableHeight - 0.5;
        if (nearTop || nearBottom)
        {
            if (!_galleryDragScrollTimer.IsRunning) _galleryDragScrollTimer.Start();
        }
        else
        {
            _galleryDragScrollTimer.Stop();
        }
    }

    private void GalleryDragScrollTimer_Tick()
    {
        if (_dragGalleryPath is null || !_galleryDragPointerInside || DragBlockedForGallery)
        {
            _galleryDragScrollTimer.Stop();
            HideGalleryInsertion();
            return;
        }
        double height = ManagerGalleryScroll.ActualHeight;
        if (height <= 0) return;
        const double edge = 56;
        double y = _galleryDragViewport.Y;
        double delta = 0;
        if (y < edge) delta = -Math.Clamp((edge - y) / edge, 0.25, 1.5) * 26;
        else if (y > height - edge) delta = Math.Clamp((y - (height - edge)) / edge, 0.25, 1.5) * 26;
        if (delta == 0)
        {
            _galleryDragScrollTimer.Stop();
            return;
        }
        double offset = ManagerGalleryScroll.VerticalOffset;
        double next = Math.Clamp(offset + delta, 0, Math.Max(0, ManagerGalleryScroll.ScrollableHeight));
        if (Math.Abs(next - offset) < 0.01)
        {
            _galleryDragScrollTimer.Stop();
            return;
        }
        ManagerGalleryScroll.ChangeView(null, next, null, true);
        UpdateGalleryInsertionFromViewport();
    }

    private void CategoryItem_DragOver(Border item, string category, DragEventArgs e)
    {
        if (_operationOpen || _managerCategorySelect || _managerSettingsOpen || _managerQqOpen ||
            _managerSimilarityOpen || _managerExchangeOpen || !IsManagerOpen)
        {
            e.AcceptedOperation = DataPackageOperation.None;
            return;
        }
        if (TryGetInternalPath(e.DataView, out _))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.Handled = true;
            SetSidebarDropHover(item, category);
            return;
        }
        if (TryGetInternalCategory(e.DataView, out var dragged))
        {
            if (string.Equals(dragged, category, StringComparison.Ordinal))
            {
                e.AcceptedOperation = DataPackageOperation.None;
                ClearSidebarDropHover();
                return;
            }
            e.AcceptedOperation = DataPackageOperation.Move;
            e.Handled = true;
            var position = e.GetPosition(item);
            bool after = position.Y >= item.ActualHeight / 2;
            _sidebarDragOrderName = dragged;
            _sidebarDragTargetIndex = FindCategoryIndex(category);
            _sidebarDragAfter = after;
            ClearSidebarDropHover();
            ShowSidebarInsertion(item, after);
            return;
        }
        if (IsExternalDropData(e.DataView))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.Handled = true;
            SetSidebarDropHover(item, category);
        }
    }

    private async void CategoryItem_Drop(Border item, Category category, DragEventArgs e)
    {
        try
        {
            if (_operationOpen || _managerCategorySelect || _managerSettingsOpen || _managerQqOpen ||
                _managerSimilarityOpen || !IsManagerOpen)
            {
                e.AcceptedOperation = DataPackageOperation.None;
                ClearSidebarDropHover();
                return;
            }
            var view = e.DataView;
            if (TryGetInternalCategory(view, out var dragged))
            {
                e.AcceptedOperation = DataPackageOperation.Move;
                e.Handled = true;
                string draggedName = dragged;
                int targetIndex = _sidebarDragTargetIndex >= 0 ? _sidebarDragTargetIndex : FindCategoryIndex(category.Name);
                bool after = _sidebarDragAfter;
                EndCategoryDrag();
                await ReorderCategoriesAsync(draggedName, targetIndex, after).ConfigureAwait(true);
                return;
            }
            if (TryGetInternalPath(view, out var path))
            {
                e.AcceptedOperation = DataPackageOperation.Copy;
                e.Handled = true;
                EndGalleryDrag();
                ClearSidebarDropHover();
                await AddPathToCategoryByDropAsync(path, category.Name).ConfigureAwait(true);
                return;
            }
            if (!IsExternalDropData(view))
            {
                ClearSidebarDropHover();
                return;
            }
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.Handled = true;
            ClearSidebarDropHover();
            ExternalDropData data;
            var deferral = e.GetDeferral();
            try
            {
                data = await ExtractExternalDropAsync(view);
            }
            finally
            {
                deferral.Complete();
            }
            await ImportDroppedAsync(data, category.Name).ConfigureAwait(true);
        }
        catch (Exception error)
        {
            ShowToast("拖放处理失败：" + error.Message);
            ClearSidebarDropHover();
        }
    }

    private void SetSidebarDropHover(Border item, string category)
    {
        if (_sidebarDropHighlight == item) return;
        ClearSidebarDropHover();
        _sidebarDropHighlight = item;
        _sidebarDropHoverCategory = category;
        item.Background = new SolidColorBrush(Color.FromArgb(255, 252, 226, 231));
    }

    private void ClearSidebarDropHover()
    {
        RemoveSidebarInsertionLine();
        if (_sidebarDropHighlight is { } item && _sidebarDropHoverCategory is { } category)
        {
            bool catSelected = _managerCategorySelect && _managerSelectedCategories.Contains(category);
            bool scoped = !_managerCategorySelect && !_managerSettingsOpen &&
                string.Equals(category, _managerScope, StringComparison.Ordinal);
            item.Background = catSelected || scoped ? _palePinkBrush : _transparentBrush;
        }
        _sidebarDropHighlight = null;
        _sidebarDropHoverCategory = null;
    }

    private void ShowSidebarInsertion(Border target, bool after)
    {
        RemoveSidebarInsertionLine();
        try
        {
            var origin = target.TransformToVisual(ManagerSidebar).TransformPoint(new Point(0, 0));
            var line = new Border
            {
                Width = Math.Max(40, ManagerSidebar.ActualWidth - 16),
                Height = 3,
                CornerRadius = new CornerRadius(1.5),
                Background = _accentBrush,
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(line, 8);
            Canvas.SetTop(line, origin.Y + (after ? target.ActualHeight - 1 : -2));
            ManagerSidebarOverlay.Children.Add(line);
            _sidebarInsertLine = line;
        }
        catch (ArgumentException)
        {
        }
    }

    private void RemoveSidebarInsertionLine()
    {
        if (_sidebarInsertLine is { } line)
            ManagerSidebarOverlay.Children.Remove(line);
        _sidebarInsertLine = null;
    }

    private async Task ReorderCategoriesAsync(string dragged, int targetIndex, bool after)
    {
        if (_snapshot is null) return;
        var original = _snapshot.Categories.Select(category => category.Name).ToList();
        int from = original.FindIndex(name => string.Equals(name, dragged, StringComparison.Ordinal));
        if (from < 0 || targetIndex < 0 || targetIndex >= original.Count) return;
        int slot = targetIndex + (after ? 1 : 0);
        var names = new List<string>(original);
        string moved = names[from];
        names.RemoveAt(from);
        int destination = slot > from ? slot - 1 : slot;
        destination = Math.Clamp(destination, 0, names.Count);
        names.Insert(destination, moved);
        if (names.SequenceEqual(original, StringComparer.Ordinal)) return;
        try
        {
            await RunLibraryEditAsync(new LibraryCommand("category_order", Categories: names.ToArray()))
                .ConfigureAwait(true);
            await ReloadLibraryAsync(initial: false, selectPath: null, preferredTab: null, resetScroll: false)
                .ConfigureAwait(true);
        }
        catch (Exception error)
        {
            ShowToast("分类夹排序失败：" + error.Message);
        }
    }

    private async Task AddPathToCategoryByDropAsync(string path, string category)
    {
        if (_snapshot is null) return;
        var source = _snapshot.Images.FirstOrDefault(item =>
            string.Equals(item.Path, path, StringComparison.OrdinalIgnoreCase));
        if (source is null) return;
        if (source.Categories.Contains(category, StringComparer.Ordinal)) return;
        try
        {
            await RunLibraryEditAsync(new LibraryCommand("add", Paths: new[] { source.Path }, Value: category))
                .ConfigureAwait(true);
            await ReloadLibraryAsync(initial: false, selectPath: null, preferredTab: null, resetScroll: false)
                .ConfigureAwait(true);
            ShowToast($"添加成功：已快速添加到分类夹“{category}”");
        }
        catch (Exception error)
        {
            ShowToast("加入分类失败：" + error.Message);
        }
    }

    private static string? HttpLinkText(string? value)
    {
        var trimmed = value?.Trim();
        if (trimmed is not { Length: > 0 and <= 8192 } ||
            trimmed.Any(ch => char.IsWhiteSpace(ch) || char.IsControl(ch)))
            return null;
        return Uri.TryCreate(trimmed, UriKind.Absolute, out var link) &&
               link.Scheme is "http" or "https" && link.Host.Length > 0 && link.UserInfo.Length == 0
            ? link.AbsoluteUri
            : null;
    }

    private static string? FindHtmlImageLink(string? html)
    {
        if (html is null || html.Length is 0 or > 1_000_000) return null;
        try
        {
            foreach (Match tag in HtmlImageTagPattern.Matches(html))
            {
                var attribute = HtmlSrcAttributePattern.Match(tag.Value);
                if (!attribute.Success) continue;
                string value = attribute.Groups[1].Success ? attribute.Groups[1].Value
                    : attribute.Groups[2].Success ? attribute.Groups[2].Value
                    : attribute.Groups[3].Value;
                value = System.Net.WebUtility.HtmlDecode(value);
                if (HttpLinkText(value) is { } link) return link;
            }
        }
        catch (RegexMatchTimeoutException)
        {
        }
        return null;
    }

    private static async Task<string?> ReadCustomFormatTextAsync(DataPackageView view, string format,
        System.Text.Encoding encoding)
    {
        try
        {
            if (!view.Contains(format)) return null;
            var raw = await view.GetDataAsync(format);
            return raw switch
            {
                string text => text.TrimEnd('\0'),
                MemoryStream stream when stream.Length <= 65_536 => encoding.GetString(stream.ToArray()).TrimEnd('\0'),
                _ => null,
            };
        }
        catch (Exception error) when (error is COMException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    private static async Task<string?> SaveDroppedBitmapAsync(DataPackageView view)
    {
        var reference = await view.GetBitmapAsync();
        if (reference is null) return null;
        using var input = await reference.OpenReadAsync();
        var decoder = await BitmapDecoder.CreateAsync(input);
        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        string path = Path.Combine(Path.GetTempPath(), $"suzu-drop-{Guid.NewGuid():N}.png");
        using (var outputFile = File.Create(path))
        using (var output = outputFile.AsRandomAccessStream())
        {
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
            encoder.SetSoftwareBitmap(bitmap);
            await encoder.FlushAsync();
        }
        return path;
    }

    private static async Task<ExternalDropData> ExtractExternalDropAsync(DataPackageView view)
    {
        var data = new ExternalDropData();
        try
        {
            if (view.Contains(StandardDataFormats.StorageItems))
            {
                var items = await view.GetStorageItemsAsync();
                foreach (var item in items)
                {
                    string path;
                    try
                    {
                        path = item.Path;
                    }
                    catch (Exception error) when (error is NotImplementedException or InvalidOperationException)
                    {
                        continue;
                    }
                    if (!string.IsNullOrWhiteSpace(path) && (File.Exists(path) || Directory.Exists(path)))
                        data.Paths.Add(path);
                }
                if (data.Paths.Count > 0) return data;
            }

            string? html = null;
            if (view.Contains(StandardDataFormats.Html))
            {
                try
                {
                    html = await view.GetHtmlFormatAsync();
                }
                catch (Exception error) when (error is COMException or InvalidOperationException)
                {
                }
            }
            string? text = null;
            if (view.Contains(StandardDataFormats.Text))
            {
                try
                {
                    text = await view.GetTextAsync();
                }
                catch (Exception error) when (error is COMException or InvalidOperationException)
                {
                }
            }
            if (FindHtmlImageLink(html) is { } imageLink)
            {
                data.Links.Add(imageLink);
                return data;
            }

            string? uriList = await ReadCustomFormatTextAsync(view, "text/uri-list", System.Text.Encoding.UTF8);
            if (uriList is not null)
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var line in uriList.Split('\n'))
                {
                    if (HttpLinkText(line.Trim()) is { } link && seen.Add(link)) data.Links.Add(link);
                }
                if (data.Links.Count > 0) return data;
            }

            string? browser = await ReadCustomFormatTextAsync(view, "UniformResourceLocatorW",
                System.Text.Encoding.Unicode)
                ?? await ReadCustomFormatTextAsync(view, "UniformResourceLocator", System.Text.Encoding.Latin1);
            if (HttpLinkText(browser) is { } browserLink)
            {
                data.Links.Add(browserLink);
                return data;
            }
            if (view.Contains(StandardDataFormats.WebLink))
            {
                try
                {
                    var uri = await view.GetWebLinkAsync();
                    if (HttpLinkText(uri?.AbsoluteUri) is { } webLink)
                    {
                        data.Links.Add(webLink);
                        return data;
                    }
                }
                catch (Exception error) when (error is COMException or InvalidOperationException)
                {
                }
            }
            if (HttpLinkText(text) is { } textLink)
            {
                data.Links.Add(textLink);
                return data;
            }
            if (view.Contains(StandardDataFormats.Bitmap))
            {
                try
                {
                    data.TempBitmap = await SaveDroppedBitmapAsync(view);
                }
                catch (Exception error) when (error is COMException or InvalidOperationException or IOException
                    or UnauthorizedAccessException or ArgumentException)
                {
                }
            }
        }
        catch (Exception error) when (error is COMException or InvalidOperationException)
        {
        }
        return data;
    }

    private async Task ImportDroppedAsync(ExternalDropData data, string? category)
    {
        var paths = data.Paths.ToList();
        if (data.TempBitmap is not null) paths.Add(data.TempBitmap);
        try
        {
            if (_operationOpen) return;
            int linkCount = data.Links.Count;
            if (paths.Count == 0 && linkCount == 0) return;
            if (linkCount == 0)
            {
                bool folder = paths.Any(Directory.Exists);
                await RunRuntimeCommandAsync(
                    folder ? "导入文件夹" : "导入图片",
                    folder ? "正在扫描目录并导入…" : "正在导入图片…",
                    new LibraryCommand("import", Paths: paths.ToArray(), Category: category),
                    reloadLibrary: true,
                    SummarizeImportResult).ConfigureAwait(true);
                return;
            }
            if (paths.Count == 0 && linkCount == 1)
            {
                await RunRuntimeCommandAsync(
                    "下载表情",
                    "正在从网络获取图片，请稍候…",
                    new LibraryCommand("import_link", Value: data.Links[0], Category: category),
                    reloadLibrary: true,
                    SummarizeImportResult).ConfigureAwait(true);
                return;
            }

            ShowOperation("导入图片", "正在导入拖入的内容…");
            var token = _operationCts!.Token;
            var progress = new RuntimeProgressSink(OnOperationProgress);
            int imported = 0, skipped = 0, failed = 0, cancelled = 0;
            var warnings = new List<string>();
            try
            {
                if (paths.Count > 0)
                {
                    var outcome = await Runtime.RunAsync(
                        new LibraryCommand("import", Paths: paths.ToArray(), Category: category), false, token,
                        progress).ConfigureAwait(true);
                    if (!string.IsNullOrWhiteSpace(outcome.Result.Error))
                        throw new InvalidOperationException(outcome.Result.Error);
                    imported += outcome.Result.Count;
                    skipped += outcome.Result.Skipped;
                    failed += outcome.Result.Failed;
                    cancelled += outcome.Result.Cancelled;
                    if (outcome.Result.Warnings is { Length: > 0 } pathWarnings) warnings.AddRange(pathWarnings);
                }
                foreach (var link in data.Links)
                {
                    token.ThrowIfCancellationRequested();
                    var outcome = await Runtime.RunAsync(
                        new LibraryCommand("import_link", Value: link, Category: category), false, token, progress)
                        .ConfigureAwait(true);
                    if (!string.IsNullOrWhiteSpace(outcome.Result.Error))
                    {
                        failed++;
                        warnings.Add(outcome.Result.Error);
                        continue;
                    }
                    imported += outcome.Result.Count;
                    skipped += outcome.Result.Skipped;
                    failed += outcome.Result.Failed;
                    cancelled += outcome.Result.Cancelled;
                    if (outcome.Result.Warnings is { Length: > 0 } linkWarnings) warnings.AddRange(linkWarnings);
                }
                await ReloadLibraryAsync(initial: false, selectPath: null, preferredTab: null, resetScroll: false)
                    .ConfigureAwait(true);
                var detail = new List<string>();
                if (cancelled > 0) detail.Add("操作被取消；已经完成的导入会保留。");
                if (warnings.Count > 0) detail.AddRange(warnings.Take(8));
                FinishOperation("导入完成" + (failed > 0 ? "（部分失败）" : ""),
                    $"成功导入 {imported} 张，跳过重复 {skipped} 张，失败 {failed} 张。",
                    detail.Count == 0 ? null : string.Join("\n", detail));
            }
            catch (OperationCanceledException)
            {
                FinishOperation("操作已取消", "已取消；已经完成的导入会保留。", null);
            }
            catch (Exception error)
            {
                FinishOperation("导入失败", error.Message, null);
            }
        }
        finally
        {
            if (data.TempBitmap is { } temp && File.Exists(temp))
            {
                try
                {
                    File.Delete(temp);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
    }

    private string WindowPlacementPath => Path.Combine(_store.DataRoot, "window-placement.winui.json");

    private void SaveWindowPlacement()
    {
        if (_mini) return;
        try
        {
            var position = AppWindow.Position;
            var size = AppWindow.Size;
            var data = new Dictionary<string, int>
            {
                ["x"] = position.X,
                ["y"] = position.Y,
                ["width"] = size.Width,
                ["height"] = size.Height,
            };
            Directory.CreateDirectory(_store.DataRoot);
            File.WriteAllText(WindowPlacementPath, JsonSerializer.Serialize(data));
        }
        catch (Exception)
        {
        }
    }

    private void RestoreWindowPlacement()
    {
        try
        {
            if (!File.Exists(WindowPlacementPath)) return;
            using var document = JsonDocument.Parse(File.ReadAllText(WindowPlacementPath));
            var root = document.RootElement;
            if (!root.TryGetProperty("x", out var xElement) || !root.TryGetProperty("y", out var yElement) ||
                !xElement.TryGetInt32(out int x) || !yElement.TryGetInt32(out int y))
                return;
            var display = DisplayArea.GetFromPoint(new PointInt32(x, y), DisplayAreaFallback.Primary);
            if (display is null) return;
            var work = display.WorkArea;
            int width = AppWindow.Size.Width, height = AppWindow.Size.Height;
            int maxX = Math.Max(work.X, work.X + work.Width - width);
            int maxY = Math.Max(work.Y, work.Y + work.Height - height);
            AppWindow.Move(new PointInt32(Math.Clamp(x, work.X, maxX), Math.Clamp(y, work.Y, maxY)));
        }
        catch (Exception)
        {
        }
    }

    private void CycleDialogFocus(bool backwards)
    {
        var order = _dialogKind switch
        {
            DialogKind.DeleteCategory => new UIElement[] { DialogCheckBox, DialogCancelButton, DialogConfirmButton },
            DialogKind.Delete or DialogKind.QqRecycle or DialogKind.SimilarityDelete or DialogKind.BatchDelete
                or DialogKind.DeleteCategories or DialogKind.TelegramOverwrite => new UIElement[] { DialogCancelButton, DialogConfirmButton },
            _ => new UIElement[] { DialogInput, DialogCancelButton, DialogConfirmButton },
        };
        var current = FocusManager.GetFocusedElement(Root.XamlRoot) as UIElement;
        int index = Array.IndexOf(order, current);
        int next = index < 0 ? 0 : (index + (backwards ? order.Length - 1 : 1)) % order.Length;
        order[next].Focus(FocusState.Programmatic);
    }

    // ---------------------------------------------------------------- misc

    private void ShowToast(string message)
    {
        if (_closed) return;
        ToastText.Text = message;
        Toast.Visibility = Visibility.Visible;
        if (_mini) { MiniToastText.Text=message; MiniToast.Visibility=Visibility.Visible; Toast.Visibility=Visibility.Collapsed; }
        _toastTimer.Stop();
        _toastTimer.Start();
    }
}
