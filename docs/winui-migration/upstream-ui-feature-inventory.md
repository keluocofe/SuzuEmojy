# SuzuEmojy Windows 2.1.2 上游 WPF 前端用户功能审计

> 审计对象：`D:\AI work\emoji\repo` 的 WPF 前端（`win_frontend`），版本 `2.1.2`（`win_frontend/SuzuEmojy.Windows.csproj:10`）。  
> 审计方式：只读阅读入口、XAML、页面、Controls、Desktop 与 Runtime 的关键实现；**未修改源码、未启动程序**。  
> 证据原则：以代码和 XAML 为准；`README.md`、`docs/windows-native-frontend.md`、`docs/windows-migration-audit.md` 只用于补查，文档与代码冲突时以代码为准。  
> 本文中的文件路径如无特别说明均相对仓库根目录；行号来自本次阅读时的源码。  
> 说明：`Localization/en.json` 中保留了部分 1.x 遗留文案（例如“单次渲染上限”），不能仅凭翻译键判断 WPF 2.1.2 具备该功能。

## 0. 先给核对结论

1. **WPF 2.1.2 没有“收藏/星标”入口或收藏视图**。侧栏只有“全部表情 + 用户分类夹 + 新建分类夹”（`MainWindow.xaml.cs:288`），主页只有“最近使用”数据而没有“最近”页面；最近记录**仅用于快捷面板**（`QuickPanelResults.cs:15-39`、`QuickPanel.xaml.cs:95-118`）。`README.md` 中提及的收藏是 WinUI 3 面板的功能，不是本 WPF 前端的迁移来源。
2. **WPF 2.1.2 没有独立“标签/Tag”编辑界面**；UI 中的概念是“关键词（Keywords）”，操作项为“设置/修改关键词”“批量添加关键词”“批量移除关键词”（`MainWindow.Library.cs:454-468`）。`metadata.db`/`metadata.json` 虽有 `tags` 列/旧字段，当前 UI 只读写 `keywords`（`LibraryEdits.cs:220-248`）。
3. **WPF 2.1.2 已有多语言界面**（简中、繁中、英语、日语），见 `SettingsPage.xaml.cs:68-69`、`UiLanguage.cs:12-13`、`App.xaml.cs:81`、`SuzuEmojy.Windows.csproj:16`。`docs/windows-migration-audit.md` 中“多语言仍未迁移”的描述已经过时。
4. **没有拼音搜索**。主图库搜索只做文件名/关键词的大小写不敏感子串匹配（`MainWindow.xaml.cs:455-461`），快捷面板只匹配关键词子串（`QuickPanelResults.cs:27-32`）；代码中没有拼音/首字母索引实现。README 的拼音描述与本地化中的旧键不能作为本版本证据。
5. **没有 Mica/系统亚克力背景、没有“单次渲染上限”设置**：主窗口使用透明 WPF 窗口 + 主题底色 + 可选背景图（`MainWindow.xaml:1-31`、`Controls/WallpaperSurface.xaml.cs`），不是 Mica；文档也承认“单次渲染上限”未迁。
6. **URL 下载/图片链接导入没有显式输入框**，唯一入口是主图库的剪贴板粘贴或拖入（`MainWindow.Library.cs:650-675`、`ClipboardImageSource.cs`）。
7. 其他明确没有 UI 的功能：收件箱没有设置/页面（只能向 `data/inbox` 放文件）、微信聊天缓存清理按钮（只在 QQ 子页存在，`ExternalStickerPage.xaml.cs:167-173`）、单独的“最近”侧栏、图片级收藏/评分、后台自动检查更新。
8. 细节需核对的地方见文末“需确认/文档冲突”。例如背景图选择器允许 BMP/TIF，但处理后端只接受 PNG/JPEG/WebP/GIF，属于代码层可见限制；字体设置的实际生效范围需实机确认。

---

## 1. 启动、托盘、热键与主窗口生命周期

### 1.1 启动

- **1.1.1 单实例运行** — 入口：每次启动。行为：用会话级命名互斥量 `Local\SuzuEmojy.Windows.App.Instance` 独占；第二个实例直接 `Shutdown(0)`，不提示、不切换到已有窗口，且不依赖程序所在路径。反馈：静默退出。证据：`win_frontend/App.xaml.cs:33-38`、`win_frontend/WindowsInstance.cs:10-23`。
- **1.1.2 安装形态/便携包识别** — 入口：启动时自动检测。行为：若 `AppContext.BaseDirectory` 下存在 `windows-preview.json`，检查封包必需文件（`SuzuEmojy.Windows.exe`、`suzu-webp.dll`、`suzu-legacy-palette.dll`、`rlottie.dll`、`ffmpeg/ffmpeg.exe` 等）、封包布局 `portable-v2` 和外层启动器 `SuzuEmojy.exe`；不合法则抛错“Windows 封包不完整，请重新解压完整 ZIP”“Windows 封包目录不正确…”等。源码目录开发模式则向上查找 `win_frontend/SuzuEmojy.Windows.csproj`，使用仓库根 `data`。反馈：启动失败时显示 `MessageBox` 并以 1 退出。证据：`win_frontend/WindowsInstall.cs:15-48`、`win_frontend/App.xaml.cs:39-48,102-106`、`win_frontend/PortableLayout.cs:5-16`。
- **1.1.3 图库数据目录与独占锁** — 入口：便携包默认 `SuzuEmojy.exe` 同级 `data`；支持 `--data <目录>`；源码开发版用仓库根 `data`。行为：打开数据目录前获取 `.suzu-library.lock` 独占文件句柄，阻止第二个进程（含另一 Windows 登录会话）写同一图库；获取失败提示“无法独占图库目录，请关闭正在使用同一图库的其他实例后重试。”。反馈：错误对话框/启动失败。证据：`win_frontend/App.xaml.cs:46-65`、`win_frontend/Runtime/LibraryRootLease.cs:56-65`、`win_frontend/WindowsInstall.cs:39-47`。
- **1.1.4 命令行参数** — 入口：启动参数。支持 `--autostart`（以托盘隐藏方式启动，但**不**负责注册开机启动）、`--data <目录>`（自定义图库）、`--trace-panel-wake`（生成 `panel-wake-*.tsv` 面板显隐追踪）、`--trace-wechat-drag`（生成 `wechat-drag-*.log` 微信拖拽诊断）；`--verify-install` 为启动器用的自检入口，检查启动器存在、更新版本一致、原生组件 `NativeWebp/LegacyAnimatedGif/NativeLottie/WxgfOpacity` 可用，返回退出码 0/1。未知参数抛异常并显示错误。证据：`win_frontend/App.xaml.cs:20-30,53-64,84-100`。
- **1.1.5 启动前自动恢复** — 入口：每次启动、打开图库前。行为：执行 `IndexEditRecovery.Recover`（恢复中断的索引镜像编辑日志）、`StartupLibraryRefurbish.Recover`（恢复中断的图库翻新事务）、`LanSyncWindowsLibrary.RecoverPending`（恢复未完成的局域网同步），然后读图库快照；索引恢复失败抛“图库索引恢复失败…”并明确建议保留图库、将 `data/images` 复制到安全位置、不要用旧版打开。反馈：错误对话框，随后退出。证据：`win_frontend/App.xaml.cs:66-80`、`win_frontend/Runtime/IndexEditRecovery.cs:28-80`、`win_frontend/Runtime/StartupLibraryRefurbish.cs:24-56`。
- **1.1.6 更新器占用/更新日志拦截** — 入口：启动时。行为：若便携包外层存在更新器运行中或 `.suzu-update` 日志，直接以代码 1 退出，避免更新后旧进程继续写入。证据：`win_frontend/App.xaml.cs:39-45`。
- **1.1.7 启动显示策略** — 入口：启动参数 `--autostart`。行为：有托盘且为自启动时，不显示主窗口，只注册托盘/热键；否则显示主窗口并依快捷方式状态提示“快捷键不可用”；自启动时若热键失败改用托盘气泡提示。证据：`win_frontend/Desktop/DesktopSession.cs:175-191`、`win_frontend/Desktop/DesktopSession.cs:286-294`。
- **1.1.8 “放错位置的旧图库”提示** — 入口：便携启动（非自启动、非自定义数据、当前图库为空、安装根目录下仍有可读旧图库）。行为：显示警告对话框，说明旧版 1.x 的 `bin/data` 位置与新版读取位置，要求退出后把完整旧 `data` 复制到 `SuzuEmojy.exe` 同级；按钮“打开安装目录并退出”（用资源管理器打开安装外层目录后退出）或“继续使用当前图库”。反馈：对话框。证据：`win_frontend/Desktop/DesktopSession.cs:184-213`、`win_frontend/Runtime/StartupLibraryMigration.cs:9-14`。
- **1.1.9 首次进入主窗口** — 入口：启动流程末尾。行为：解析语言（未设置或非法时回退 `zh`）、创建 `LibraryCommands`、创建主窗口、按是否为自启动显示窗口、读取更新安装能力、启动 `DesktopSession`。主窗口初始化期间先构建分类夹并筛选图库，随后启动桌面会话（托盘/热键/粘贴/位置/收件箱）。反馈：启动异常统一错误框。证据：`win_frontend/App.xaml.cs:81-100`、`win_frontend/MainWindow.xaml.cs:45-163`。
- **1.1.10 启动维护/收件箱启动（后台）** — 入口：`DesktopSession.Start` 内异步；详见第 13 节。行为：若首次运行图库翻新需执行，则后台执行并在此期间阻止库写入；随后启动收件箱监视器、执行一次性维护、预热相似度缓存/导入索引。反馈：完成后按窗口可见性显示图库内提示或托盘气泡。证据：`win_frontend/Desktop/DesktopSession.cs:175-259`、`win_frontend/MainWindow.Library.cs:575-585`。

### 1.2 系统托盘

- **1.2.1 托盘图标与点击** — 入口：`Shell_TrayWnd` 可用时创建通知区图标，使用 `ico.ico`；左键单击 `显示主面板`；右键打开 `FluentMenu` 托盘菜单。证据：`win_frontend/Desktop/TrayIcon.cs:20-58`、`win_frontend/Desktop/TrayIcon.cs:61-70`。
- **1.2.2 托盘菜单** — 入口：右键托盘。菜单项固定为“显示主面板”“设置”“（分隔线）”“退出”；“设置”会先强制回到图库页再打开设置（若当前有阻塞页面/操作则可能不打开）；“退出”见 1.6。菜单与全局菜单共用 `FluentMenuPalette`，主题/字体更改后同步。证据：`win_frontend/Desktop/TrayIcon.cs:51-58`、`win_frontend/Desktop/DesktopSession.cs:168-173`、`win_frontend/Controls/FluentMenuPalette.cs:15-34`。
- **1.2.3 托盘气泡通知** — 入口：后台事件。能力：`未自动粘贴`（粘贴交接失败）、`快捷键不可用`（注册失败/快速面板无法恢复）、`图库维护完成/未完成`（启动维护）。反馈：Windows 通知区气泡，持续 4/5 秒。证据：`win_frontend/Desktop/TrayIcon.cs:103-110`。
- **1.2.4 没有托盘时的降级** — 入口：找不到任务栏或创建失败。行为：`TrayIcon.TryCreate` 返回 null，程序继续运行但关闭主窗口会真正退出而非隐藏；快捷键/热键错误改为图库内提示或 Trace。证据：`win_frontend/Desktop/TrayIcon.cs:20-25`、`win_frontend/Desktop/DesktopSession.cs:96-101,596-651`。

### 1.3 全局热键

- **1.3.1 默认值与配置** — 入口：设置 → 高级设置。默认主面板 `ctrl+shift+e`（`global_hotkey`），快速面板 `alt+2`（`quick_panel_hotkey`）；可从设置页点击输入框并直接按组合键修改。代码默认值见 `DesktopSession.BindHotkeys`。注意 README 同时写到 `Ctrl+Shift+D`，但当前 WPF 代码默认是 `Alt+2`，以代码为准。证据：`win_frontend/Desktop/DesktopSession.cs:131-134`、`win_frontend/SettingsPage.xaml.cs:119-120`。
- **1.3.2 热键合法性** — 入口：热键输入框。行为：支持 Ctrl/Alt/Shift/Win 与字母、数字、F1–F24（F12 被保留，解析时禁止）、方向键、翻页、Home/End/Ins/Del、标点等；必须有非 Shift 修饰键，或仅 Shift + 功能键；不允许裸键、重复修饰键；非法输入回滚到原值。支持用“清除”按钮把值置空，空值不注册。证据：`win_frontend/Desktop/GlobalHotkey.cs:12-51`、`win_frontend/SettingsPage.xaml.cs:312-356`、`win_frontend/Desktop/GlobalHotkey.cs:109-126`。
- **1.3.3 记录快捷键时的临时注销** — 入口：焦点进入热键输入框。行为：触发 `HotkeyRecordingChanged(true)`，`DesktopSession` 注销两个全局热键，保证当前快捷键组合可被输入；离开输入框（或离开设置页）后重新注册。反馈：无单独提示，输入框显示提示“点击输入框并按下快捷键”。证据：`win_frontend/SettingsPage.xaml.cs:340-342`、`win_frontend/MainWindow.Settings.cs:35-40,65-72`、`win_frontend/Desktop/DesktopSession.cs:141-150`。
- **1.3.4 冲突/注册失败反馈** — 入口：保存热键或启动注册。行为：两个热键不能相同（相同则回退并弹“两个快捷键不能相同”）；被占用（Win32 错误 1409）或无法解析/RegisterHotKey 失败时，设置页对应输入框 tooltip/Accessibility HelpText 显示错误、`Tag=True`；若在主图库且已变更，图库内显示“快捷键不可用”提示；自启动时改由托盘气泡提示。快速面板无法恢复时也发托盘通知。证据：`win_frontend/Desktop/GlobalHotkey.cs:109-126`、`win_frontend/SettingsPage.xaml.cs:312-356`、`win_frontend/MainWindow.Settings.cs:65-72`、`win_frontend/Desktop/DesktopSession.cs:126-139,337-351`、`win_frontend/SettingsPage.xaml.cs:160-171`。
- **1.3.5 主面板热键切换语义** — 入口：默认 `Ctrl+Shift+E`。行为：先捕获当前前台窗口为粘贴目标；若主窗口可见、未在退场、非最小化、且前台就是主窗口，则隐藏主窗口；否则确保回到图库页、显示主窗口并把焦点交还。关闭快速面板；清除未完成唤醒。反馈：无提示。证据：`win_frontend/Desktop/DesktopSession.cs:296-315`、`win_frontend/Desktop/DesktopSession.cs:380-417`。
- **1.3.6 快速面板热键切换语义** — 入口：默认 `Alt+2`。行为：捕获前台目标；第一次使用时创建面板；若已可见且未在退场则关闭；否则准备面板（恢复/必要时重建 HWND）、重置搜索、在鼠标位置放置、确认激活后显示并聚焦搜索框；激活失败则立即隐藏，不显示“淡入再消失”。反馈：无法恢复时托盘气泡“快速面板无法恢复，请再次尝试快捷键。”。证据：`win_frontend/Desktop/DesktopSession.cs:317-351`、`win_frontend/QuickPanel.xaml.cs:57-70`。

### 1.4 主窗口外观/窗口框架

- **1.4.1 自定义标题栏/边框缩放** — 入口：主窗口。行为：`WindowStyle=None`、透明背景、`WindowChrome` 提供 32px 标题栏高度和 5px 缩放边框；右上角自定义最小化/最大化/关闭按钮；关闭按钮悬停变红；最大化/还原图标随窗口状态切换；标题 `SuzuEmojy`，图标 `ico.ico`。证据：`win_frontend/MainWindow.xaml:1-31`、`win_frontend/MainWindow.xaml.cs:102-110`。
- **1.4.2 尺寸/置顶** — 入口：窗口。默认 `860×640`，最小 `400×300`；`always_on_top` 设置控制主窗口 `Topmost`，默认 **开启**；快速面板始终 `Topmost`，且 `ShowInTaskbar=False`。主窗口默认位置由 `MainWindowPlacement` 覆写为手动（详见第 17 节）。证据：`win_frontend/MainWindow.xaml:6`、`win_frontend/MainWindow.xaml.cs:93`、`win_frontend/QuickPanel.xaml:5-8`、`win_frontend/Desktop/MainWindowPlacement.cs:33-49`。
- **1.4.3 自定义标题栏/无内容边框下的交互** — 入口：拖动标题栏、缩放边缘。行为：`WindowChrome.IsHitTestVisibleInChrome=True` 的自定义按钮可点击；其余区域可拖动/缩放；标题栏区域鼠标进入会停止中键滚动。证据：`win_frontend/MainWindow.xaml:9-12`、`win_frontend/MainWindow.xaml.cs:125`。

### 1.5 页面导航（主图库之外的所有页面）

- **1.5.1 页面宿主、页眉/返回** — 入口：主图库工具栏的“设置”“感知哈希去重”“导入导出”等；设置页中的“关于软件”；导入导出中的 QQ/微信/TG 子页；TG 批量打包。行为：页面栈由 `FluentPageHost` 管理；根页面返回标签“返回主面板”，子页面“返回 + 父页标题”；页面使用自定义页眉、返回按钮和可选的页内工具按钮；根页面显示时隐藏主图库并播放切换动画。证据：`win_frontend/Controls/FluentPageHost.xaml.cs:39-153`、`win_frontend/MainWindow.Navigation.cs:23-36`、`win_frontend/MainWindow.xaml.cs:75`。
- **1.5.2 返回/Esc/焦点** — 入口：页眉返回按钮、Esc。行为：Esc 由页面宿主处理；页面可先处理（如相似度页面关闭大图/确认面板、QQ 清理确认、TG 批量等）；`LeavePolicy.FinishBeforeLeaving` 会阻止离开，`CancelAndWait` 会先请求取消并等待，`CancelOnLeave` 可直接关闭；离开后焦点回到打开页面的按钮；同页面重复 Push 被拒绝。证据：`win_frontend/Controls/FluentPageHost.xaml.cs:30-36,75-109,129-137`、`win_frontend/OperationScope.cs:7-22`。
- **1.5.3 页面工具按钮** — 入口：导入导出页页眉。行为：显示“前往资源站”外链按钮，点击用默认浏览器打开 `https://suzuemoji-share.pages.dev/`；链接失败弹出“前往资源站”警告。证据：`win_frontend/MainWindow.Pages.cs:18-21`、`win_frontend/Desktop/DesktopLinks.cs:9-17`、`win_frontend/Controls/FluentPageHost.xaml.cs:13,139-147`。
- **1.5.4 页面入口条件** — 入口：各页面。行为：设置/相似度/导入导出只有当前在主图库、无写操作、命中 `commands` 时才打开；从托盘打开设置会先强制关闭页面回图库；导入导出的第三方页需要资源页仍为当前页；页面正在阻断式写入时，后退会被拦住。证据：`win_frontend/MainWindow.Settings.cs:28-33`、`win_frontend/MainWindow.Similarity.cs:5-12`、`win_frontend/MainWindow.Pages.cs:13-17,23-26`、`win_frontend/Desktop/DesktopSession.cs:168-173`。

### 1.6 关闭、退出与写入保护

- **1.6.1 关闭主窗口（有托盘）** — 入口：标题栏关闭按钮/Alt+F4。行为：先保存窗口位置、刷新设置；若有待写操作/待保存最近记录则延迟关闭（100ms 定时器重试），否则取消关闭事件并隐藏主窗口到托盘；在退场前取消打印/粘贴交接。证据：`win_frontend/Desktop/DesktopSession.cs:596-634`。
- **1.6.2 关闭主窗口（无托盘）** — 入口：托盘创建失败时。行为：`ShutdownMode=OnMainWindowClose`；最终关闭主窗口即退出应用；若有尚未完成的写入也会先等待。证据：`win_frontend/App.xaml`（`ShutdownMode`）、`win_frontend/Desktop/DesktopSession.cs:596-634`。
- **1.6.3 托盘退出** — 入口：托盘菜单“退出”。行为：刷新位置/设置；图库翻新中则请求取消并等待；有待写操作/窗口被禁用（更新中）时**直接返回**，不会显示提示或自动重试；有未落盘的最近记录时设置 `exitRequested`，写完后退出；正常时 `Application.Current.Shutdown()`。结论：如果用户在一次导入/导出进行中点击“退出”，该次点击可能被忽略，之后需要再点一次。证据：`win_frontend/Desktop/DesktopSession.cs:636-651`。
- **1.6.4 退出时清理** — 入口：应用退出。行为：`MainWindow.Closed` 停止页栈、释放微信对象、释放布局定时器、取消搜索、关闭预览/图库/背景；`App.OnExit` 释放桌面会话（托盘/热键/收件箱等）、保存面板追踪、释放图库锁和单实例互斥量。证据：`win_frontend/MainWindow.xaml.cs:146-160`、`win_frontend/App.xaml.cs:109-118`。
- **1.6.5 更新安装期间的退出** — 入口：设置 → 关于软件 → “重启并安装”。行为：先刷新设置并等待无写入/无最近记录/启动预热完成，禁用窗口并启动更新器；失败恢复窗口；成功退出应用，更新器负责替换程序文件并保留图库。证据：`win_frontend/Desktop/DesktopSession.cs:653-671`、`win_frontend/Runtime/UpdateInstallation.cs:50-90`。


## 2. 主图库

> “主图库”指 `MainWindow.OnGalleryPage`（`Pages.Page is null`）时的 `GalleryPage`。主窗口打开任何页面时图库会被折叠，页面关闭后恢复。

### 2.1 布局、侧栏与分类夹

- **2.1.1 主图库布局** — 入口：主窗口。三栏主布局：左侧分类夹栏（默认宽 128，可拖分隔条）、4px 分隔条、右侧工具栏（高 48，右对齐搜索框）和图库滚动区；底部多选操作条（高 56，默认折叠）；右上角另有通知/操作进度浮层；最顶部 3px 全局进度条。证据：`win_frontend/MainWindow.xaml:25-92`、`win_frontend/MainWindow.xaml:33-80`。
- **2.1.2 侧栏分类列表构建** — 入口：启动、分类变更。顺序固定为“全部表情 → 用户分类夹（按库中顺序）→ 新建分类夹”；“全部表情”显示 home 图标，“新建分类夹”显示 add 图标，用户分类夹默认 folder 图标；分类名优先显示用户命名。证据：`win_frontend/MainWindow.xaml.cs:276-295`、`win_frontend/Controls/CategoryIcon.cs:9-22`。
- **2.1.3 分类夹图标来源** — 入口：侧栏/菜单/分类选择器。优先级：图片图标（`IconPath`，读取缩略图）→ Emoji 文本图标（Segoe UI Emoji）→ 默认 glyph（home/add/folder）；支持导入包带来的文字/图片图标。反馈：无效图片图标视为未设置。证据：`win_frontend/Controls/CategoryIcon.cs:14-22`、`win_frontend/Runtime/LibraryResourceIngest.cs:320-321`、`win_frontend/Runtime/ExchangeV1Archive.cs:55-72`。
- **2.1.4 侧栏列表/图标网格模式** — 入口：双击“全部表情”（左键、非多选）。行为：在列表模式与图标网格模式间切换，状态存 `sidebar_is_grid_mode`；网格模式用 `ResponsiveTilePanel` 自动换行。反馈：刷新侧栏；布局动画可关闭。证据：`win_frontend/MainWindow.xaml.cs:268-274,342-348`、`win_frontend/MainWindow.xaml.cs:283-287`。
- **2.1.5 侧栏宽度** — 入口：拖动分隔条。行为：宽度 60–400；`sidebar_width_list`（默认 140）和 `sidebar_width_grid`（默认 300）分开记忆；列表模式结束拖动时若宽度 <100 吸附到 60，若 100–139 吸附到 140；窗口宽度变化时最大宽度限制为窗口宽 -104；宽度 <100 时自动进入仅图标模式（隐藏文字），网格模式始终仅图标；仅图标时可按设置显示悬浮名称。反馈：拖动结束后保存布局设置。证据：`win_frontend/MainWindow.xaml.cs:96,220-246,230-235,305-325`、`win_frontend/LibrarySnapshot.cs:19-40`。
- **2.1.6 侧栏图标大小/缩放** — 入口：设置 → 个性化 → “列表模式下侧边栏图标大小”（`sidebar_icon_size`，12–40，默认 20）；图标网格模式下在侧栏按 Ctrl+滚轮。行为：网格图标尺寸 `category_grid_icon_size`（20–200，默认 64，步进 10）；保持指针下分类的相对位置并重排；列表模式下滚轮不缩放，只滚动。反馈：实时预览并延迟保存。证据：`win_frontend/SettingsPage.xaml.cs:91`、`win_frontend/MainWindow.xaml.cs:222,248-266`、`win_frontend/Controls/WheelZoom.cs`。
- **2.1.7 分类按钮点击** — 入口：侧栏。普通点击：真实分类夹 → 切换图库到该分类，清空当前选择并取消多选；点击“新建分类夹” → 弹出名称输入；点击“全部表情” → 切回全部。分类多选模式下点击分类只增减选择，不切换图库；全部/新建不参与。证据：`win_frontend/MainWindow.xaml.cs:331-339,505-512`。
- **2.1.8 分类夹右键菜单** — 入口：右键真实分类夹（不能是“全部表情/新建分类夹”，分类多选模式下菜单会被抑制）。菜单顶部显示分类图标和名称（`menu.Heading`）；项顺序：批量选择、（分隔）、重命名、自定义 Emoji 图标、恢复默认图标、（分隔）、导出此分类夹…、（分隔）、删除分类夹。自定义菜单项“导出此分类夹…”立即选目录导出原始文件。证据：`win_frontend/MainWindow.Library.cs:340-380`、`win_frontend/Controls/FluentMenu.cs:45-48,77-98`。
- **2.1.9 新建分类夹** — 入口：点击“新建分类夹”按钮。行为：输入名称对话框（必填、默认焦点、确定/取消）；后端拒绝空名、保留名、重名、“全部/最近/all”等；成功刷新侧栏。失败：弹出名为“新建分类夹”的错误框（标题/错误来自 `RunAction`）。证据：`win_frontend/MainWindow.Library.cs:334-338`、`win_frontend/Runtime/LibraryEdits.cs:130-151`、`win_frontend/Controls/FluentDialog.xaml.cs:69-96`。
- **2.1.10 重命名分类夹** — 入口：分类右键 → 重命名。行为：预填原名；不可清空；新名与原名相同不执行；后端同样校验保留名/重名；若当前正在浏览该分类则切换到新名。证据：`win_frontend/MainWindow.Library.cs:350-356`、`win_frontend/Runtime/LibraryEdits.cs:132-151`。
- **2.1.11 自定义 Emoji 图标/恢复默认图标** — 入口：分类右键。行为：“自定义 Emoji 图标”输入任意文本作为图标，保存为 `icon_path`（实际读为 Emoji）；“恢复默认图标”传空命令清除图标；图片图标则通过表情右键“设为 '<分类>' 的分类夹图标”设置。反馈：失败通过通用错误框。证据：`win_frontend/MainWindow.Library.cs:357-363`、`win_frontend/Runtime/LibraryEdits.cs:158-163`。
- **2.1.12 删除单个分类夹** — 入口：分类右键 → 删除分类夹。行为：弹出“删除确认”，消息“即将删除分类夹：'名称'\n此操作不可逆。”，带勾选框“是否同时彻底删除该分类夹内所含的表情？”；不勾只删除该分类及其成员关系、保留所有图片及其在其他分类的归属；勾选时调用 `remove_category` + `DeleteImages=true`。代码层注意：由于同一图片可属于多个分类，实际只删除**不属于其他分类**的该分类成员；共享图片保留。批次删除不提供附带删图选项。证据：`win_frontend/MainWindow.Library.cs:366-375`、`win_frontend/Runtime/LibraryDeletion.cs:26-37`。
- **2.1.13 分类夹批量选择/批量删除** — 入口：分类右键“批量选择”，或已处于分类多选模式时点分类/“全选”。行为：`selectedCategories` 集合；工具栏按钮文案变“批量删除”；可多选真实分类（不含全部/新建）；“全选”只选已有真实分类；Esc/“退出多选”退出；批量删除需要确认（标题“删除确认”、内容“删除分类夹:\n名称列表”）；只删除分类夹及其成员关系，不删除图片。证据：`win_frontend/MainWindow.xaml.cs:333-335,485-512,494-503`、`win_frontend/MainWindow.Library.cs:413-422`。
- **2.1.14 分类夹拖动排序** — 入口：拖动侧栏分类夹。行为：仅当不忙且不在分类多选模式时可拖；列表/网格使用同一插入指示器（`InsertionCue`）、拖影和边缘自动滚动；放下提交 `category_order`，保存完整分类顺序；拖动“全部表情/新建分类夹”不作为目标槽位。证据：`win_frontend/MainWindow.xaml.cs:384-411`、`win_frontend/MainWindow.Library.cs:382-411`、`win_frontend/Controls/InsertionCue.cs:120-183`。
- **2.1.15 分类夹作为拖入目标** — 入口：把图库表情或外部文件/位图/图片链接拖到侧栏真实分类夹上。行为：真实分类夹作为投放目标；内部图库表情拖到分类时调用 `add`，添加后弹“添加成功 / 已快速添加到分类夹 'X'”（已属于该分类则不执行）；外部文件/链接/位图则导入到该分类（若允许队列）。拖到“全部表情/新建分类夹”或分类栏空白不接收。证据：`win_frontend/MainWindow.Library.cs:292-307,378`、`win_frontend/MainWindow.xaml.cs:276-295`。

### 2.2 搜索与筛选

- **2.2.1 主图库搜索框** — 入口：主工具栏右侧，宽 240，占位符“搜索表情关键词...”。行为：输入后 300ms 防抖；Enter 立即提交；文本为空时右侧按钮显示放大镜并聚焦输入框，有文本时按钮显示关闭叉号、点击清空并重新筛选（输入框清空后结果恢复）；匹配文件名或关键词，忽略大小写（`IndexOf` 序数忽略大小写）并先 `Trim`；搜索框有焦点时不触发图库快捷键；不提供拼音/模糊/分词。反馈：实时筛选图库。证据：`win_frontend/MainWindow.xaml.cs:67,123,441-464`、`win_frontend/Controls/GallerySearchBox.xaml.cs:16-79`、`win_frontend/MainWindow.xaml.cs:455-461`。
- **2.2.2 筛选菜单** — 入口：工具栏“筛选”按钮（图标按钮，点击打开菜单）。菜单项：无关键词、未分类、动图、静态图片；可勾选；同时勾选“动图/静态图片”意味着不限制动画类别；勾选“清除筛选”仅在选项至少选中一项时显示；点击清除会取消所有选项并重新筛选。证据：`win_frontend/MainWindow.xaml.cs:121,165-192`。
- **2.2.3 组合逻辑** — 行为：搜索文本、当前分类、筛选四条件为 AND；分类为空表示全库；无关键词条件为 `string.IsNullOrWhiteSpace(Keywords)`；未分类为 `Categories.Length==0`；动图/静态同时选中时 `animated == still` 为真、不加限制；分类切换不重置搜索和筛选（仅清空选择）；改变筛选或搜索会隐藏悬停预览；搜索/筛选本身不清空多选集（被筛掉的项仍留在选择集合和计数中），切换分类才退出多选。证据：`win_frontend/MainWindow.xaml.cs:447-464`、`win_frontend/MainWindow.Library.cs:247-249`。
- **2.2.4 搜索/筛选的空状态** — 主图库结果为空时没有单独文字提示，显示空网格；筛选和搜索不会自动切换到“全部表情”。证据：`win_frontend/MainWindow.xaml.cs:455-462`。
- **2.2.5 “筛选”入口的可用性** — “筛选”按钮始终存在且可用（不依赖 `commands`）；搜索框始终可用；分类切换/搜索/筛选都会在更新库快照后保留当前条件，除非数据变化导致分类消失。证据：`win_frontend/MainWindow.xaml.cs:115,202-218`。

### 2.3 预览、缩放、滚动

- **2.3.1 图库卡片** — 入口：主图库/快速面板。行为：按缩略图大小虚拟化排列为等宽/等高的列（主图库从左上起，剩余宽度按列分配）；卡片显示 Uniform 缩略图；选中时显示强调色边框和右上角勾选徽章；有悬停/按压动效；不显示文件名或关键词（悬停预览显示）。证据：`win_frontend/VirtualGallery.cs:237-345,407-474`、`win_frontend/Controls/TileColumns.cs`（布局计算）。
- **2.3.2 悬停预览** — 入口：鼠标悬停主图库或快速面板卡片。行为：默认延迟 500ms（`preview_delay`，0–5000）；预览浮窗大小默认 320px（`preview_size`，80–800）；浮窗内容为图片 + “分类夹” + “关键词”；不抢焦点、不可点击；随光标定位并按显示器工作区调整/缩放以适配；鼠标按下、滚动、离开卡片、窗口最小化/禁用等会关闭/不打开；多选模式、图库翻新/排序重写、连续滚动（包括中键自动滚动）期间不弹出；不在前台的主窗口如果仍可见在鼠标下仍可悬停。证据：`win_frontend/PreviewPopup.cs:72-150`、`win_frontend/Controls/StickerPreview.xaml.cs:22-27`、`win_frontend/MainWindow.xaml.cs:126-132`、`win_frontend/Controls/StickerPreview.xaml:5-12`。
- **2.3.3 预览动画** — 行为：GIF 在进程内播放；APNG（包括带 APNG 的 `.png`）和动画 WebP 通过 `preview_animation` 命令调用内置解码器，保留帧延时和循环，预览不改源文件；受各解码器资源预算约束，超出时可能只显示静态首帧；悬停预览使用独立预览通道，不与图库写入共用队列。证据：`win_frontend/Controls/GifPlayback.cs:28-64,89-131`、`win_frontend/Controls/PreviewFrames.cs:38-70`、`win_frontend/Runtime/WindowsLibraryRuntime.cs:18-34`、`win_frontend/LibraryCommandScheduler.cs:15-20`。
- **2.3.4 主图库缩略图缩放** — 入口：在主图库滚动区按住 Ctrl + 滚轮。行为：每次 ±10，缩略图尺寸范围 60–300（设置值本身允许 40–300，但滚轮不会低于 60）；保持指针下的图项纵向位置；改变后立即重排并写入 `thumbnail_size`；不按 Ctrl 时滚轮正常滚动。证据：`win_frontend/VirtualGallery.cs:178-198`、`win_frontend/MainWindow.xaml.cs:126,133`、`win_frontend/Controls/WheelZoom.cs:6-15`、`win_frontend/SettingsPage.xaml.cs:90`、`win_frontend/VirtualGallery.cs:17-22`。
- **2.3.5 侧栏图标网格缩放** — 入口：在侧栏图标网格按 Ctrl+滚轮。行为：`category_grid_icon_size` 20–200，步进 10；持续缩放以当前画面接续并保持指针锚点；分类夹按钮和图标同步缩放；列表模式不响应缩放。证据：`win_frontend/MainWindow.xaml.cs:248-266`、`win_frontend/MainWindow.xaml.cs:268-274`。
- **2.3.6 中键拖动/自动滚动** — 入口：主图库/其他 `FluentScrollViewer` 区域按鼠标中键。行为：中键按住拖动可平滑滚动；单击中键进入自动滚动，鼠标偏离中心控制方向/速度；再次点击、滚轮、Esc、失去捕获、窗口失活会停止；当滚动进行时主图库不显示悬停预览，`MiddleScrollStarted` 会隐藏预览；标题栏悬停会停止滚动；滚动条和内容按帧更新。证据：`win_frontend/Controls/MiddleScroll.cs:40-110`、`win_frontend/Controls/FluentScrollViewer.cs:28-34,98-123`、`win_frontend/MainWindow.xaml.cs:124-125`。
- **2.3.7 平滑滚动与滚动条** — 入口：所有 `FluentScrollViewer`（侧栏、图库、页面、快速面板、结果区）。行为：滚轮/中键共用逐帧像素滚动，保留系统滚轮行数和减少动态效果偏好；纵向滚动条仅在内容溢出时出现，悬停/拖动提高对比度；主图库和侧栏滚动时清空悬停预览；快速面板/结果区复用同一滚动组件。证据：`win_frontend/Controls/FluentScrollViewer.cs:24-123`、`win_frontend/Controls/FluentScroll.xaml`、`win_frontend/MainWindow.xaml:41-44,61-65`。
- **2.3.8 大图库虚拟化与缩略图缓存（后台）** — 入口：图库滚动/缩放。行为：只创建视口附近卡片的控件和缩略图，缩略图后台解码、按尺寸缓存（最近 112 张、8 MiB 预算），滚动/缩放时取消过期请求；不一次性创建整库卡片。证据：`win_frontend/VirtualGallery.cs:237-345,476-521,571-625`、`win_frontend/Controls/PreviewFrames.cs`、`win_frontend/VirtualGallery.cs:571-625`。


### 2.4 点击、选择、右键菜单、删除与导出

- **2.4.1 卡片点击与修饰键** — 入口：主图库卡片。行为：非多选状态普通点击 → `StickerActivated`（复制/发送，见 2.7）；按 Ctrl 点击切换该卡片选择并进入多选；按 Shift 点击从上一个锚点到当前卡片做区间选择（首次进入多选并选中当前）；Ctrl+Shift 可叠加区间；多选状态下普通点击切换；在分类多选模式下点击图片不处理。证据：`win_frontend/MainWindow.xaml.cs:514-537`、`win_frontend/MainWindow.Library.cs:46-62`。
- **2.4.2 进入/退出多选** — 入口：工具栏“批量选择”按钮（可通过 `show_multi_select_button` 隐藏），或卡片右键“批量选择...”，或 Ctrl/Shift 点击。行为：显示底部操作条“已选择 N 项”、“全选”、“批量操作”、“退出多选”；多选期间隐藏悬停预览；底部按钮初始禁用直到选中；退出/进入会清空选择、分类选择和锚点。证据：`win_frontend/MainWindow.xaml:68-79`、`win_frontend/MainWindow.xaml.cs:112-114,466-492`。
- **2.4.3 全选/全选分类/批量操作** — 入口：多选操作条。行为：“全选”在图库多选时选中当前筛选结果的全部项；在分类多选时选中全部已有分类（不含全部/新建）；显示计数；选中数 0 时“批量操作/批量删除”禁用；“批量操作”打开针对多选项的上下文菜单（与卡片右键同一套项）；分类模式显示“批量删除”。证据：`win_frontend/MainWindow.xaml.cs:485-503`、`win_frontend/MainWindow.Library.cs:48-55`。
- **2.4.4 多选快捷键** — 入口：主图库。行为：`Esc` 退出多选；`Ctrl+A` 仅在多选状态下、且焦点不在搜索框时全选当前图库结果；`Delete` 删除选中的图片（或分类），仅图库页、不忙、且已选中时；`Ctrl+V` 在未聚焦搜索框时导入剪贴板；多选模式下 Ctrl/Shift 点击行为见 2.4.1。证据：`win_frontend/MainWindow.xaml.cs:137-145`、`win_frontend/MainWindow.Library.cs:75-89`。
- **2.4.5 卡片/多选右键菜单** — 入口：右键卡片（多选时作用于当前选中集合；否则作用于右键那张）；底部“批量操作”作用于当前选中。行为与项顺序：
  - 顶部“添加到分类夹”二级菜单：列出当前分类之外的全部用户分类；选中目标后执行 `add`（只增加归属）。
  - 若当前在图库的某个分类夹视图：增加“移动到分类夹”二级菜单（`move`：移出当前分类并加入目标）、仅单张时增加“设为 '<当前分类>' 的分类夹图标”（`category_icon`）、“从分类夹 '<当前分类>' 移出”（`remove`）。证据：`win_frontend/MainWindow.Library.cs:431-451`。
  - 关键词：单张且非多选时显示“设置/修改关键词...”、“批量选择...”；多选时显示“批量添加关键词...”“批量移除关键词...”。证据：`win_frontend/MainWindow.Library.cs:454-468`。
  - 排序：“移到最前”“移到最后”，单张/多选都提供。证据：`win_frontend/MainWindow.Library.cs:469-470`。
  - “彻底删除此表情”（单张）/“批量删除”（多选）、“导出...”。证据：`win_frontend/MainWindow.Library.cs:471-473`。
  - 单张时最后增加“在资源管理器中显示”“复制文件路径”；多选不显示这两项。证据：`win_frontend/MainWindow.Library.cs:474-483`。
  - 菜单项的子菜单文字使用分类图标；分类选择/新建分类不在此菜单；预选/选择状态变化时菜单重建。证据：`win_frontend/MainWindow.Library.cs:432-443`、`win_frontend/Controls/FluentMenu.cs:68-98`。
- **2.4.6 删除及确认** — 入口：右键“彻底删除此表情”/“批量删除”、Delete 键。行为：弹出确认“确认删除 / 确定要彻底删除这 N 张表情吗？”；确认后执行 `delete`；成功从图库、所有分类、关键词、排序、最近、导入索引中清除并永久删除文件（先改名暂存，提交索引后再删除暂存，不是 Windows 回收站）；失败项显示警告，部分失败仍保留成功部分。证据：`win_frontend/MainWindow.Library.cs:493-498`、`win_frontend/Runtime/LibraryDeletion.cs:15-171`、`win_frontend/Runtime/LibraryDeletion.cs:63-65`。
- **2.4.7 原始文件导出** — 入口：单张/多选右键“导出...”、分类右键“导出此分类夹...”。行为：选目录（必须选图库以外），将原始文件按字节复制；目标已有同名时自动加 `_1`、`_2` 后缀、不覆盖；完成后弹“导出完成 / 成功导出 N 张表情”；不支持中途取消（没有取消按钮），过程中主界面禁用并显示顶部忙碌条。失败：`RunAction` 捕获错误弹窗并取消导入预览/等待？这里仅显示错误。证据：`win_frontend/MainWindow.Library.cs:500-507`、`win_frontend/Runtime/LibraryFileExport.cs:10-41`、`win_frontend/LibraryCommands.cs:142-146`。
- **2.4.8 在资源管理器中显示/复制文件路径** — 入口：单张右键。行为：“在资源管理器中显示”调用 `explorer.exe /select,"路径"`，失败弹错误；“复制文件路径”写入系统剪贴板，失败弹“复制失败 / 无法复制文件路径”；复制成功**没有**成功提示。证据：`win_frontend/MainWindow.Library.cs:476-482,487-491`。
- **2.4.9 操作反馈统一规则** — 入口：所有图库写操作。行为：非后台操作开始时通常禁用 `PageArea` 并显示顶部忙碌条（重排、创建/删除分类、添加/移出、导入使用卡片/动画或内联提示）；有进度标题时显示右上角 `OperationProgress`；操作报错通过 `RunAction` 捕获并弹通用错误（重排/内联选项使用 `InlineNotice`）；结果有 `Warnings` 或 `Failed>0` 时先弹“部分文件处理失败”警告；成功/失败会重新接受图库快照并保留选择（如适用）。证据：`win_frontend/MainWindow.Library.cs:92-185`、`win_frontend/MainWindow.Library.cs:187-253`。

### 2.5 拖拽、排序与拖入

- **2.5.1 从图库拖出文件** — 入口：拖动主图库或快速面板卡片。行为：超过系统拖动阈值后，使用独立无焦点拖影窗口跟随光标，数据对象包含 `CF_HDROP` 文件列表（必要时附内部图库拖拽格式）；外部文件管理器/聊天软件可直接接收该文件。翻新期间拖出的路径会临时复制一份稳定快照，避免翻新切换目录后目标打不开；失败则返回 null。证据：`win_frontend/VirtualGallery.cs:442-450`、`win_frontend/Desktop/DragPreview.cs:38-107`、`win_frontend/Desktop/DesktopSession.cs:428-437`、`win_frontend/Desktop/DesktopSession.cs:353-366`。
- **2.5.2 拖入主图库/分类夹** — 入口：把文件、目录、浏览器图片/图片直链、位图、微信微信标准载荷或内部图库图片拖到主图库；或拖到侧栏分类夹。行为：
  - 主图库区域：外部文件/目录/链接/位图按当前分类导入；内部图片拖到主图库不导出，而是走图库排序（2.5.3）。证据：`win_frontend/MainWindow.Library.cs:268-324`、`win_frontend/MainWindow.Library.cs:63-75`。
  - 真实分类夹：外部文件/目录/链接/位图按该分类导入；内部图片执行 `add` 添加到该分类，不改变源文件/其他分类；同一图库图片已属于该分类则静默跳过；成功显示“添加成功”。证据：`win_frontend/MainWindow.Library.cs:271-307`。
  - 只接受 `DragDropEffects.Copy`；正在忙或不允许导入时显示禁止效果且不导入；内部拖拽格式 `SuzuEmojy.Windows.GalleryItem` 与外部文件可区分；位图拖入用临时 PNG 文件走导入流程。证据：`win_frontend/MainWindow.Library.cs:275-323`。
- **2.5.3 图库内图片排序（拖动）** — 入口：在主图库拖动图片（不忙且非多选时）。行为：按拖放位置在目标卡片前/后插入，显示强调色插入线；拖到视口上下边缘会自动滚动，指针静止也持续，松手使用滚动后的真实落点；在筛选/分类视图的可见子集中拖动时，后端按全库顺序将源图片移到目标锚点前/后，其他未显示图片相对顺序保持；交换按钮/卡片会播放重排动画。若目标位置在全库顺序中本来已满足，则不写入。证据：`win_frontend/VirtualGallery.cs:204-222`、`win_frontend/MainWindow.Library.cs:63-72`、`win_frontend/Controls/InsertionCue.cs:24-40,105-183`、`win_frontend/Runtime/LibraryEdits.cs:263-290`、`win_frontend/LibraryEditPreview.cs:87-116`。
- **2.5.4 分类夹拖动排序** — 入口：拖动侧栏分类夹。行为：按分类按钮前后插入，带拖影和插入线；边缘自动滚动；不忙、非分类多选时可拖；drop 时提交完整分类名称顺序（`category_order`），若有任何变化则保存；不接受拖到“全部表情/新建分类夹”。证据：`win_frontend/MainWindow.Library.cs:384-411`、`win_frontend/Controls/InsertionCue.cs:43-84`。
- **2.5.5 排列边缘自动滚动与插入提示（共享）** — 入口：图片/分类夹内部拖动。行为：`ReorderAutoScroll` 根据指针在视口边缘的位置持续滚动；`InsertionCue` 统一计算最近插入槽并在滚动后重新计算；离开/重置/隐藏/卸载时停止；只对合法内部拖拽生效，不影响外部文件拖入。证据：`win_frontend/Controls/ReorderAutoScroll.cs`、`win_frontend/Controls/InsertionCue.cs:120-214`。
- **2.5.6 右键排序（最前/最后）与多选** — 入口：卡片右键。行为：单张可移到最前/最后；多选按相对顺序整体移到最前/最后，不改变选中项之间的相对次序；同样走 optimistic 预览与 `order_edge` 持久化。证据：`win_frontend/MainWindow.Library.cs:469-470`、`win_frontend/Runtime/LibraryEdits.cs:277-290`、`win_frontend/LibraryEditPreview.cs:132-141`。
- **2.5.7 排序持久化与新导入位置** — 入口：排序完成。行为：全库顺序写入 `order.db` 的 `item_orders` 并镜像 `order.json`；新导入项（`Promote` 导入）会按导入顺序插到全部现有项之前；未记录在排序索引中的文件在读取快照时先按文件名排序然后接上已排序项。证据：`win_frontend/Runtime/LibraryEdits.cs:263-290`、`win_frontend/Runtime/LibraryResourceIngest.cs:208-214`、`win_frontend/Runtime/LibrarySnapshotReader.cs:95-112`。
- **2.5.8 快速面板不提供内部排序** — 入口：快速面板。行为：快速面板只做外部文件拖出；没有重排/拖到分类的插入逻辑（它复用同一个 `VirtualGallery`，但构造时未启用重排）。证据：`win_frontend/QuickPanel.xaml.cs:36-37`、`win_frontend/VirtualGallery.cs:204-222`、`win_frontend/VirtualGallery.cs:442-450`。

### 2.6 关键词、分类图标与自动归类

- **2.6.1 单张关键词编辑** — 入口：单张右键“设置/修改关键词...”。行为：预填当前关键词；输入框允许为空；提示“输入关键词 (多个词用空格隔开):”；确定后执行 `tags`，把整段文本（去掉首尾空白）写入 `keywords`；取消不改。证据：`win_frontend/MainWindow.Library.cs:454-462`、`win_frontend/Runtime/LibraryEdits.cs:220-248`、`win_frontend/Controls/FluentDialog.xaml.cs:69-96`。
- **2.6.2 批量添加/移除关键词** — 入口：多选右键。行为：“批量添加关键词...”将输入按空格拆词，与每个图片现有词合并去重（保持原有词的先后）；“批量移除关键词...”减去输入词；“添加/移除”只影响词项；两者使用允许空白的对话框；结果写入 `metadata.db` 并镜像 `metadata.json`。证据：`win_frontend/MainWindow.Library.cs:464-468`、`win_frontend/Runtime/LibraryEdits.cs:220-251`。
- **2.6.3 关键词在搜索/预览中的显示** — 行为：主图库搜索匹配文件名或 `Keywords` 子串；筛选“无关键词”使用去空白判断；悬停预览显示“关键词”文本；空值显示“无”；快捷面板只按 `Keywords` 子串查询。证据：`win_frontend/MainWindow.xaml.cs:455-461`、`win_frontend/QuickPanelResults.cs:27-32`、`win_frontend/Controls/StickerPreview.xaml.cs:24-25`。
- **2.6.4 旧 `tags` 字段** — 状态：`image_metadata` 表包含 `tags` 列，`LibraryEdits` 的 `tags/add_tags/remove_tags` 只读写 `keywords`，UI 不提供独立 tags 编辑；旧 `tags` 内容在导入时保留/不展示。证据：`win_frontend/Runtime/LibraryEdits.cs:58-65,220-248`、`win_frontend/Runtime/LibraryResourceIngest.cs:168-181`。该项为**需确认是否要在 WinUI 中恢复独立标签**。
- **2.6.5 设为分类夹图标** — 入口：当前分类夹视图内单张右键“设为 '<分类>' 的分类夹图标”。行为：把该图片的文件名写入分类 `icon_path`；只对单张、当前分类视图提供；分类有合法图片图标后侧栏显示该图。证据：`win_frontend/MainWindow.Library.cs:448-450`、`win_frontend/Runtime/LibraryEdits.cs:158-163`、`win_frontend/Controls/CategoryIcon.cs:14-22`。
- **2.6.6 导入时自动补分类图标** — 入口：普通图片/目录导入、QQ 导入、TG 入库、微信导入。行为：这些走 `Promote=true` 的 `LibraryResourceIngest`；导入计划中的分类没有有效图标时，把第一张处理到该分类的图片名作为图标；已有合法图标不覆盖。ZIP 资源包导入（`Promote=false`）只使用包内显式图标，不自动用第一张图。证据：`win_frontend/Runtime/LibraryResourceIngest.cs:88-135,138-194`、`win_frontend/Runtime/ExchangeV1Import.cs:37-58`。
- **2.6.7 关键词/分类/排序的存储** — 行为：分类、成员关系、图片关键词、排序、最近历史分别使用 `categories.db`、`metadata.db`、`order.db`、`recent.db`，并同时维护 JSON 镜像（`categories.json`、`category_icons.json`、`metadata.json`、`order.json`、`recent.json`）；写入使用编辑日志恢复机制。证据：`win_frontend/Runtime/LibraryEdits.cs:58-65,92-218,220-248,263-290`、`win_frontend/Runtime/LibrarySnapshotReader.cs:20-67,114-160`。

### 2.7 发送、复制与自动粘贴

- **2.7.1 主面板点击发送** — 入口：主图库卡片单击（非多选）。行为：触发 `StickerActivated`，由 `DesktopSession.CopySticker` 执行；若主面板正在退场则忽略；先取消上一次未完成的发送交接，固定本次目标窗口，准备剪贴板内容，成功后按设置自动粘贴或只复制。证据：`win_frontend/MainWindow.xaml.cs:514-536`、`win_frontend/Desktop/DesktopSession.cs:419-513`。
- **2.7.2 剪贴板内容** — 入口：每次发送/复制。行为：剪贴板同时放入 `CF_HDROP` 文件列表（原图或转码后的临时文件）和 `CF_DIBV5` 位图兜底（从文件解码，最多 2048 像素）；剪贴板所有者是桌面会话，不是可替换的快速面板；遇到剪贴板被占用重试至多 4 次，若期间剪贴板序列被其他程序更新则判为 `Superseded` 并放弃粘贴；复制失败时，若用户正在面板内操作则弹“无法复制图片，请检查文件后重试。”。证据：`win_frontend/Desktop/FileClipboard.cs:17-50`、`win_frontend/Desktop/StickerSendMedia.cs:16-50`、`win_frontend/Desktop/DesktopSession.cs:439-486`。
- **2.7.3 发送时静态图转 GIF** — 入口：设置 → 高级设置 → “发送时将静态图转为GIF”（`convert_static_to_gif`，默认开）。行为：发送 `.png/.jpg/.jpeg/.webp` 等**静态**图时先生成单帧 GIF（缓存位于 `data/cache/gif_output`）再放入剪贴板；GIF、APNG、动态 WebP 保持原文件；转换失败会记录并回退原图；设置变化会重建发送媒体准备器。证据：`win_frontend/Desktop/StickerSendMedia.cs:16-50`、`win_frontend/Desktop/DesktopSession.cs:77-80,158-162`、`win_frontend/Runtime/StaticGifCache.cs`（调用 `TryPrepare`）。
- **2.7.4 粘贴目标捕获** — 入口：热键/托盘/点击面板。行为：热键和快速面板唤醒时先捕获当前前台窗口（排除本进程、不可见、最小化、系统 shell 类窗口等）；主面板普通点击时，若前台是主面板则使用“最近一次外部输入窗口”作为目标，否则使用当前捕获；`WindowApplied` 观察前台变化以更新最近目标；目标包括窗口句柄、线程/进程身份、最初聚焦的子控件。证据：`win_frontend/Desktop/DesktopSession.cs:296-335,419-450`、`win_frontend/Desktop/AutoPaste.cs:39-53`、`win_frontend/Desktop/WindowsInput.cs:10-53`。
- **2.7.5 自动粘贴的条件/时序** — 入口：点击发送后自动尝试。行为：剪贴板写入序列必须未变、目标进程不是本进程、源面板属于本进程；若当前前台不是目标，会用 `SetForegroundWindow`/附加输入线程尝试还原；等待目标窗口及其焦点控件稳定；修饰键（Ctrl/Alt/Shift/Win）仍按下时不发送；最多等待 800ms，焦点稳定 60ms 后才发送；若目标窗口/控件/前台范围/剪贴板发生变化则跳过；只发送一次 Ctrl+V（SendInput），若只发出部分按键会补发释放；成功即等待下一次操作。证据：`win_frontend/Desktop/AutoPaste.cs:26-165`、`win_frontend/Desktop/WindowsInput.cs:121-132`。
- **2.7.6 粘贴失败/跳过反馈** — 入口：发送后。行为：`Skip` 时若在面板内显示托盘气泡“未自动粘贴 / 未能自动粘贴，请返回目标窗口手动粘贴。”；若目标存在但无法自动粘贴同样走此气泡；无目标则静默只复制；剪贴板被其他程序覆盖或复制失败只记录/弹错误；主面板内成功复制会显示 4 秒内联提示“已复制表情 / 可使用 Ctrl+V 粘贴。”，快速面板不显示该提示。证据：`win_frontend/Desktop/DesktopSession.cs:476-512`、`win_frontend/Desktop/DesktopSession.cs:530-537`、`win_frontend/Desktop/TrayIcon.cs:103-104`、`win_frontend/Controls/InlineNotice.xaml.cs:26-33`。
- **2.7.7 粘贴后隐藏/保持面板** — 入口：`hide_main_after_paste`（默认关，设置 → 窗口设置）、快速面板固定行为。行为：主面板仅在成功复制、目标就是本次面板、面板可见且（托盘或热键可用）时，按设置决定是否隐藏；主面板未隐藏时保持显示并继续接受下一次点击，期间接收最前目标；快速面板成功复制后隐藏（发送后等待其激活/关闭交接）；隐藏前会保存位置；如果主面板在等待粘贴，可用“ParkForPaste”临时让出/隐藏并在粘贴结束后恢复而不抢焦点。证据：`win_frontend/Desktop/DesktopSession.cs:419-420,492-509,539-552`、`win_frontend/Desktop/PanelWindowLifecycle.cs:156-161`。
- **2.7.8 最近使用记录** — 入口：每次成功复制/发送。行为：复制成功后把表情移到最近使用首位；记录通过 `recent` 命令写入 `recent.db/json`，并按 `recent_limit`（1–999，默认 30）截断；记录在后台等待持久化，退出时若有未完成记录会推迟退出直到写完；窗口/面板关闭不会清空显存最近列表。证据：`win_frontend/Desktop/DesktopSession.cs:488-528`、`win_frontend/MainWindow.Library.cs:33-44`、`win_frontend/Runtime/LibraryEdits.cs:296-340`、`win_frontend/QuickPanelResults.cs:15-39`。
- **2.7.9 目标在复制期间变化** — 入口：复制中切换窗口/剪贴板被改写。行为：若剪贴板序列变化、前台进入非目标窗口、目标窗口关闭/变成不可粘贴、焦点转到其他控件或修饰键未释放，则不发送自动粘贴而是只保留剪贴板；连续点击会取消前一次发送交接，重新捕获目标。证据：`win_frontend/Desktop/AutoPaste.cs:106-158`、`win_frontend/Desktop/DesktopSession.cs:539-552`。
- **2.7.10 系统 shell/资源管理器排除** — 入口：前台目标判断。行为：资源管理器（`CabinetWClass`/`ExploreWClass`）、桌面（`Progman`/`WorkerW`）、任务栏（`Shell_TrayWnd`/`Shell_SecondaryTrayWnd`）等 shell 类窗口不被视为粘贴目标，避免把 Ctrl+V 发给资源管理器/桌面/任务栏。证据：`win_frontend/Desktop/WindowsInput.cs:10-46`。

## 3. 快捷面板（Quick Panel）

- **3.1 打开/关闭** — 入口：默认 `Alt+2`；设置→高级设置→快速面板快捷键。行为：首次打开时创建；可重复使用同一个 HWND；再次按热键在可见时关闭；监听失焦自动关闭、Esc 关闭、Alt+F4 关闭（只关闭面板，不销毁 HWND）；`Dismiss` 播放退场后隐藏，不清空最近数据；主面板显示时互斥关闭快速面板；显示位置在鼠标旁并由工作区和 DPI 计算（默认在光标右下 10px，越界则放左上）。反馈：无 toast。证据：`win_frontend/QuickPanel.xaml.cs:42-62,57-62`、`win_frontend/Desktop/DesktopSession.cs:317-366,373-378,587-594`、`win_frontend/Desktop/CursorPlacement.cs:12-37`。
- **3.2 尺寸/外观** — 入口：设置→窗口设置→快速面板宽度/高度（`quick_panel_width` 250–800 默认 360，`quick_panel_height` 150–1000 默认 480）；字号/主题/背景随设置刷新。行为：固定大小、无系统标题栏、无任务栏按钮、始终置顶、圆角 8、边框与主题一致、背景图裁到 7px 圆角；尺寸变更在设置保存后刷新；不使用主窗口最小尺寸约束。证据：`win_frontend/QuickPanel.xaml:1-37`、`win_frontend/QuickPanel.xaml.cs:74,85-93`、`win_frontend/Controls/WallpaperSurface.xaml.cs:29-37`。
- **3.3 搜索框与结果** — 入口：面板顶部搜索框。行为：占位符“搜索关键词...”；150ms 防抖；Enter 立即查询；`separateActions=true` 时搜索框有独立搜索按钮与清除按钮；文本为空时显示最近使用记录，搜索时**只对 `Keywords` 做大小写不敏感子串匹配**（不匹配文件名），最多显示 30 个；结果为空显示“暂无最近使用记录”（空搜索）或“没有找到匹配的表情”（有搜索文本）；每次热键唤醒重置搜索；库快照更新后刷新结果但不强行清空当前搜索（除唤醒重置）。证据：`win_frontend/QuickPanel.xaml.cs:30,41,64-70,76-83,95-118`、`win_frontend/QuickPanelResults.cs:27-32`。
- **3.4 最近使用** — 入口：空搜索时的结果列表。行为：从持久化 `recent` + 本次会话记录构建；按最近使用排序、去重、只保留仍存在于图库的记录，取 `recent_limit` 条；最近记录在搜索无文本时显示，不提供收藏。证据：`win_frontend/QuickPanelResults.cs:7-39`、`win_frontend/MainWindow.Library.cs:33-44`。
- **3.5 点击发送/关闭** — 入口：点击卡片。行为：发送并关闭面板；使用本次热键捕获的目标窗口，不使用主面板的最后目标；若面板不在前台/没有本次唤醒则不交回粘贴目标；发送流程与主面板共用（文件 + 位图兜底、静态转 GIF、剪贴板序列检查、自动粘贴）。证据：`win_frontend/QuickPanel.xaml.cs:36-37`、`win_frontend/Desktop/DesktopSession.cs:353-360,439-513`。
- **3.6 缩略图大小** — 入口：在快速面板 Ctrl+滚轮。行为：独立键 `quick_panel_thumbnail_size`（40–200，默认 72，步进 6）；缩放不清空搜索、不影响主图库 `thumbnail_size`；底部缩放变化经 `ThumbnailSizeChanged` 写布局设置并延迟保存。**该项在设置页没有输入框**。证据：`win_frontend/QuickPanel.xaml.cs:13,36-40,74`、`win_frontend/MainWindow.Settings.cs:25-26`、`win_frontend/VirtualGallery.cs:17-22,193-198`。
- **3.7 预览与拖出** — 入口：悬停/拖出卡片。行为：复用主窗口的 `PreviewPopup`（延迟/大小来自设置，预览内容包含分类/keywords，动画支持同 2.3.3）；快速面板卡片可拖出为文件；未启用图库排序、无多选、无右键菜单。证据：`win_frontend/QuickPanel.xaml.cs:26-45`、`win_frontend/Desktop/DesktopSession.cs:353-366`、`win_frontend/PreviewPopup.cs:27-70`。
- **3.8 与设置/图库的联动** — 入口：设置修改、图库导入/删除、主题/背景/字体修改。行为：`DesktopSession.RefreshLibrary` 在快照变化时刷新 `QuickPanelResults`，如果快速面板存在则刷新其外观/尺寸/缩略图；设置保存后也会刷新；若已隐藏但未销毁则也会在下次显示前准备；当面板正处于退场时不打断。证据：`win_frontend/Desktop/DesktopSession.cs:152-166`、`win_frontend/QuickPanel.xaml.cs:72-83`。
- **3.9 启动激活** — 入口：热键显示。行为：面板以透明窗口准备并等待激活确认，只有确认前台后才聚焦搜索框；激活失败则隐藏不显示；透明层/输入拦截等见面板生命周期；如果 HWND 无法安全恢复则重建，失败发托盘通知。证据：`win_frontend/Desktop/DesktopSession.cs:337-351,380-417`、`win_frontend/Controls/PanelWindowLifecycle.cs:64-116`。


### 2.8 图片导入、剪贴板、URL、收件箱与导入队列

- **2.8.1 导入格式** — 入口：所有图片导入入口。支持 `.png`、`.apng`、`.jpg`、`.jpeg`、`.gif`、`.webp`、`.webm`、`.tgs`；文件对话框的过滤器为这些后缀加“所有文件|*.*”。证据：`win_frontend/ImportFormats.cs:5-8`、`win_frontend/Runtime/LocalFolderImport.cs:15-19`。
- **2.8.2 导入图片（文件选择）** — 入口：导入导出页“导入图片”（`PickImportFiles`）、或主图库拖入文件。行为：多选文件对话框；默认导入到当前分类夹；确认后进入公共导入队列；清空结果/错误反馈见 2.8.9。证据：`win_frontend/MainWindow.Pages.cs:67-76`、`win_frontend/MainWindow.Library.cs:509-514`。
- **2.8.3 导入目录** — 入口：导入导出页“导入目录”、或拖入目录。行为：选择目录后按目录自动分类规则（2.8.7）扫描并导入；扫描阶段显示已遍历目录/已发现图片；完成后弹出“目录导入完成”字段汇总。证据：`win_frontend/MainWindow.Pages.cs:78-82`、`win_frontend/MainWindow.Library.cs:614-643`、`win_frontend/Runtime/LocalFolderImport.cs:28-99`。
- **2.8.4 剪贴板导入（Ctrl+V）** — 入口：主图库页按 Ctrl+V（焦点必须在图库/窗口而非搜索框）。优先级：`CF_HDROP` 文件/目录 → 图片链接（先 HTML 中的 `<img src>`，否则剪贴板的 UnicodeText/Text 纯文本 HTTP(S)）→ 剪贴板位图；位图会先编码为临时 PNG 再入队，临时文件在完成后删除。搜索框聚焦时 Ctrl+V 按普通文本粘贴处理。证据：`win_frontend/MainWindow.Library.cs:77-82,650-699`、`win_frontend/ClipboardImageSource.cs:30-89`。
- **2.8.5 拖入文件/链接/位图/浏览器图片** — 入口：拖到主图库或侧栏分类夹。行为：内部图库拖拽格式单独处理；外部载荷支持 `FileDrop`、HTML/URI 列表/URL 文本、`Bitmap`；同时收到文件和链接时会全部加入导入队列；浏览器 HTML 中有图片 `src` 时优先该图片地址而不是页面地址；拖放效果只允许 Copy。证据：`win_frontend/MainWindow.Library.cs:268-332`、`win_frontend/ClipboardImageSource.cs:30-49`。
- **2.8.6 网络图片 URL 下载（隐式入口）** — 入口：仅剪贴板/拖入携带 HTTP(S) 链接；**没有 URL 输入对话框**。行为：只接受 http/https、无用户信息、无空白/控制字符/反斜杠、长度 ≤8192；HTTP 客户端不自动重定向，自己最多跟 10 次重定向；总超时 45 秒；最大 64 MiB；响应 MIME 必须为 `image/*` 或最终路径后缀在支持列表，或 MIME 为 `video/webm`，否则报“该链接不是有效的图片资源。”；内容长度/实际下载长度不一致报“图片没有下载完整。”/“图片超过可下载的大小限制。”；最终按文件签名识别格式（WebM/TGS/其他），交给普通图片清洗/查重，APNG 直链会转多帧 GIF，不会先拍平。失败标题“下载失败”。证据：`win_frontend/Runtime/LinkedImageImport.cs:10-117`、`win_frontend/MainWindow.Library.cs:516-573`。
- **2.8.7 按目录自动归类** — 入口：拖入目录/“导入目录”。行为：每个根目录的文件归到以根目录名为名的分类（若名称非法/保留/为“全部/最近/all”则回退到传入的目标分类）；根目录的直接子目录各自成为同名分类；嵌套子目录继承其父级（顶层子目录）的分类；扫描按自然排序，跳过重解析点，去重同一路径/同分类；统计扫描文件数、图片数、非图片数、子目录数、最多 10 条错误。目标分类默认来自当前图库视图；拖到分类夹时使用该分类。证据：`win_frontend/Runtime/LocalFolderImport.cs:28-99`、`win_frontend/Runtime/LocalFolderImport.cs:21-26,101-120`。
- **2.8.8 静态图清洗/缩放、动图与转码** — 入口：所有本地/URL/微信/QQ/TG 入库（ZIP 资源包与局域网同步走协议身份，不套用本地缩放）。行为：本地导入静态图长边 >720 时等比缩小，不放大；另存为清洁 PNG（去除 EXIF/文本块/色彩配置）；GIF 多帧直接复制原字节；单帧 GIF 会解码为静态图并以 PNG 入库但保留原始文件身份用于查重；APNG（含带 APNG 的 `.png`）转为 GIF；静态 WebP/JPEG/BMP/TIFF 等转为 PNG；动画 WebP 转 GIF；WebM/TGS 依赖 FFmpeg/Lottie 原生库转码，失败则该项失败；源文件不被删除。证据：`win_frontend/Runtime/LocalImageImport.cs:16-100,173-284`、`win_frontend/Runtime/ImportImageSize.cs:7-23`、`win_frontend/Runtime/LocalImageImport.cs:131-168`。
- **2.8.9 导入去重与合并** — 入口：所有导入。行为：按内容身份查找同名/同内容已有图片：静态图为 PNG RGBA 像素 MD5（`p:` 键）、动画 GIF 为文件 MD5（`f:` 键）；还会做 GIF 尾部内容匹配和“发送身份”匹配；重复时合并到现有图片、并入关键词/目标分类、不覆盖原文件；不按感知相似度合并；导入统计的 `Skipped` 计重复数。证据：`win_frontend/Runtime/LibraryResourceIngest.cs:138-195,235-265`、`win_frontend/Runtime/LibraryContentMatch.cs`、`win_frontend/Runtime/GifContentMatch.cs`、`win_frontend/Runtime/SentImageMatch.cs`。
- **2.8.10 导入队列、取消与等待反馈** — 入口：手动导入（文件、目录、链接、剪贴板、拖入、微信私有拖拽）。行为：`ImportQueue` FIFO 排队；有任务时导航回图库；导入期间可继续提交（分类在提交时固定）；任务开始时显示右上角非模态 `OperationProgress`，标题“正在导入/正在下载”，目录扫描显示“正在扫描目录…”；有等待任务时显示“等待中的任务：N”和“已加入导入队列”提示；取消按钮取消当前任务（在清洗/移动等安全边界停止），已入库的图片保留，后续队列继续；ZIP 资源包和 TG 批量**不走这个图片队列**，ZIP 不可中途取消。证据：`win_frontend/ImportQueue.cs:7-49`、`win_frontend/MainWindow.Library.cs:519-573`、`win_frontend/Controls/OperationProgress.xaml.cs:38-82`。
- **2.8.11 导入结果反馈** — 入口：导入完成后。行为：
  - 当前任务被取消：`导入已取消` / “已完成的图片已保留\n成功导入 x 张，跳过 y 张，失败 z 张。”。
  - 目录导入有 `FolderStats`：弹出“目录导入完成”对话框，列出目录、扫描总数、图片数、成功、重复、解析失败、忽略非图片、扫描子目录、最多 10 条问题及“另有 N 条错误”；即使有失败项也走这个汇总对话框。
  - 无目录或无统计时的失败/警告：`部分文件处理失败`（警告列表或“失败 N 项”）；文件/批量文件类命令错误用图库内 `InlineNotice`，带目录的错误用对话框。
  - 批量成功：`导入完成` + “成功导入 x 张，跳过 y 张，失败 z 张。”并右滑进入；单张成功：“成功添加了 N 个表情包”；单张因重复被跳过：“该图片已存在，已跳过保存”。证据：`win_frontend/MainWindow.Library.cs:568-643`、`win_frontend/Controls/InlineNotice.xaml.cs:32-57`。
- **2.8.12 收件箱自动导入** — 入口：把文件放入 `data/inbox`（没有 UI 入口/设置）。行为：启动维护完成后每 2 秒轮询；只处理支持的图片后缀，忽略重解析点；文件大小/修改时间连续 1 秒不变才处理；用 `FileShare.Read` 探测是否存在写入者；一次最多 64 个；新文件先改名移入 `.processing` 再处理；成功/重复后删除暂存源文件，清洗失败者移到 `.processing`/`failed`；失败后 12 秒重试窗口；不应用当前图库分类，不抢焦点、不重置滚动；主窗口隐藏仍运行，但主窗口可见且不处在图库页、正在中键自动滚动、库忙或导入忙时本轮跳过；不按旧版 7 天规则自动删除 `failed`；成功在库页显示“收件箱自动导入完成 / 成功添加 N 个表情包”，错误只 Trace。证据：`win_frontend/Desktop/InboxMonitor.cs:20-130`、`win_frontend/Runtime/InboxLibraryImport.cs:15-96`、`win_frontend/MainWindow.Library.cs:575-585`、`win_frontend/Desktop/DesktopSession.cs:215-259`。
- **2.8.13 导入后图库刷新** — 入口：导入成功或部分成功。行为：接受新的库快照、刷新缩略图/分类/选择，取消/错误不破坏已成功的图片；导入使新图片出现在排序前端（Promote）；新增分类显示在侧栏并可能有到达动画；导入索引在后台增量/预热，避免下次启动重新扫描。证据：`win_frontend/MainWindow.Library.cs:526-573`、`win_frontend/Runtime/LibraryResourceIngest.cs:208-214`、`win_frontend/Desktop/DesktopSession.cs:251-281`。
- **2.8.14 不支持/失败的情况** — 行为：无法识别的文件/损坏文件计入失败并在结果中最多列出 5–10 条警告；格式/权限/磁盘错误可能使整体命令失败；单张失败不删除源文件；目录扫描错误列出 `path: error.Message`；缺少 WebM/TGS 转换依赖时这些项目失败，其余格式尽量导入。证据：`win_frontend/Runtime/LocalImageImport.cs:173-284`、`win_frontend/Runtime/LocalFolderImport.cs:88-98`、`win_frontend/MainWindow.Library.cs:611-633`。

## 4. 导入导出页

- **4.1 页面入口与结构** — 入口：主图库工具栏“导入导出”按钮（图标 `share`，tooltip“导入导出”）；只允许在图库页、不忙、有 `commands` 时打开。页面标题“导入导出”，分为“表情资源包”“本地文件”“第三方导入”三组；页眉右侧工具“前往资源站”。证据：`win_frontend/MainWindow.xaml.cs:117`、`win_frontend/MainWindow.Pages.cs:13-21`、`win_frontend/ExchangePage.xaml:16-21`、`win_frontend/ExchangePage.xaml.cs:21-43`。
- **4.2 导入资源包** — 入口：“导入资源包（导入...）”。行为：选 ZIP 文件；显示进度“正在解压资源…”；导入在 library 通道执行，**不支持中途取消**；成功后刷新图库并弹“导入完成 / 成功导入 x 张，跳过 y 张，失败 z 张。”；失败通过操作错误反馈。证据：`win_frontend/MainWindow.Pages.cs:84-90`、`win_frontend/ExchangePage.xaml.cs:25`、`win_frontend/MainWindow.Library.cs:645-648`、`win_frontend/MainWindow.Library.cs:101-171`。
- **4.3 导出全部资源包** — 入口：“导出全部资源包（导出全部）”。行为：另存为 ZIP，覆盖提示；输出目录/文件必须位于图库及其 `images` 之外；导出全部分类、图片（按全库顺序）、关键词（`export_scope=all`）、分类图标、图片质量分、创建时间、关键词、manifest 元数据；`manifest.json`、`catalog.json`、`assets/p-<md5>.png`、`assets/f-<md5>.gif`、`icons/...`；只打包 PNG（非 APNG）和 GIF；APNG/不支持的项写入 manifest 的 `skipped`，但页面完成对话框只显示保存路径，跳过数不会在完成框展示（代码层）。证据：`win_frontend/ExchangePage.xaml.cs:26`、`win_frontend/MainWindow.Pages.cs:126-135`、`win_frontend/ExchangeV1Export.cs:85-302`。
- **4.4 导出指定分类夹** — 入口：“导出指定分类夹（挑选导出...）”。行为：打开分类多选对话框（用分类图标）；至少选一个；确认后再另存为 ZIP；只导出选中分类的图片/图标/分类（`export_scope=categories`、**不包含关键词**）；无用户分类时按钮禁用，库变化时 `SetCanExportSelected` 更新；完成弹“导出完成 + 路径”。证据：`win_frontend/ExchangePage.xaml.cs:27-28,46`、`win_frontend/MainWindow.Pages.cs:92-97`、`win_frontend/Controls/FluentDialog.xaml.cs:98-128`、`win_frontend/ExchangeV1Export.cs:85-133,248-258`。
- **4.5 按分类夹分别导出** — 入口：“按分类夹分别导出（挑选导出...）”。行为：选择多个分类再选择保存目录；每个分类生成一个独立 ZIP，文件名基于分类名（`UniqueStickerFile.PackageStem` 替换非法字符），不覆盖已有文件，重名自动后缀；进度按包计，“资源包 i/n：分类名”；不包含关键词；完成后“导出完成 / 已导出 N 个资源包 + 目录”；若分类图标/资源有问题会有 warnings。证据：`win_frontend/MainWindow.Pages.cs:99-109`、`win_frontend/ExchangeV1Export.cs:39-60`、`win_frontend/ExchangePage.xaml.cs:29-30`。
- **4.6 资源包切割分卷** — 入口：“资源包切割分卷（选择资源包...）”。行为：先选已导出的 ZIP 再选保存目录（必须在图库以外）；先校验 v1 格式，再按完整图片贪心分组；每卷 ≤ 100,000,000 字节且 ≤ 65534 个 ZIP 条目（`StoredZipVolume.MaxEntries`，其中还要放 manifest/catalog）；创建新子目录 `<原文件名前60字符>-volumes-<32位Guid>`，生成 `<stem>-part1.zip`、`-part2.zip`…；逐卷写 manifest/catalog/图标/资源，使用 stored ZIP，不重新压缩、不改图片字节；写完校验实际大小，并核对 SHA/CRC；原文件不修改；若单张图片连同必要清单超过上限，报错“图片 X 加上资源清单和图标后超过分卷上限…”；空资源也生成 1 卷；进度“正在切割资源包 / 正在校验资源包”。失败会清理本次将写的文件/子目录。**UI 没有取消按钮**。证据：`win_frontend/MainWindow.Pages.cs:111-118`、`win_frontend/Runtime/ExchangeV1Split.cs:14-149`、`win_frontend/Runtime/StoredZipVolume.cs:13-89`。
- **4.7 本地文件** — 入口：页面“本地文件”组的“导入图片/导入目录”。即 2.8.2/2.8.3 的入口；不提供本地原始文件导出（原始文件导出在右键菜单）。证据：`win_frontend/ExchangePage.xaml.cs:34-35`。
- **4.8 第三方导入入口** — 入口：页面“第三方导入”组。依次提供“扫描 QQ 聊天表情”“扫描微信聊天表情”“下载 TG 贴纸”，分别进入独立的 `ExternalStickerPage` 子页；LAN 同步在主资源包组；QQ 子页与微信子页自动尝试发现缓存。证据：`win_frontend/ExchangePage.xaml.cs:36-39`、`win_frontend/MainWindow.Pages.cs:23-48`。
- **4.9 局域网同步入口** — 入口：导入导出页“局域网同步（连接手机...）”；打开 `LanSyncDialog`（详见第 10 节）。证据：`win_frontend/ExchangePage.xaml.cs:33`、`win_frontend/MainWindow.Pages.cs:16`。
- **4.10 资源包 v1 协议细节（代码证据）** — 入口：导入导出页/手机端兼容。行为：
  - ZIP 必须含 `manifest.json`、`catalog.json`；`format_version` 必须为 1；`catalog` 必须含 `categories`、`resources`；缺项/非法路径/重复路径/未引用分类/错误图标/资源大小/SHA/CRC/MD5/sync_key 校验失败会报错；“资源包声明无效”；
  - 只支持 PNG（非 APNG，静态像素身份 `p:md5(RGBA)`）和 GIF（文件身份 `f:md5(file)`）；APNG 导出时写入 manifest `skipped`；`quality_score` 必须有限；关键词仅在非 `categories` 范围且 `includes_keywords!=false` 时导入；
  - 分类图标的 `type` 可为 `text`、`image`（路径必须 `icons/` 且为合法图标图片）、`default`；图片图标按 SHA-256 命名；
  - 资源路径安全校验（无 `..`、无非法文件名、无尾随空格/点、不能包含 `manifest.json`/`catalog.json`/图标名）、`SyncKey` 必须是 `[pf]:32hex`；资源/图标大小都有上限（非流式资源默认 48 MiB）；metadata 上限 32 MiB，流式路径额外校验临时空间；
  - 导入时 `categories` 按名称合并，新分类追加；重复资源复用原图，关键词并集、分类关系并入；导出文件的 `counts` 需与实际数量一致。证据：`win_frontend/Runtime/ExchangeV1Archive.cs:24-257`、`win_frontend/Runtime/ExchangeV1Export.cs:248-258`、`win_frontend/Runtime/ExchangeV1Import.cs:13-58`、`win_frontend/Runtime/LibraryResourceIngest.cs:198-217`。
- **4.11 ZIP 导出的路径限制与完成反馈** — 行为：输出目录必须存在且不在图库/`images` 内；若打包过程中源图变化会抛“打包时图片已变化”；导出不修改原图；完成框只显示目标路径（详情/跳过数未展示）；进度把检查/写入/保存分为 0–1000 单位，界面显示“已检查 i/n 张表情”“已写入 i/n 张表情”“正在完成并保存资源包…”。证据：`win_frontend/Runtime/ExchangeV1Export.cs:62-83,149-302`、`win_frontend/MainWindow.Pages.cs:126-135`。
- **4.12 ZIP 相关操作不可取消** — 行为：导入包、导出包、按分类导出、分卷均通过 `RunAction` 默认策略执行，`LeavePolicy.FinishBeforeLeaving`，不暴露取消回调；在写 ZIP/解压期间只能等待；关闭窗口/退出会在写完后继续（退出按钮可能暂时无效）。证据：`win_frontend/MainWindow.Library.cs:101-112`、`win_frontend/OperationScope.cs:7-40`、`win_frontend/Desktop/DesktopSession.cs:596-651`。

## 5. 第三方导入：QQ 聊天表情

- **5.1 入口/数据源** — 入口：导入导出 → “扫描 QQ 聊天表情”；页面标题“扫描 QQ 聊天表情”，数据源选择包括“选择 QQ 缓存目录…”“自动检测”“账号”“缓存分组”“扫描”。自动检测读取 `C:\Users\Public\Documents\Tencent\QQ\UserDataInfo.ini` 或“文档”下的同一文件，解析 `[UserDataSet]` 的 `UserDataSavePath`；失败则解析 `Tencent Files`（数字账号且含 `nt_qq`）目录；候选包括文档重定向路径、用户目录、公共文档。手动选择目录后记住 `qq_data_path`（仅找到源时）。证据：`win_frontend/ExternalStickerPage.xaml.cs:123-131,230-255`、`win_frontend/Runtime/QqCacheDiscovery.cs:15-96`。
- **5.2 账号/缓存分组** — 行为：账号枚举数字目录且含 `nt_qq`；分组包括内置“个人表情”“接收到的表情”“商店表情”“系统表情”“候选表情”“收藏的图片（含聊天图片）”及 `nt_qq/nt_data/Emoji` 下的自定义分组；`personal_emoji` 扫描 `Ori`；`pic` 只扫描 `Ori` 子目录（含聊天接收图片与收藏，页面说明限定了混合范围）；分组不存在时扫描不可用。证据：`win_frontend/Runtime/QqCacheScanner.cs:15-18,34-51,174-193`、`win_frontend/ExternalStickerPage.xaml.cs:257-277`。
- **5.3 扫描与候选筛选** — 入口：“扫描”。行为：不修改 QQ 缓存；普通分组按“子目录+去 `_N` 后文件名”分组，每组选分数量最高的一张（GIF/APNG/ori/raw/png/文件大小加分，thumb/preview 减分）；“商店表情”用 XOR 还原为 GIF 候选；“收藏的图片”不做最佳筛选；结果按路径/名称排序；扫描进度先遍历目录（`qq_walk`）、再检查文件（`qq_check`）、再准备元数据（`qq_metadata`）；扫描出的候选可能比 QQ 客户端显示的多（帮助文案）。失败/无法读取文件静默跳过，错误时提示“无法读取 QQ 缓存，请检查目录和账号”。证据：`win_frontend/Runtime/QqCacheScanner.cs:61-132,134-172,219-229,295-331`、`win_frontend/ExternalStickerPage.xaml.cs:290-295`、`win_frontend/Runtime/QqStickerOperations.cs:29-35`。
- **5.4 QQ 结果浏览/选择** — 行为：结果区显示摘要“共 N 张，已选 M 张”；卡片按原图比例瀑布流虚拟化；点击卡片预览/勾选（普通点击切换选中；Ctrl 点击多选；Shift 连选）；悬停 300ms 显示右侧详细预览，选中项固定详细预览，动图只在详细预览中播放；右下/窄窗口时详细面板移到顶部；预览/详情通过只读缓存文件生成，GIF/APNG/WebP 等支持静态/动态（资源大小限制，超出只显示首帧）。证据：`win_frontend/ExternalStickerPage.Media.cs:18-44,46-88,136-245,275-291`、`win_frontend/ExternalStickerPage.xaml.cs:331-364`、`win_frontend/ExternalStickerPage.xaml.cs:81-85`。
- **5.5 QQ 选择操作** — 行为：操作栏有“全选”“清空选择”（QQ 没有反选）；选中的操作按钮“导入所选”“导出所选”“删除所选缓存…”在选中数为 0 时禁用；“导入全部/导出全部”不需要选中；`导入到` 下拉可选“未分类”或用户分类夹，并提供“新建分类夹”按钮（成功后自动选中新分类）。“新建分类夹”不能与扫描/清理同时进行。证据：`win_frontend/ExternalStickerPage.xaml.cs:138-149,164-174,216-228,358-364`。
- **5.6 QQ 入库** — 入口：“导入所选/导入全部”。行为：解出 QQ 缓存原文件到临时目录（商店表情恢复 GIF），交给本地导入清洗/查重/缩放/分类；可取消？**QQ 入库使用 FinishBeforeLeaving，不提供取消**；结果状态“导入 x 张，重复 y 张，失败 z 张”；成功/部分失败通过状态区与警告显示；完成后图库刷新、分类可能自动补图标。证据：`win_frontend/ExternalStickerPage.xaml.cs:397-423`、`win_frontend/Runtime/QqStickerOperations.cs:204-254`、`win_frontend/Runtime/QqStickerOperations.cs:244-246`。
- **5.7 QQ 导出** — 入口：“导出所选/导出全部”；需先选保存目录（记忆 `qq_save_path`）。行为：只允许图库和 QQ 缓存以外的目录；按实际格式补扩展名、冲突用不同名（不覆盖）；商店表情恢复为 GIF；APNG 转 GIF，失败回退保留 PNG 并写警告；其他格式复制原内容；进度显示“正在导出：i/n”；**可取消**（`CancelAndWait`），取消保留已导出文件；取消/成功状态含导出数/失败数。证据：`win_frontend/ExternalStickerPage.xaml.cs:148-154,397-423`、`win_frontend/Runtime/QqStickerOperations.cs:135-202`、`win_frontend/Runtime/UniqueStickerFile.cs:12-35`。
- **5.8 QQ 删除所选缓存（回收站）** — 入口：“删除所选缓存…”。行为：只对 QQ（微信无此按钮），仅作用于当前选中项；先弹内联确认面板（不关闭结果页）；确认按钮“移到回收站”；只在原始缓存路径仍位于 QQ 缓存范围内时执行，先用扫描时文件身份校验，图片还需能解码/验证（商店表情需可恢复），文件变化或不可验证则保留；调用 Windows Shell `IFileOperation` 的 RecycleOnDelete，无系统确认窗口；取消/失败不删除；**不可取消**（FinishBeforeLeaving）；成功项从结果列表移除，摘要“已移到回收站 x 张，未移除 y 张”，警告列出原因；图库副本不受影响。证据：`win_frontend/ExternalStickerPage.Cleanup.cs:14-64`、`win_frontend/Runtime/QqStickerOperations.cs:66-107`、`win_frontend/Runtime/WindowsRecycleBin.cs:10-53`。
- **5.9 QQ 保存路径/日志/帮助** — 行为：保存路径只读文本框 + 浏览按钮；选择后记入 `qq_save_path`；操作日志可打开对话框，显示最近最多 100 条（时间 + 操作 + 状态/结果），可“复制日志”“清空日志”，记录时会遮码 TG token/API proxy/网络代理（QQ 页无这些字段）；使用帮助为模态说明。证据：`win_frontend/ExternalStickerPage.xaml.cs:151-162,177-186,483-490`、`win_frontend/Controls/FluentDialog.xaml.cs:162-183`。
- **5.10 QQ 不支持/注意事项** — QQ 页没有清理“全选”、没有删除后恢复、结果不跨页面保存、没有“全选已加载/仅加载项”的旧版语义；所有选中按钮对应当前内存中的完整结果集合；QQ 页无“导出为资源包”。证据：`win_frontend/ExternalStickerPage.xaml.cs:123-175`。



## 6. 第三方导入：Telegram 贴纸下载

- **6.1 入口/页面** — 入口：导入导出 → “下载 TG 贴纸”；页面标题“下载 TG 贴纸”，子页可通过返回切回导入导出。页面顶部为参数/选项区，下面为进度、状态、操作按钮、结果瀑布流与详细预览。证据：`win_frontend/MainWindow.Pages.cs:23-48`、`win_frontend/ExchangePage.xaml.cs:39`、`win_frontend/ExternalStickerPage.xaml:15-64`。
- **6.2 输入字段** — 入口：TG 子页。字段：“贴纸包链接或包名”（最大 1024）、“Bot Token”（密码框，最大 256）、高级配置中的“API 反代（可选，将接收 Bot Token）”（最大 512）、“本地代理”（最大 512，提示 `http://127.0.0.1:7890 / socks5://127.0.0.1:1080`）；按钮“解析贴纸包”“测试连通性”“高级配置/收起”（切换显示）；高级配置中“恢复默认”清空 token/反代/本地代理并提示“已恢复默认网络设置。”。任一输入变化都会清空当前解析结果。证据：`win_frontend/ExternalStickerPage.xaml.cs:87-122`。
- **6.3 连接默认值/安全限制** — 行为：Bot Token 必须匹配 `数字:字母数字_-`；API 反代必须 HTTPS 且无 userinfo；本地代理必须 http/https/socks5/socks5h 且带显式端口；在 .NET Framework 构建中，非 http 的本地代理需要旁路存在 `curl.exe`，否则报“系统缺少 curl.exe，无法使用此代理协议。”；未填 token/反代时依次使用环境变量 `SUZU_TG_BOT_TOKEN`/`SUZU_TG_API_PROXY`，若都为空则使用构建期嵌入的默认对；Token/反代不会写入图库配置；只填写一侧时不会把隐藏 Token 发给另一个地址；默认直连官方 API，只有在填写 API 反代时才优先走反代，直连失败可回落官方地址（旧版内置反代不再自动回退）。每次请求有 10 秒超时，单个贴纸文件最多 64 MiB，API 响应最多 4 MiB，贴纸 ID/包名/文件路径有格式校验。证据：`win_frontend/Runtime/TelegramConnectionDefaults.cs:7-32`、`win_frontend/Runtime/TelegramStickerClient.cs:14-33,43-97,109-118,126-151,154-184,218-250`、`win_frontend/SuzuEmojy.Windows.csproj:26-29`。
- **6.4 解析贴纸包** — 入口：“解析贴纸包”。行为：包名支持纯 `[A-Za-z0-9_]{1,128}`，链接支持 `t.me|telegram.me|telegram.dog` 的 `addstickers`/`addemoji`，以及 `tg://resolve?domain=...&set=...`、`tg://addstickers?set=...` 形式；结果记录 `SourceName/SourceTitle/SourceUrl/Items`，页面摘要显示“包标题 · 共 N 张，已选 M 张”；空包提示“贴纸包没有贴纸”，连接失败/格式错误显示通用失败文案。证据：`win_frontend/Runtime/TelegramStickerClient.cs:18-23,99-118,126-152`、`win_frontend/Runtime/TelegramStickerOperations.cs:32-36`、`win_frontend/ExternalStickerPage.xaml.cs:331-346`。
- **6.5 测试连通性** — 入口：“测试连通性”。行为：调用 `getMe` 并验证 `is_bot`，成功状态“Telegram 连接成功。”；失败使用错误处理流程（通用 Telegram 失败文案/表单错误）。证据：`win_frontend/ExternalStickerPage.xaml.cs:304-309`、`win_frontend/Runtime/TelegramStickerClient.cs:120-124`、`win_frontend/Runtime/TelegramStickerOperations.cs:29-31`。
- **6.6 结果浏览与选择** — 行为：与 QQ 共用 `ExternalStickerPage` 的瀑布流、鼠标悬停 300ms 详细预览、Ctrl/Shift 多选、固定预览、摘要、选中按钮禁用；TG 额外有“反选”按钮，QQ/微信没有；有“全选”“清空选择”；预览/详情既支持静态也支持动图（TG 的 TGS/WebM 会先转码预览），受资源预算限制。证据：`win_frontend/ExternalStickerPage.xaml.cs:104-121,164-166,348-364`、`win_frontend/ExternalStickerPage.Media.cs:46-104`、`win_frontend/Runtime/TelegramStickerOperations.cs:37-42,63-72`。
- **6.7 下载格式/下载到目录** — 入口：“下载所选/下载全部”；选择保存目录（记忆 `tg_save_path`）；下载格式可选“自动”“原始格式”“PNG”“GIF”；“打包为 ZIP 压缩文件”默认勾选。行为：自动→动图/APNG 转 GIF、静态→PNG；原始保留原格式；PNG/GIF 强制转换；转码失败时保留原文件并写警告；文件名为 `<包名>_<序号:000>.<扩展名>`，已存在自动改名不覆盖；勾选 ZIP 时在保存目录额外生成 `<包名>.zip`（普通 ZIP，包含这些文件，**不是图库资源包**；单文件仍保留）；目录必须在图库之外。下载使用 `FinishBeforeLeaving`，**不提供取消**。证据：`win_frontend/ExternalStickerPage.xaml.cs:114-118,397-423`、`win_frontend/Runtime/TelegramStickerOperations.cs:74-133,283-303`、`win_frontend/Runtime/TelegramStickerOperations.cs:336-370`。
- **6.8 下载并入库** — 入口：“入库所选/入库全部”。行为：不选保存目录；总是用自动格式；目标分类固定为 `TG_<包名>`（不存在则创建）；走本地导入清洗/缩放/查重，完成后统计“导入 x，重复 y，失败 z”，自动补分类图标；**不提供取消**（FinishBeforeLeaving）；不会生成资源包。证据：`win_frontend/ExternalStickerPage.xaml.cs:117-121,397-423`、`win_frontend/Runtime/TelegramStickerOperations.cs:90-96`。
- **6.9 导出为 TG 资源包（单包）** — 入口：“导出为资源包”。行为：对已解析的整个贴纸包（不是当前选择的子集）导出；要求已解析且存在包 URL/名称与至少一张贴纸（否则方法直接返回/无效果）；默认 ID 为包标题，提示“请输入资源包 ID（同时作为分类夹名称和 ZIP 文件名）：”；ID 校验：不能为空/超过 251/以点结尾/含非法文件名字符/是保留名“全部表情”“未分类”“新建分类”“全部”“最近”“all”/是 Windows 保留设备名；选择保存目录；若目标 `<ID>.zip` 存在则确认覆盖；流程下载全部贴纸并入库到同名分类（复用已有同名分类中的图片）、生成 v1 ZIP（`manifest.json`/`catalog.json`）、写入 `TG.txt` 源链接、把无法清洗入库的原文件放进 ZIP 的 `originals/`；仅当新包成功生成后才替换旧 ZIP；完成后显示“处理成功 x 张，重复合并 y 张，获取失败跳过 z 张。” + ID + 路径 + 警告；错误会弹“资源包导出失败”并保留已有图库。证据：`win_frontend/ExternalStickerPage.xaml.cs:121,366-395`、`win_frontend/Runtime/TelegramStickerOperations.cs:135-185`、`win_frontend/Runtime/ExchangeV1Export.cs:283-292`。
- **6.10 批量打包入口** — 入口：“批量打包”。打开独立页面“批量打包 Telegram 贴纸”，把当前 token/proxy 等请求参数带入；不需要先选贴纸。证据：`win_frontend/ExternalStickerPage.xaml.cs:99-103`、`win_frontend/MainWindow.Pages.cs:50-58`。
- **6.11 结果页的日志/帮助/保存路径** — 行为：TG 子页有“操作日志”（最多 100 条，脱敏 token/反代/代理，可复制/清空）、“使用帮助”（包含 Token/代理/反代说明）、“保存路径”只读输入框和“浏览…”；离开页面会清空内存中的 Bot Token 并取消媒体读取；操作日志仅在 parse/scan 成功时记录结果摘要，其他操作记录状态。失败时状态区显示错误，批量/结果行保留警告。证据：`win_frontend/ExternalStickerPage.xaml.cs:151-162,425-500`、`win_frontend/Runtime/TelegramStickerOperations.cs:53-60`。
- **6.12 与普通下载相关的后台行为** — 行为：下载/入库/资源包命令经 `LibraryCommands` 调度；TG 预览和详情分走 Thumbnails/Inspector 通道，独立于写入；贴纸下载使用 3 路并发，API 解析与下载有独立的 10 秒超时；结果行通过进度派发合并。证据：`win_frontend/LibraryCommands.cs:168-172`、`win_frontend/LibraryCommandScheduler.cs:15-20`、`win_frontend/Runtime/TelegramStickerOperations.cs:280-333`。

## 7. Telegram 批量打包页

- **7.1 入口/输入** — 入口：TG 子页“批量打包”；页面标题“批量打包 Telegram 贴纸”。输入区：“每行输入一个 TG 链接，按顺序处理，每个贴纸包生成独立 ZIP。”多行文本框、保存路径输入框和“浏览…”。只有链接和目录都非空且不在运行时“开始批量打包”才可用。保存目录在开始时若存在则记入 `tg_batch_save_path`；页面加载时若保存目录存在则回填。证据：`win_frontend/TelegramBatchPage.xaml:15-34`、`win_frontend/TelegramBatchPage.xaml.cs:26-63`、`win_frontend/MainWindow.Pages.cs:50-58`。
- **7.2 运行/取消/行状态** — 行为：逐行读取链接，构造每包一条 `BatchRow`；实际按输入顺序生成，但会在当前包处理时预取下一包的解析；每包生成独立 ZIP、按包标题入库为分类并写入 v1 资源包；分类名在同一批次内避免重复（首次重名追加 `(2)` 等）；输出文件名基于包标题（超长截断/替换非法字符），不覆盖已有 ZIP，重名自动追加 `(2)`；某包失败继续下一包；取消时显示“正在取消，已完成的 ZIP 将保留。”，当前正在执行的操作到安全边界后停止，已完成 ZIP 和图库图片保留；全部结束后摘要“批量处理结束：成功 x 包，失败 y 包，取消 z 包。”。证据：`win_frontend/TelegramBatchPage.xaml.cs:74-139`、`win_frontend/Runtime/TelegramStickerOperations.cs:187-270`。
- **7.3 行字段/详情** — 行为：每行列为“贴纸包 / 链接”“阶段”“进度”“结果 / 详情”；阶段显示等待中→解析中→等待下载→下载中→等待入库→入库中→打包中→已完成/失败/已取消；行标题解析后显示包标题、行 tooltip 显示链接（含 token 遮码），进度 `i/n`，摘要取详情首行；双击行或选中后 Enter 打开展示完整详情对话框；完成 ZIP 路径写入行详情；运行中输入区禁用，取消按钮出现，结束后恢复；批量页没有「使用帮助/操作日志」。证据：`win_frontend/TelegramBatchPage.xaml:35-94`、`win_frontend/TelegramBatchPage.xaml.cs:45-58,142-167`。
- **7.4 批量页边界/限制** — 行为：批量操作使用当前页请求模板（token/反代/本地代理）；每包都会尝试入库和生成资源包，即使后续失败，已经成功入库的图片不会回滚；完整取消有延迟，当前包可能已完成；页面没有单包重试/重排/预览按钮；目录由后台 `OutputDirectory(create:true)` 创建，若不存在且父目录不存在则报错；输出不能在图库内。证据：`win_frontend/TelegramBatchPage.xaml.cs:74-139`、`win_frontend/Runtime/TelegramStickerOperations.cs:187-270`、`win_frontend/Runtime/TelegramStickerOperations.cs:382-400`。

## 8. 第三方导入：微信聊天表情与微信拖拽

- **8.1 入口/页面** — 入口：导入导出 → “扫描微信聊天表情”；页面标题“扫描微信聊天表情”，结构与 QQ 共用 `ExternalStickerPage`（同一选项/结果/预览框架）。微信子页有“选择微信缓存目录…”“自动检测”“微信账号”“缓存分组”“扫描”“导出格式”，保存路径、日志、帮助。证据：`win_frontend/ExchangePage.xaml.cs:37-38`、`win_frontend/MainWindow.Pages.cs:23-48`、`win_frontend/ExternalStickerPage.xaml.cs:123-162`。
- **8.2 微信账号/缓存分组** — 行为：账号发现使用 `EmoticonCache.FindAccounts`、`xwechat_files` 根目录和账号目录特征（有 `business/emoticon` 或 `wxid_` 且含 `cache`）；显示账号列表；分组固定为“全部表情”“聊天表情”“个人表情”“商店表情”；扫描归类按路径是否在 `cache/`、`PersistStore` 或其他；没有固定账号数量上限。缓存目录和导出目录分别记忆 `wechat_data_path`/`wechat_save_path`。证据：`win_frontend/Runtime/WeChat/AccountDiscovery.cs:17-44`、`win_frontend/Runtime/WeChat/WeChatStickerOperations.cs:51-57,360-361`、`win_frontend/ExternalStickerPage.xaml.cs:230-255`。
- **8.3 微信扫描（只读）** — 行为：按当前会话读取该账号的表情缓存与密钥，扫描时跳过路径含 `Thumb` 的文件；对缓存解密并按 SHA-256 生成资源 ID，过滤缩略图；扫描结果可去重合并；WXGF 通过 FFmpeg 合成预览；读取解密密钥只在当前会话使用，不写入配置；扫描不会修改微信文件；失败/警告显示在状态与帮助文本中。证据：`win_frontend/Runtime/WeChat/WeChatStickerOperations.cs:281-345`、`win_frontend/ExternalStickerPage.xaml.cs:290-295`、`win_frontend/ExternalStickerPage.xaml.cs:160-161`。
- **8.4 微信结果/导入/导出** — 行为：结果摘要、悬停详细预览、Ctrl/Shift 多选、全选/清空（无“反选”）；`导入到` 分类、可“新建分类夹”；“导入所选/导入全部”“导出所选/导出全部”；导出格式可选“自动”“原始格式”“GIF”“PNG（静态）”；选中项为 0 时相关按钮禁用。微信**没有“删除所选缓存”按钮**，没有回收站清理。导入/导出结果与状态反馈同 5.6/5.7；导出使用 SHA 资源 ID 作为文件名，内容完全相同的已存在文件跳过（计入 skipped），否则加 `-2` 等后缀；目标目录须在图库与微信数据目录之外；导出可取消（CancelAndWait），导入不可取消（FinishBeforeLeaving）。证据：`win_frontend/ExternalStickerPage.xaml.cs:133-150,164-175,367-381`、`win_frontend/Runtime/WeChat/WeChatStickerOperations.cs:90-132`。
- **8.5 微信导出转码** — 行为：`original` 保留原始缓存格式；`gif`/`png` 按需转换；WXGF 动画需要 FFmpeg，缺失时失败；静态 WXGF 可单独转换；转换结果会缓存到临时目录复用；输出保留 alpha/透明蒙版与画布尺寸（由转换实现决定）。证据：`win_frontend/Runtime/WeChat/WeChatStickerOperations.cs:363-411,413-492`。
- **8.6 微信拖拽到主图库（标准载荷优先）** — 入口：仅主图库页；把微信聊天/表情拖入主图库或侧栏真实分类夹。行为：若 OLE 载荷含标准文件、位图、图片链接、HTML 等格式，则直接走 WPF 普通拖放/导入，不等待账号定位；只有“无标准载荷的微信私有拖拽”才走原生表情通道；拖到真实分类则导入该分类，拖到图库按当前分类；拖到“全部表情/新建分类夹”或分类栏空白不接受；每次导入都进公共导入队列并显示统一进度/结果；标准载荷可附带微信原始资源身份（用于精确查重）。证据：`win_frontend/MainWindow.WeChat.cs:15-41`、`win_frontend/Desktop/WeChatOleDropBridge.cs:60-118`、`win_frontend/Desktop/WeChatNativeDragSource.cs:164-207`。
- **8.7 微信私有拖拽解析/多开** — 行为：拖拽捕获只跟踪鼠标按下时源进程 `Weixin`；`WeChatNativeDragSource` 每 2 秒发现/绑定微信进程并读取进程中消息对象（不注入、不写微信），按来源进程保留独立账号目录，无固定账号数上限；同 PID 换账号会刷新目录；拖拽失败需重新拖入（首次未建立对象时可能重试）；当前拖拽优先于后台准备；拖入默认只处理一个资源标识，多个资源 ID 不猜测；提供 `--trace-wechat-drag` 诊断日志（记录路径/上下文但默认不写聊天内容/图片/密钥）。证据：`win_frontend/Desktop/WeChatDragCapture.cs:22-46`、`win_frontend/Desktop/WeChatNativeDragSource.cs:50-150,183-250`、`win_frontend/Desktop/WeChatPreparationQueue.cs:7-59`、`win_frontend/Desktop/DesktopSession.cs:46-66`。
- **8.8 微信精确原图匹配** — 行为：私有拖拽优先用本次消息资源 ID 在现有图库中查找已验证的原文件；若没有，再按用户当前会话密钥解密缓存，识别 WXGF 等格式；对 Android 的静态发送身份（单帧 GIF）按来源尺寸/重建身份精确匹配；对带 `original-url` 的 WXGF 会下载并与资源 ID 的 MD5 精确校验，失败报错而不导入有损图；不按视觉相似度合并；支持标准 PNG/单帧 GIF/私有单帧 WXGF 等路径。证据：`win_frontend/Runtime/WeChat/WeChatStickerOperations.cs:134-161,163-279`、`win_frontend/Runtime/WeChat/WeChatOriginalDownload.cs`、`win_frontend/Runtime/WeChat/AndroidStaticGifIdentity.cs`、`win_frontend/LibraryCommands.cs:148-155`。
- **8.9 微信 WXGF 转换** — 行为：WXGF 分离 HEVC 颜色流与 JBIG 透明蒙版，按帧合成、保留画布尺寸和帧时间；静态输出透明 PNG，动画输出透明 GIF；需要本地 FFmpeg 才可动画转码，缺失报“缺少内置 FFmpeg，无法解码微信 WXGF 动图”；转换有 45 秒超时；支持缓存扫描/拖拽/详情/导出共用。证据：`win_frontend/Runtime/WeChat/WeChatStickerOperations.cs:413-492`、`win_frontend/ExternalStickerPage.xaml.cs:155-162`（微信帮助文本）。
- **8.10 微信只读限制** — 行为：微信页不提供缓存删除/移入回收站；不修改/删除微信缓存；扫描、拖拽、导出均只读；密钥不落盘；没有“清理全部”入口；支持结果导出/入库，但不支持像 QQ 那样的缓存回收站。证据：`win_frontend/ExternalStickerPage.xaml.cs:167-173`（`!telegram && !wechat` 才添加删除按钮）、`win_frontend/ExternalStickerPage.xaml.cs:160-161`。
- **8.11 微信页面限制/反馈** — 行为：操作日志/帮助存在；选中的资源在忙碌时按钮禁用；导出可取消、入库/缓存扫描不可取消；失败时状态显示错误；扫描警告只在结果区状态区显示；新建分类夹无需结果即可操作；标准载荷路径的导入结果与其他图片导入一致（含重复跳过提示）。证据：`win_frontend/ExternalStickerPage.xaml.cs:133-175,252-255,425-481`、`win_frontend/MainWindow.WeChat.cs:15-41`。
- **8.12 微信多开拖拽注意** — 行为：拖拽绑定按进程、不设账号数上限；仅全局配置无法找到独立根目录时，才用上下文字段和全局目录匹配；未找到唯一来源/唯一资源 ID/未缓存时给出明确失败；首次可能因微信未创建拖拽对象而失败；多开、进程启动/退出、同 PID 换账号均有处理。证据：`win_frontend/Desktop/WeChatNativeDragSource.cs:89-150,209-250,252-260`、`win_frontend/Runtime/WeChat/WeChatStickerOperations.cs:163-279`。

## 9. 感知哈希去重（相似图片）

- **9.1 入口/页面** — 入口：主图库工具栏“感知哈希去重”（图标 search，tooltip“感知哈希去重”）；打开独立页面，标题“感知哈希去重”；返回回到图库。证据：`win_frontend/MainWindow.xaml.cs:116`、`win_frontend/MainWindow.Similarity.cs:5-12`、`win_frontend/SimilarityPage.xaml.cs:51-100`。
- **9.2 扫描控件** — 入口：页面顶部。有“开始扫描/重新扫描”“取消”（紧凑进度条旁）、范围下拉“扫描范围”（全部资源或用户分类，带分类图标）、类型“图片类型”（全部/仅静态图/仅动图）、阈值滑块 0–16 默认 6（左端“严格”、右端“宽松”）、状态文字、进度条；初始状态“选择范围后点击开始扫描。”，结果为空时显示“暂无相似图片”。证据：`win_frontend/SimilarityPage.xaml:20-66`、`win_frontend/SimilarityPage.xaml.cs:62-99`。
- **9.3 扫描/取消/重新匹配** — 行为：手动点击扫描才运行；传 `similarity` 命令（Category/Kind/Threshold）；扫描阶段与匹配阶段显示进度；特征按图片路径/文件大小/修改时间缓存在 `data/cache/similarity-v1.db`，可复用；范围/类型改变会清除结果、清空选择、把按钮改回“开始扫描”并状态“范围已变更，请点击开始扫描。”；阈值改变在已有结果时 180ms 防抖触发重新匹配（不重新扫描）；取消会安全停止，已完成的特征缓存下次复用；结果状态“扫描完成：N 组疑似相似图片 · M 张图片”及“· K 个文件无法读取，已跳过”；扫描失败显示“扫描失败：错误”；扫描只读、可取消（CancelOnLeave）。证据：`win_frontend/SimilarityPage.xaml.cs:129-193`、`win_frontend/Runtime/LibrarySimilarity.cs:24-84,172-233`、`win_frontend/OperationScope.cs:7-40`。
- **9.4 结果分组/浏览** — 行为：结果按“动态图/静态图”两个集合分别分组，每组至少 2 张；组标题“相似组 n · 动图/静态图 · N 张”；图片按原图比例排成连续瀑布流；缩略图只为当前视口加载，可取消过期请求；悬停播放动图（受预算限制）；点击图片进入大图检查器；每张卡片有“选择删除”复选框；顶部说明“结果…请逐张比较后勾选删除…方向键跨组切换，Del 切换删除勾选。”。证据：`win_frontend/SimilarityPage.xaml:20-54`、`win_frontend/SimilarityPage.xaml.cs:195-234,297-356,358-378`、`win_frontend/Runtime/LibrarySimilarity.cs:184-242`。
- **9.5 大图检查器** — 入口：点击结果图片。行为：显示大图（最大 680×500）、文件信息（序号、相似组、组内序号、文件名、宽高、大小 KB、动图时长、分类夹列表）、“上一张/下一张”“选择删除 (Del)”勾选框、提示“←/↑ 上一张，→/↓ 下一张；跨组浏览，Del 切换删除勾选。”；方向键跨组；Del 切换勾选；Esc/返回先回到结果并定位当前图片；无法加载图片时显示“无法预览”；离开时停止解码/播放。证据：`win_frontend/SimilarityPage.xaml:68-87`、`win_frontend/SimilarityPage.xaml.cs:407-461,105-127`、`win_frontend/SimilarityPage.xaml.cs:448-461`。
- **9.6 勾选与删除** — 行为：卡片/大图的删除勾选保存到 `selected`；按钮“删除所选（N）”只有选中后可用；“清空选择”清除；“删除所选”必须再经过确认面板：“确认删除 / 将从资源库及所有相关分类夹中永久删除所选图片，此操作不可恢复。\n已选择 N 张图片；疑似相似不代表内容相同，请确认已逐张比较。”，确认/取消；确认后执行 `delete`（与主图库相同永久删除），完成后重新匹配/刷新；失败时移除已不存在的图片、显示“删除失败：N 张图片”和警告 tooltip；删除中不可取消。证据：`win_frontend/SimilarityPage.xaml:51-66`、`win_frontend/SimilarityPage.xaml.cs:221-281`。
- **9.7 返回/离开行为** — 行为：页面返回由 `TryGoBack` 先处理（确认面板→关闭；大图→回结果；否则交给页面宿主）；离开页面时停止阈值重匹配、取消缩略图/大图请求；页面工作分别标记扫描为 `IsScanning`、删除为 `IsDeleting`；删除期间阻止离开，扫描离开时取消；`HeadingChanged` 大图时标题变为“相似图片预览”、返回标签“返回感知哈希去重”。证据：`win_frontend/SimilarityPage.xaml.cs:105-127,36-49`、`win_frontend/MainWindow.Similarity.cs:8-11`、`win_frontend/Controls/FluentPageHost.xaml.cs:94-109`。
- **9.8 算法/范围限制** — 行为：扫描范围按分类成员关系；类型按静态/动画；相似组静态使用 pHash 近邻树、动图要求至少 7/8 帧在阈值内（代码 `Matches`）；阈值必须在 0–16；结果不自动删除，必须用户勾选并确认；缓存保存的是特征，不需要重算未变化文件；不支持读取的文件跳过并计数。证据：`win_frontend/Runtime/LibrarySimilarity.cs:24-30,60-73,184-250`、`win_frontend/SimilarityPage.xaml.cs:147-186`。

## 10. 局域网同步

- **10.1 入口/对话框** — 入口：导入导出页“局域网同步（连接手机...）”；以模态 `FluentDialog`（标题“局域网同步”，宽 460）显示 `LanSyncView`。内容：配对二维码、电脑地址文本、6 位配对码、状态行；按钮“同步两端”“发送到手机”“从手机接收”“确认”“拒绝”“关闭连接”。连接建立前操作按钮隐藏/禁用，确认/拒绝按钮默认隐藏；连接关闭/对话框关闭会取消主机并停止监听，状态“连接已结束。”。证据：`win_frontend/LanSyncDialog.cs:28-50`、`win_frontend/LanSyncView.xaml:1-17`、`win_frontend/MainWindow.LanSync.cs:10-13`。
- **10.2 开启连接/发现/配对** — 行为：需要至少一个 IPv4 局域网地址（否则“电脑未连接到 IPv4 局域网。”）；生成 2048 位自签名 TLS 证书和指纹；随机 6 位配对码；监听临时 TCP 端口；在 41731 端口尝试 UDP 发现（绑定失败则 `CanDiscover=false`，提示“自动发现不可用，请扫码或输入地址和配对码。”）；二维码内容为 `suzu-lan:2|地址列表|指纹|配对码`；地址列在“电脑地址”；配对码显示“配对码：xxxxxx”；配对有效 2 分钟（`pairingTimer`），错误码累计 10 次会结束；只接受来自本地网段的连接。证据：`win_frontend/Runtime/LanSyncHost.cs:21-107,179-197`、`win_frontend/LanSyncDialog.cs:52-88`。
- **10.3 配对确认/安全握手** — 行为：TLS 1.2；手机 hello 支持 SZLAN2/3/4（3/4 才具备同步能力，4 表示流式同步）；校验配对码；双方承诺-揭示 nonce，电脑显示 6 位校验码，要求用户对比手机上的校验码，按钮文字“校验码一致”；“允许同步/允许发送/允许接收”批准请求；60 秒确认超时、10 分钟空闲、30 分钟传输上限（流式同步除外）；握手失败累计；错误状态。证据：`win_frontend/Runtime/LanSyncHost.cs:199-360`、`win_frontend/LanSyncDialog.cs:90-126`。
- **10.4 电脑发起的动作** — 行为：连接完成后：`发送到手机` 导出完整资源包（`export_zip`，不含手机范围限制），发前校验包大小/哈希和资源包限制；`从手机接收` 接收 ZIP、检查大小/解压限制并调用 `import_zip`；`同步两端` 只有在手机协议支持（`CanSync`）时显示，由电脑发起同步（流式或非流式，见 10.5）；按钮一次只能发起一个动作，发起后按钮禁用并显示“等待手机确认同步/传输…”；手机拒绝则恢复空闲状态。证据：`win_frontend/LanSyncDialog.cs:36-39,73-74,121-133`、`win_frontend/Runtime/LanSyncHost.cs:126-150,311-356`。
- **10.5 手机发起的动作/批准** — 行为：手机请求发送/接收/同步时，电脑弹出确认（“请核对手机上的校验码。”或批准相应传输），用户可“确认/拒绝”；同步需要批准；状态显示用户拒绝或手机未同意；连接保持，可继续请求。证据：`win_frontend/LanSyncDialog.cs:64-74,90-119`、`win_frontend/Runtime/LanSyncHost.cs:280-301`。
- **10.6 发送/接收包限制与反馈** — 行为：发送/接收显示“正在发送：n%”“正在接收：n%”“正在导出资源包…”“正在等待手机导入…”“正在导入资源包…”；包大小非流式上限 2 GiB、ZIP 条目 2–40,000、单资源 48 MiB（流式同步例外）、metadata 16 MiB、接收前检查暂存空间；SHA-256 校验包；手机端导入结果回执“手机已导入/部分项目失败/导入失败”；接收后电脑显示“电脑导入完成：新增 N，重复 M，失败 K”，失败/警告返回状态 2；发送端包长/哈希异常有错误；30 分钟传输超时。证据：`win_frontend/Runtime/LanSyncHost.cs:303-356,403-463`、`win_frontend/LanSyncDialog.cs:128-133`。
- **10.7 同步两端（流式/非流式合并）** — 行为：创建/读取双方图库同步模型（分类、顺序、资源、关键词、图标）；用上次同步历史和设备标识做三方合并；手机协议版本支持时可用流式同步（SZLAN4），否则先传完整 v1 资源包；合并类别/顺序/关键词/图标，删除按历史传播，冲突时以 Windows 值优先；无法校验的图片会保留/标记为 held，双方提示“两端同步完成，跳过 N 个无法校验的表情。”；两端同步记录不一致时停止以避免覆盖/误删；电脑先应用并提交再等待手机确认；同步结束后刷新图库；状态文字分阶段显示。证据：`win_frontend/MainWindow.LanSync.cs:15-42`、`win_frontend/Runtime/LanReconciliation.cs:23-181`、`win_frontend/Runtime/LanSyncHost.cs:27-28,311-314`、`win_frontend/Runtime/LanSyncMerge.cs:13-20,76-181`。
- **10.8 协议/安全细节** — 行为：自签名证书 + 二维码指纹 + 配对码 + TLS 1.2；SHA-256 包哈希；设备 ID 去重；同步清单最大 24 MiB；同步历史本地保存；同步使用 `LibraryCommands.Synchronize` 串行写库；关闭连接/退出取消；IPv4 only；PC 只作为监听方，不能在界面填写手机 IP；没有配对成功后的永久信任/设置保存。证据：`win_frontend/Runtime/LanSyncHost.cs:23-29,56-107,199-241`、`win_frontend/Runtime/LanReconciliation.cs:23-181`、`win_frontend/LibraryCommands.cs:111-117`。
- **10.9 反馈/失败** — 行为：配对/连接失败状态行直接显示原因（如“连接已结束：…”）；无法发现、未连网、包非法、确认超时、手机拒绝、资源包哈希失败等均有文内提示；对话框关闭按钮用于中止；同步后图库在界面刷新并保留原选择/滚动。证据：`win_frontend/LanSyncDialog.cs:52-88`、`win_frontend/MainWindow.LanSync.cs:17-24`、`win_frontend/Runtime/LanSyncHost.cs:403-463`。



## 11. 设置页

### 11.1 页面结构/入口/保存机制

- **11.1.1 入口** — 入口：主图库工具栏“设置”按钮（可通过 `show_setting_button` 隐藏）或托盘菜单“设置”。只有当前在图库页且无库忙时打开；设置页复用同一 `SettingsPage` 实例。页面标题“设置”，分组依次“窗口设置”“个性化”“高级设置”“关于软件”。证据：`win_frontend/MainWindow.Settings.cs:28-40,74-108`、`win_frontend/SettingsPage.xaml.cs:59-132`、`win_frontend/SettingsPage.xaml:14-16`。
- **11.1.2 自动保存/防抖/离开刷新** — 行为：没有“保存”按钮；各控件变化后 250ms 防抖写入 `config.json`；滑块预览期间只改本地预览，松手/失去捕获才提交；输入框在失去焦点/Enter/上下键时提交；离开设置页（返回/Esc）会 `FlushSettings` 并调用 `CommitAndFlush`；布局类设置（缩略图/侧栏宽度/图标大小）走单独 250ms 定时器。保存过程中合并队列，逐个写入，较早回复不覆盖较新的屏幕值；失败时回滚本地预览、停止布局定时器、丢弃编辑并重建设置页，弹错误对话框“设置”。证据：`win_frontend/SettingsPage.xaml.cs:56-57,173-202`、`win_frontend/MainWindow.Settings.cs:42-63,155-195`、`win_frontend/PreferenceState.cs:9-71`。
- **11.1.3 控件类型/响应式布局** — 行为：开关用 `FluentSwitch`；下拉用 `FluentChoice`（带图标/键盘菜单）；滑块 + 数字输入框 + 上下箭头；数字框宽度随页面宽度调整，窄窗口隐藏非 `keepSlider` 的滑块轨道；宽卡片在 <540 宽时压缩；每项有标题/说明/图标。证据：`win_frontend/SettingsPage.xaml.cs:213-305`。
- **11.1.4 设置值合法性** — 行为：`LibraryPreferences.Save` 只接受白名单键/类型/范围；非法设置项抛“无效的设置项: key”；语言必须是四种代码之一；主题键必须在内置主题表中；路径键必须是绝对路径且长度 1–32767；数字范围见下表。证据：`win_frontend/Runtime/LibraryPreferences.cs:53-81`、`win_frontend/LibrarySnapshot.cs:16-40`。

### 11.2 窗口设置（入口：设置 → 窗口设置）

- **11.2.1 主窗口始终置顶** — 键 `always_on_top`，默认开（`true`）。行为：切换后立即设置主窗口 `Topmost`；不影响快速面板（快速面板恒置顶）。证据：`win_frontend/SettingsPage.xaml.cs:60`、`win_frontend/MainWindow.xaml.cs:93`、`win_frontend/MainWindow.Library.cs:210-215`。
- **11.2.2 粘贴后自动隐藏主面板** — 键 `hide_main_after_paste`，默认关。行为：点击表情复制并尝试粘贴后隐藏主面板；仅当托盘或主热键可用时生效；仍可通过热键/托盘呼出。证据：`win_frontend/SettingsPage.xaml.cs:61`、`win_frontend/Desktop/DesktopSession.cs:419-420,500-511`。
- **11.2.3 开机自启动开关** — 入口：设置 → 窗口设置（仅当 `StartupRegistration` 可用时显示；dotnet 宿主下不显示）。行为：读写 HKCU Run 的 SuzuEmojy 项；勾选时清除 Windows StartupApproved 的禁用记录并验证成功；取消时仅删除本程序自己的项；错误弹“开机自启动”错误框；移动程序后需重新启用；详见第 16 节。证据：`win_frontend/SettingsPage.xaml.cs:62,134-152`、`win_frontend/Desktop/LoginStartup.cs:19-95`。
- **11.2.4 预览浮窗大小** — 键 `preview_size`，数字/滑块 80–800，默认 320，步进 10；单位像素，控制悬停大图。证据：`win_frontend/SettingsPage.xaml.cs:63`、`win_frontend/PreviewPopup.cs:27-70`。
- **11.2.5 快速面板宽度/高度** — 键 `quick_panel_width`（250–800，默认 360，步进 10）与 `quick_panel_height`（150–1000，默认 480，步进 10）。行为：保存后刷新已存在的快速面板尺寸；每次可能为新窗口默认值；不提供最小化/最大化。证据：`win_frontend/SettingsPage.xaml.cs:64-65`、`win_frontend/QuickPanel.xaml.cs:85-93`。

### 11.3 个性化（入口：设置 → 个性化）

- **11.3.1 语言 (Language)** — 键 `language`，下拉：简体中文、繁體中文、English、日本語；说明“重启软件后生效”。行为：启动时 `UiLanguage.Initialize` 加载；选择立即保存，但当前窗口中文直到下次启动（详见第 15 节）。证据：`win_frontend/SettingsPage.xaml.cs:68-69`、`win_frontend/App.xaml.cs:81`、`win_frontend/UiLanguage.cs:24-45`。
- **11.3.2 外观模式** — 键 `appearance_mode`，默认回退读取旧键 `theme_mode`（默认 `system`）；选项“跟随系统”“浅色模式”“深色模式”。行为：跟随系统时读取 HKCU `AppsUseLightTheme`；系统主题变化时（`SystemEvents.UserPreferenceChanged`）自动刷新主窗口/已打开快速面板。证据：`win_frontend/SettingsPage.xaml.cs:70-72`、`win_frontend/LibrarySnapshot.cs:42-48`、`win_frontend/Desktop/DesktopSession.cs:114-124`。
- **11.3.3 主题颜色** — 键 `light_theme_key`、`dark_theme_key`，默认 `white`；选项 7 个：白色、黑色、胭脂红、天空蓝、薰衣草紫、鼠尾草绿、暮霞杏橙；分别设置加强色/背景。立即应用到主窗口/快速面板/对话框/所有 Fluent 菜单（含托盘），菜单颜色跟随主题混合。证据：`win_frontend/SettingsPage.xaml.cs:73-84`、`win_frontend/Runtime/LibraryPalettes.cs:8-17`、`win_frontend/Controls/FluentTheme.cs:21-56`、`win_frontend/Controls/FluentMenuPalette.cs:15-34`。
- **11.3.4 使用系统默认字体** — 键 `use_system_font`，默认关。行为：关闭时使用 `Segoe UI, Microsoft YaHei`；开启时用 `SystemFonts.MessageFontFamily`；应用于主窗口/快速面板/对话框和菜单；代码层无需重启即可在下次应用外观时更新。**注意**：`Localization/en.json` 的旧文案称“更改后需重启”，但当前 `SettingsPage` 不再显示该说明且代码即时应用；最终表现需实机确认。证据：`win_frontend/SettingsPage.xaml.cs:85`、`win_frontend/Controls/FluentTheme.cs:8-18`、`win_frontend/Controls/PanelAppearance.cs:13-32`。
- **11.3.5 关闭动画** — 键 `disable_animations`，默认关。行为：开启后整体禁用 Fluent 动效；即使未开启，系统 `ClientAreaAnimation` 关闭时也禁用动效。证据：`win_frontend/SettingsPage.xaml.cs:86`、`win_frontend/Controls/FluentMotion.cs:27-32`。
- **11.3.6 显隐动画时长（毫秒）** — 键 `surface_animation_duration`，范围 0–300ms，默认 100ms，步进 10；控件强制保留滑块（`keepSlider=true`）；设为 0 不播放显隐过渡；“关闭动画”优先。证据：`win_frontend/SettingsPage.xaml.cs:87-89`、`win_frontend/LibrarySnapshot.cs:20-23`、`win_frontend/Controls/FluentMotion.cs:157-170`。
- **11.3.7 缩略图大小** — 键 `thumbnail_size`，40–300，默认 120，步进 10；作用于主图库（Ctrl+滚轮 60–300）。证据：`win_frontend/SettingsPage.xaml.cs:90`、`win_frontend/MainWindow.xaml.cs:126,133`。
- **11.3.8 列表模式下侧边栏图标大小** — 键 `sidebar_icon_size`，12–40，默认 20，步进 1；只影响列表模式；图标网格使用单独键。证据：`win_frontend/SettingsPage.xaml.cs:91`、`win_frontend/MainWindow.xaml.cs:305`。
- **11.3.9 显示设置入口** — 键 `show_setting_button`，默认开；控制主工具栏设置齿轮按钮的显隐；隐藏后仍可通过托盘进入。证据：`win_frontend/SettingsPage.xaml.cs:92`、`win_frontend/MainWindow.xaml.cs:118-120,215`。
- **11.3.10 显示多选入口** — 键 `show_multi_select_button`，默认开；控制工具栏“批量选择”按钮显隐。证据：`win_frontend/SettingsPage.xaml.cs:93`、`win_frontend/MainWindow.xaml.cs:112-114,214`。
- **11.3.11 背景图片** — 入口：设置 → 个性化 → “选择图片…”/“移除”。行为：选择时打开图片选择器（过滤器 `*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.tif;*.tiff`）；`ChangeWallpaper` 异步保存；移除按钮只在库有背景资源时可用；只保存管理副本 `data/appearance/window-background`，原图不动；主/快速面板共用；失败内联提示“背景图片”。**代码层限制**：后端 `ManagedWallpaper` 只接受 PNG/JPEG/WebP/GIF 签名（GIF 可用但不在选择器过滤器）；BMP/TIF 虽在选择器内，但会因后端不接受而报错/失败（需实机确认最终提示）。详见第 14 节。证据：`win_frontend/SettingsPage.xaml.cs:94-111`、`win_frontend/MainWindow.Settings.cs:81-97,140-153`、`win_frontend/Runtime/ManagedWallpaper.cs:41-49`。
- **11.3.12 背景模糊度/亮度/遮罩不透明度** — 键 `wallpaper_blur`（0–40，默认 0，步进 1）、`wallpaper_brightness`（-100–100，默认 0，步进 5）、`wallpaper_overlay_opacity`（0–100，默认 20，步进 5）。行为：仅当背景存在且成功解码时这三个选项才显示；拖动时通过 `preferences.Preview` 实时应用到主窗口，松手提交后持久化；保存后快速面板也应用；“遮罩不透明度”0 完全关闭；亮度负值变暗、正值变亮。证据：`win_frontend/SettingsPage.xaml.cs:103-111,154-158`、`win_frontend/MainWindow.Settings.cs:93-97`、`win_frontend/Controls/PanelAppearance.cs:35-43`、`win_frontend/Controls/WallpaperSurface.xaml.cs:91-117`。

### 11.4 高级设置（入口：设置 → 高级设置）

- **11.4.1 图标模式悬浮提示** — 键 `show_sidebar_tooltip`，默认开；仅在侧栏折叠为仅图标（列表宽度 <100 或图标网格）时启用 tooltip；设置变化后刷新 tooltip。证据：`win_frontend/SettingsPage.xaml.cs:114`、`win_frontend/MainWindow.xaml.cs:313,417-421`。
- **11.4.2 发送时将静态图转为GIF** — 键 `convert_static_to_gif`，默认开；只影响发送剪贴板的静态 PNG/JPG/JPEG/WebP；GIF/APNG/动态 WebP 不变；转换失败回退；设置变更后重建发送准备器。证据：`win_frontend/SettingsPage.xaml.cs:115-116`、`win_frontend/Desktop/StickerSendMedia.cs:16-50`、`win_frontend/Desktop/DesktopSession.cs:158-162`。
- **11.4.3 悬停预览延迟** — 键 `preview_delay`，0–5000ms，默认 500，步进 50；同时作用于主图库/快速面板悬停预览。证据：`win_frontend/SettingsPage.xaml.cs:117`、`win_frontend/PreviewPopup.cs:27-70`。
- **11.4.4 最近使用记录上限** — 键 `recent_limit`，1–999，默认 30，步进 1；影响快速面板空搜索显示条数和 `recent` 写入截断；主图库没有“最近”页面。证据：`win_frontend/SettingsPage.xaml.cs:118`、`win_frontend/LibrarySnapshot.cs:19-23`、`win_frontend/QuickPanelResults.cs:15-25`。
- **11.4.5 唤醒快捷键** — 键 `global_hotkey`，默认 `ctrl+shift+e`；热键录入规则/冲突/错误见 1.3。证据：`win_frontend/SettingsPage.xaml.cs:119`、`win_frontend/Desktop/GlobalHotkey.cs`。
- **11.4.6 快速面板快捷键** — 键 `quick_panel_hotkey`，默认 `alt+2`；同上。证据：`win_frontend/SettingsPage.xaml.cs:120`。
- **11.4.7 旧图库维护** — 卡片“旧图库维护”，说明“备份旧数据、迁移到SQLite、清理失效记录并补全索引”，按钮“维护…”。行为：弹出确认“备份索引和原始数据记录后，迁移旧数据、清理失效记录，并重建索引。不会删除图片。继续吗？”；进度卡片；完成后对话框显示“维护完成。”或“维护已完成，有 N 张图片未能编入索引。”并附“备份位置”；失败弹错误。此操作只做索引/JSON 备份和迁移，不备份原图；详见第 13 节。证据：`win_frontend/SettingsPage.xaml.cs:122-126`、`win_frontend/MainWindow.Settings.cs:110-138`。
- **11.4.8 关于软件入口** — 卡片“关于软件”，按钮“打开”，进入 About 页。证据：`win_frontend/SettingsPage.xaml.cs:128-131`、`win_frontend/MainWindow.Settings.cs:101-106`。

### 11.5 设置页没有暴露的持久化设置

| 键 | 默认/范围 | 设置入口 | 说明/证据 |
|---|---|---|---|
| `sidebar_is_grid_mode` | false | 双击“全部表情” | 侧栏列表/网格切换；`MainWindow.xaml.cs:94,268-274` |
| `sidebar_width_list` | 140，60–400 | 拖动侧栏宽度 | 列表模式宽度；`MainWindow.xaml.cs:220-246` |
| `sidebar_width_grid` | 300，60–400 | 拖动侧栏宽度 | 网格模式宽度；`MainWindow.xaml.cs:220-246` |
| `category_grid_icon_size` | 64，20–200 | 侧栏网格 Ctrl+滚轮 | `MainWindow.xaml.cs:222,248-266` |
| `quick_panel_thumbnail_size` | 72，40–200 | 快速面板 Ctrl+滚轮 | 不在设置页；`QuickPanel.xaml.cs:13,74`、`MainWindow.Settings.cs:25-26` |
| `wechat_data_path` | 空 | 微信页选择缓存目录/发现 | 绝对路径；`LibraryPreferences.cs:61-62` |
| `wechat_save_path` | 空 | 微信页选择导出目录 | 同上 |
| `qq_data_path` | 空 | QQ 页选择缓存目录/发现 | 同上 |
| `qq_save_path` | 空 | QQ 页选择导出目录 | 同上 |
| `tg_save_path` | 空 | TG 页选择下载目录 | 同上 |
| `tg_batch_save_path` | 空 | 批量打包页开始/浏览 | 同上 |
| `theme_mode` | — | 无（旧键） | 仅作为 `appearance_mode` 缺失时读取；`LibrarySnapshot.cs:42-48` |

### 11.6 设置页的保存失败和交互细节

- **11.6.1 失败恢复** — 行为：保存失败时回滚预览、停止布局保存、丢弃当前设置页编辑并重建页面（保留用户仍在原设置页的导航位置，但输入丢失），弹错“设置”。证据：`win_frontend/MainWindow.Settings.cs:168-195`。
- **11.6.2 快捷键录制的生命周期** — 焦点进入快捷键输入框时暂停全局热键；离开/离开设置页重新绑定；冲突回滚并弹“快捷键冲突 / 两个快捷键不能相同”。证据：`win_frontend/SettingsPage.xaml.cs:312-356`、`win_frontend/MainWindow.Settings.cs:35-40,98`。
- **11.6.3 数字输入/滑块提交** — 行为：数字框支持 Enter、向上/向下箭头步进、失焦提交、越界钳制；滑块只在左键松开/失去捕获提交，拖动中只更新预览；无效文本回滚原值。证据：`win_frontend/SettingsPage.xaml.cs:236-294`。
- **11.6.4 页面工作与离开** — 设置页路由绑定 `galleryWork`，离开前刷新设置；在设置页触发的维护等操作会阻塞离开（根据 `OperationScope` 策略）；设置页本身没有“应用/取消”整体按钮。证据：`win_frontend/MainWindow.Settings.cs:35-40,110-138`。

## 12. 关于软件与更新

- **12.1 入口/页面** — 入口：设置 → 关于软件 → “打开”；页面标题“关于软件”，可滚动。页眉/页面栈由宿主管理；返回/Esc 取消正在进行的更新检查，下载/更新任务按页面工作策略处理。证据：`win_frontend/MainWindow.Settings.cs:101-106`、`win_frontend/AboutPage.xaml:16-97`、`win_frontend/AboutPage.xaml.cs:25-82,177-183`。
- **12.2 软件信息卡** — 内容：应用 logo、`SuzuEmojy`、副标题“Windows 本地表情包管理工具”、徽章（动态版本号、GPL-3.0、Windows 10/11、WPF）；按钮“项目主页”“检查更新”“下载更新…”（默认隐藏）、“打开发布页”。证据：`win_frontend/AboutPage.xaml:19-42`、`win_frontend/AboutPage.xaml.cs:57-63`。
- **12.3 作者/交流群** — 内容：“关于作者与个人介绍”标题、作者 IxinorTyan、独立开发者徽章、作者自述、按钮“作者主页”“QQ 交流群：834586488”（点击复制群号）；复制失败弹错误，代码层复制成功没有成功提示。证据：`win_frontend/AboutPage.xaml:46-59`、`win_frontend/AboutPage.xaml.cs:64-67`。
- **12.4 功能/默认表情/致谢/许可** — 内容：“核心功能与特性”6 项（全局瞬时呼出、关键词检索、智能归类整理、QQ 聊天表情提取、TG 贴纸快速解析、高清悬停与防文件化）；“关于默认表情包”说明 Suzu 可自由删除/替换；“致谢与鸣谢”4 个项目（PyQt-Fluent-Widgets、wechat-emoticon-exporter、QQFavoriteExtract、tg_sticker_downloader），每个卡片有“访问仓库”；“开源协议与声明”：GPL-3.0 按钮打开 GitHub LICENSE、三条声明、版权声明。证据：`win_frontend/AboutPage.xaml:61-94`、`win_frontend/AboutPageContent.cs:11-27`、`win_frontend/AboutPage.xaml.cs:58-75`。
- **12.5 版本号** — 行为：读取 `AboutPage` 程序集 `AssemblyInformationalVersionAttribute`，取 `+` 前部分，缺失回退 `2.0.2`；显示“版本 + 当前版本”。证据：`win_frontend/AboutPage.xaml.cs:22-23,57`、`win_frontend/SuzuEmojy.Windows.csproj:10`。
- **12.6 链接行为** — 入口：页面按钮。行为：使用 `Process.Start(UseShellExecute=true)` 打开项目主页 `https://github.com/IxinorTyan/SuzuEmojy`、作者主页、发布页 `.../releases`、许可 `.../blob/main/LICENSE`、致谢项目 GitHub；失败在状态区显示“打开链接失败”警告。没有内置浏览器。证据：`win_frontend/AboutPage.xaml.cs:60-80`、`win_frontend/Desktop/DesktopLinks.cs:9-17`。
- **12.7 检查更新** — 入口：“检查更新”。行为：手动触发，不随启动自动联网；检查中禁用按钮、显示“检查更新 / 正在检查…”（持久提示）、清空 notes/隐藏下载按钮；38 秒超时；调用 GitHub `releases/latest`；只接受稳定版 `v2.x.y`（不是 draft/prerelease），并且比当前版本新；必须存在名称精确为 `SuzuEmojy-Windows-<version>-win-x64-system-runtime.zip`、状态 uploaded、SHA-256 digest 合法、大小 ≤20,000,000 字节、下载地址为 GitHub releases 路径；无更新提示“没有可用的 Windows 2.x 更新。”，有更新提示“发现新版本 + version”并显示 release notes（最多 16,000 字符）；超时/网络/校验失败提示“检查更新失败”及相应说明。证据：`win_frontend/AboutPage.xaml.cs:84-123`、`win_frontend/Runtime/WindowsReleaseService.cs:31-73`。
- **12.8 下载更新** — 入口：“下载更新…”（有可用版本且 release.Name 存在时显示；“重启并安装”是在已下载校验后）。行为：
  - 在“可更新安装”（便携包外层启动器 + 更新器）中：下载到 `.suzu-update-payload/update.zip`，校验大小/SHA-256/包布局；成功后显示标题“下载及校验完成”及“版本 x 已就绪。安装不会修改图库。”，按钮变“重启并安装”；再点则先确保无写入/无最近记录/预热完成，禁用窗口，启动更新器并退出；失败提示“无法安装更新”，失败原因写入状态/Trace；用户再次点检查更新会清除已暂存的更新。
  - 非可更新（源码/非便携布局或数据与程序目录重叠）：按钮仍叫“下载更新…”，另存为 ZIP 对话框，路径必须在图库外；仅校验并保存，完成后提示“请解压到新目录；不会覆盖当前安装或图库。”。
  - 下载支持取消（离开页面/进度）和 15 分钟 deadline；进度百分比、状态文字；下载失败不破坏现有安装。
  证据：`win_frontend/AboutPage.xaml.cs:28-41,125-175`、`win_frontend/Runtime/WindowsReleaseService.cs:75-145`、`win_frontend/Runtime/UpdateInstallation.cs:27-90`、`win_frontend/Desktop/DesktopSession.cs:653-671`。
- **12.9 更新安装范围/限制** — 行为：只对 `WindowsInstall.Updatable` 且存在启动器、非 UNC 根、数据不在程序/更新暂存目录内时可安装；数据/图库不会被更新器替换；源码直接运行仅支持检查/下载，不支持一键安装；更新器启动后 `Application.Shutdown()`；无法启动更新器时恢复窗口；未完成下载/校验不显示安装按钮；没有自动后台更新。证据：`win_frontend/Runtime/UpdateInstallation.cs:27-40,50-90`、`win_frontend/AboutPage.xaml.cs:28-42`、`win_frontend/AboutPage.xaml.cs:132-175`。
- **12.10 重新检查/取消** — 行为：下载或检查可离开页面取消；下载失败后可重试；检查更新按钮只在下一次检查前禁用；状态提示区分“检查失败/下载失败/无法安装”；页面 `Cancel()` 只取消检查，不劫持下载工作。证据：`win_frontend/AboutPage.xaml.cs:177-183`、`win_frontend/AboutPage.xaml.cs:84-123,132-175`。

## 13. 旧图库维护、迁移与恢复

- **13.1 图库数据布局** — 入口：无 UI，随图库目录。关键文件：`images/` 原图；`config.json` 设置；`categories.db/json` 与 `category_icons.json` 分类/图标；`metadata.db/json` 关键词；`order.db/json` 排序；`recent.db/json` 最近；`features.db` 特征/导入索引；`inbox/`；`cache/`（其中 `similarity-v1.db`、`gif_output/`）；`maintenance-backups/`；`appearance/window-background`；`window-placement.windows.json`；`.suzu-library.lock`；`.windows-library-maintenance-v1`、`.windows-library-refurbish-v1` 回执。证据：`win_frontend/Runtime/LibrarySnapshotReader.cs:20-67,148-160,216-228`、`win_frontend/Runtime/NativeLibraryMaintenance.cs:14-19`、`win_frontend/Desktop/WindowPlacementStore.cs:10-12`、`win_frontend/Desktop/InboxMonitor.cs:20-25`、`win_frontend/Desktop/DesktopSession.cs:77-90`、`win_frontend/Runtime/ManagedWallpaper.cs:10-13`。
- **13.2 启动首次维护（一次性）** — 入口：首次打开有内容的旧图库（`StartupLibraryMigration.ShouldReportMaintenance`）。行为：在后台执行 `NativeLibraryMaintenance.RunOnce`：检查是否存在旧 JSON/数据库，无内容且无旧数据则不做；将已有的 6 个 JSON 镜像和 5 个 DB 备份到 `maintenance-backups/<时间戳>-<Guid前缀>`（数据库用 SQLite BackupTo，JSON 复制）；把 `hashes.json`/`metadata.json`/`categories.json`/`category_icons.json`/`order.json`/`recent.json` 迁移为对应 SQLite；清理指向已不存在图片的索引记录；确保 `recent.db` 有 `used_at`/`updated_at` 兼容结构；维护镜像 JSON；建立相似图缓存与特征/导入索引；成功后写 `.windows-library-maintenance-v1` 回执，后续启动不再重复。反馈：完成后在可见主窗口显示图库内提示“图库维护完成 / 首次后台维护已完成。”或失败时“图库维护未完成 + 错误”，隐藏/自启动则托盘气泡；错误只 Trace 并保留旧图库。证据：`win_frontend/Runtime/StartupLibraryMigration.cs:16-20`、`win_frontend/Runtime/NativeLibraryMaintenance.cs:23-56,58-166`、`win_frontend/Desktop/DesktopSession.cs:215-250`。
- **13.3 启动图库翻新（一次性，更重）** — 入口：首次打开含图片、且没有 `.windows-library-refurbish-v1` 回执的图库。行为：在后台用原图库快照构建下一版图库（原图库暂作只读视图）；静态图长边 >720 时按导入规则缩小并另存 PNG，非 `.png` 改名 `.png`（重名后缀）；多帧 GIF/APNG/动画 WebP、未超尺寸图、不可读文件**保留原文件/原字节**；标记为已在局域网同步历史中的旧身份图，若清洗会改变 sync_key 则保留原文件（`PreservedSyncIdentity`），避免同步误判删除/新增；索引中的名称/引用/分类图标同步重命名，排序/分类/关键词/最近保留；重复内容只在 `refurbish-report.json` 中报告，**不删除/不合并旧条目**；新图库写入版本回执。备份：切换前把旧图片、DB、JSON 迁到 `maintenance-backups/refurbish-v1-<Guid>/original`（保留）；新目录暂存 `next`；空间不足（至少需源图库副本 + 约 64 MiB 余量）则本次保留旧库、下次重试；中途失败/取消通过 journal 恢复旧版本。重建成功并写完回执后才切换；切换后主窗口失效缩略图并接受新快照；翻新期间图库写操作被禁用，但浏览/搜索/复制/粘贴/拖出仍可用（拖出/发送使用旧库原字节快照），主面板不会显示库写入状态。反馈：完成后按可见性显示“图库维护完成”提示/托盘气泡；失败保持原图库并 Trace，下次启动再试。证据：`win_frontend/Runtime/StartupLibraryRefurbish.cs:58-125`、`win_frontend/Runtime/LibraryRefurbish.cs:71-192,207-250`、`win_frontend/Desktop/DesktopSession.cs:175-259`、`win_frontend/MainWindow.Library.cs:26-29`、`win_frontend/LibraryCommands.cs:65-109`。
- **13.4 手动“旧图库维护”** — 入口：设置 → 高级设置 → 旧图库维护 → “维护…”。行为：确认后（明确“不会删除图片”）先刷新设置并等待写入结束，需仍在设置页且不忙；显示操作进度（“正在备份…”→迁移→清理→索引）；调用 `maintain_library`（`NativeLibraryMaintenance.TryRun`，带备份，默认建索引）；完成后对话框显示错误或“维护完成。”/“维护已完成，有 N 张图片未能编入索引。”并在有备份时追加“备份位置”；失败错误框。此操作每次可重复执行；备份只包括 JSON/DB，不包括原图。证据：`win_frontend/MainWindow.Settings.cs:110-138`、`win_frontend/SettingsPage.xaml.cs:122-126`、`win_frontend/Runtime/NativeLibraryMaintenance.cs:58-166`。
- **13.5 旧图库放错位置提示** — 入口：便携版启动发现旧 1.x 库在外层 `bin/data` 而当前外层 `data` 为空（非自启动/非自定义数据）。行为与按钮见 1.1.8；只做提示和打开安装目录，不自动移动数据。证据：`win_frontend/Runtime/StartupLibraryMigration.cs:9-14`、`win_frontend/Desktop/DesktopSession.cs:184-213`。
- **13.6 索引恢复失败提示** — 入口：启动/操作时 `IndexEditRecovery.Recover` 失败。行为：显示错误消息，明确建议保留整个图库和恢复日志、不要用旧版打开、可把 `data/images` 复制到图库外抢救；退出。恢复机制为 `.index-edit-journal.json` + 临时 JSON/备份，SQLite 内标记事务，保证 JSON/SQLite 双写失败可回滚。证据：`win_frontend/App.xaml.cs:66-76`、`win_frontend/Runtime/IndexEditRecovery.cs:12-80,82-120`。
- **13.7 备份/回执/兼容性** — 行为：启动维护回执 `.windows-library-maintenance-v1`、翻新回执 `.windows-library-refurbish-v1`；翻新报告 `refurbish-report.json`（字段 LongEdge/Images/Recleaned/Resized/PreservedAnimations/UnchangedBecauseUnreadable/PreservedSyncIdentity/Renames/ExactDuplicateGroups）；旧 JSON 使用 UTF-8 BOM 兼容；`recent.db` 同时兼容 `used_at`（1.x）与 `updated_at`，读取时若 `updated_at` 查询失败回退 `used_at`，维护时才迁移；`config.json` 保留未知键/类型；旧版 1.x 的 `bin/data` 需用户手工复制。证据：`win_frontend/Desktop/DesktopSession.cs:215-250`、`win_frontend/Runtime/NativeLibraryMaintenance.cs:19-21`、`win_frontend/Runtime/LibraryRefurbish.cs:18-21`、`win_frontend/Runtime/LibrarySnapshotReader.cs:45-46,148-160`、`win_frontend/Runtime/LibraryPreferences.cs:9-37`、`docs/windows-migration-audit.md:26-30`。
- **13.8 翻新期间的只读/写入策略** — 行为：翻新进行时所有 `LibraryEdits` 写入、删除、导入等被 `LibraryBusy` 阻止（命令入口直接返回或 UI 禁用）；读取/缩略图/预览/搜索仍可用；发送/拖出通过 `CaptureRefurbishingImage` 从旧图库取稳定字节；完成后清空缩略图缓存并替换快照。证据：`win_frontend/MainWindow.Library.cs:26-30,105`、`win_frontend/LibraryCommands.cs:85-109`、`win_frontend/Desktop/DesktopSession.cs:428-437,458-461`、`win_frontend/MainWindow.Library.cs:194-198`。
- **13.9 数据丢失边界** — 行为：旧图库维护/翻新只处理索引/设置/图片清洗与备份，不删除图片；用户主动删除图片才会永久删除；QQ 缓存清理仅 QQ 子页主动确认后移到 Windows 回收站；普通图片导入不删除源文件（收件箱除外）；备份不包含原图，升级前需自行保留整份 data。证据：`win_frontend/Runtime/NativeLibraryMaintenance.cs:85-105`、`win_frontend/Runtime/StartupLibraryRefurbish.cs:99-113`、`win_frontend/Runtime/LibraryDeletion.cs:150-170`。
- **13.10 独立的图库翻新工具（非 WPF UI）** — 入口：仓库的 `win_refurbisher`（不在本 WPF 进程内，无本页面入口）；可把旧 `data` 重建为新目录并输出报告；支持只读备份模式；不覆盖原图库。WPF 侧只在启动时自动翻新，或设置页“维护”（不重建新目录）。证据：`docs/windows-library-refurbish.md`、`win_frontend/SuzuEmojy.Windows.csproj:18`（`InternalsVisibleTo SuzuEmojy.LibraryRefurbisher`）。
- **13.11 启动顺序摘要** — 行为：单实例/封包检测 → 图库锁 → 索引/翻新/LAN 恢复 → 读快照 → 语言 → 主窗口 → 桌面会话/托盘/热键 → 可选显示主窗口 → 若图库有内容则后台翻新 → 收件箱启动 → 一次性维护 → 预热索引/导入索引 → 完成后按可见性反馈。证据：`win_frontend/App.xaml.cs:33-100`、`win_frontend/Desktop/DesktopSession.cs:175-259`。

## 14. 窗口外观、主题、背景、字体与动画

- **14.1 主题/明暗模式** — 入口：设置 → 个性化。行为：`appearance_mode` 控制浅色/深色/跟随系统；跟随系统依据 Windows `AppsUseLightTheme`，系统切换事件实时更新主窗口/已打开快速面板；主题色从 `light_theme_key`/`dark_theme_key` 取对应 `Colors(Accent, Bg)`，并派生 Ink/Hint/Divider/Hover/滚动条/Search/卡片/字段/预览/提示/快速面板等资源；浅深分别独立选择 7 种内置主题（白/黑/胭脂红/天空蓝/薰衣草紫/鼠尾草绿/暮霞杏橙）；无自定义取色器。证据：`win_frontend/Controls/FluentTheme.cs:21-56`、`win_frontend/Runtime/LibraryPalettes.cs:8-17`、`win_frontend/Controls/PanelAppearance.cs:13-32`、`win_frontend/Desktop/DesktopSession.cs:114-124`。
- **14.2 背景图片** — 入口：设置 → 个性化 → 背景图片 → 选择图片…/移除。行为：保存优化副本 `data/appearance/window-background`（源文件不变）；支持源 PNG/JPEG/WebP/GIF 签名；源像素 ≤64,000,000；存储最长边 ≤2560 且像素 ≤4,000,000（按比例缩小）；JPEG 保留 EXIF 方向并输出 JPEG（质量 92），其余输出 PNG（BGRA）；异常/不支持类型保存失败；主窗口和快速面板共用同一解码位图，快速面板按 7px 圆角裁切，主窗口铺满（`UniformToFill`）；只读取管理副本；移除仅删除副本；选择器过滤 `png/jpg/jpeg/webp/bmp/tif/tiff`（与后端支持不一致，见 11.3.11）；失败在图库内提示“背景图片”。证据：`win_frontend/Runtime/ManagedWallpaper.cs:14-101`、`win_frontend/Controls/WallpaperSurface.xaml.cs:49-88`、`win_frontend/MainWindow.Settings.cs:81-97,140-153`、`win_frontend/SettingsPage.xaml.cs:94-111`。
- **14.3 背景虚化/亮度/遮罩** — 行为：模糊 0–40（BlurEffect，周围 overscan 防止边缘漏色）；亮度 -100–100（黑白遮罩）；遮罩不透明度 0–100（默认 20，覆盖主题底色）；仅使用背景图时显示滑块；拖动时主窗口实时预览，松手提交并持久化；当前值变化才更新资源。证据：`win_frontend/Controls/WallpaperSurface.xaml.cs:91-117`、`win_frontend/Controls/PanelAppearance.cs:35-43`、`win_frontend/SettingsPage.xaml.cs:103-111`。
- **14.4 字体** — 默认 `Segoe UI, Microsoft YaHei`；`use_system_font` 开时改用系统消息字体；应用于主窗口/快速面板/对话框/字体继承的控件和 Fluent 菜单字体资源（`FluentMenuFont`）。证据：`win_frontend/Controls/FluentTheme.cs:8-18`、`win_frontend/Controls/FluentMenuPalette.cs:19-22`、`win_frontend/Controls/PanelAppearance.cs:21-24`。
- **14.5 动画总开关/时长** — 行为：`disable_animations` 开启时全局禁用；`surface_animation_duration` 0–300ms（默认 100）作用于显隐；`FluentMotion` 还受 Windows `SystemParameters.ClientAreaAnimation` 影响；0ms 时面板不播放过渡；`FluentMotion.Observe` 在禁用时把进行中的动画直接结束/回退；菜单、页面、卡片、分类切换、缩放、排序、悬停预览、复制提示分别使用该动效系统；复制提示的右滑和停留时长不受该设置影响。证据：`win_frontend/Controls/FluentMotion.cs:18-32,157-170`、`win_frontend/Controls/InlineNotice.xaml.cs:17-57`、`win_frontend/Controls/PanelWindowLifecycle.cs:160-213`。
- **14.6 面板显隐/输入拦截细节** — 行为：主/快速面板共用 `PanelWindowLifecycle`：先 `ShowActivated=false`、透明显示，再按需请求前台；等待 WPF 完成至少两个不同时间戳的渲染回调后才开始淡入；隐藏时先渐隐并在淡出期间加 `WS_EX_TRANSPARENT` + `WS_EX_NOACTIVATE` 拦截输入，等待透明帧提交后 `Hide()`；关闭/重新打开会取消旧定时器；Windows 桌面过渡被禁用（避免双重动画）；主面板和快速面板保留已解码缩略图；退出/隐藏时可从当前透明度反向唤起。证据：`win_frontend/Controls/PanelWindowLifecycle.cs:15-303`。
- **14.7 主窗口/快速面板视觉差异** — 主窗口 `WindowStyle=None`、`AllowsTransparency=True`、自定义 32px 标题栏/5px 可缩放边框、无圆角根（白底/背景图）；快速面板 `ResizeMode=NoResize`、`ShowInTaskbar=False`、`Topmost=True`、根边框圆角 8、背景 `QuickPanelSurface`（主题底色 240 alpha）、背景图 7px 圆角、始终置顶；页面与菜单共用主题资源；滚动条为悬浮/自动显示样式。证据：`win_frontend/MainWindow.xaml:1-31`、`win_frontend/QuickPanel.xaml:1-37`、`win_frontend/Controls/FluentScroll.xaml`。
- **14.8 预览/DPI** — 行为：悬停预览按当前窗口 DPI 计算像素，超出屏幕工作区会缩放卡片，不能点击；快速面板放置按目标显示器 DPI 缩放并用工作区限制；页面和滚动区域在 100%–高 DPI 下使用 WPF 设备无关单位并取当前 DPI。证据：`win_frontend/PreviewPopup.cs:109-131`、`win_frontend/Desktop/CursorPlacement.cs:12-37`、`win_frontend/SimilarityPage.xaml.cs:463`。
- **14.9 没有 Mica** — 状态：代码中没有 `Mica`/`DwmSetWindowAttribute` 的背景材质启用逻辑；背景由主题色 + 可选图片实现。文档也注明未直接迁移 Mica。证据：`win_frontend/MainWindow.xaml:25-30`、`win_frontend/Controls/WallpaperSurface.xaml.cs`、`docs/windows-migration-audit.md:18`。
- **14.10 键盘/辅助功能外观** — 行为：窗口层阻止 Alt 单独触发 WPF 焦点提示（保留 Tab 导航焦点提示）；主图库/工具栏/搜索/选择条等设置 AutomationProperties Name；图库卡片名称、操作进度与状态 live region；焦点返回规则；高对比度未发现专门处理（需实机确认）。证据：`win_frontend/Controls/FluentKeyboard.cs:8-20`、`win_frontend/MainWindow.xaml.cs:67-71`、`win_frontend/Controls/InlineNotice.xaml.cs:54-55`、`win_frontend/Controls/FluentPageHost.xaml.cs:139-151`。



## 15. 语言

- **15.1 可选语言** — 入口：设置 → 个性化 → 语言 (Language)。值：`zh` 简体中文、`zh_TW` 繁體中文、`en` English、`ja` 日本語；默认 `zh`，非法值被 `Normalize` 回退为 `zh`。界面显示“重启软件后生效”。证据：`win_frontend/SettingsPage.xaml.cs:68-69`、`win_frontend/UiLanguage.cs:12-25`。
- **15.2 加载/切换时机** — 行为：`App.OnStartup` 在读取设置后、创建窗口前调用 `UiLanguage.Initialize`；翻译文件作为嵌入式资源加载（`Localization/*.json`，简体中文使用源字符串，不加载文件）；当前运行期间不重新初始化语言，因此改语言后需重启；缺失键返回原中文字符串；非语言 choice 的界面使用 `UiLanguage.T`/`LocalizedText`/格式化 `F`；文件名、分类夹名、协议键不翻译。证据：`win_frontend/App.xaml.cs:81`、`win_frontend/UiLanguage.cs:26-55`、`win_frontend/SuzuEmojy.Windows.csproj:16`、`win_frontend/Controls/FluentPageHost.xaml.cs`。
- **15.3 覆盖范围（已核实）** — 主要窗口、工具栏、设置页、导入导出页、QQ/微信/TG 子页、相似度页、关于页、托盘菜单、提示/错误框中的绝大多数由 `T`/`LocalizedText` 处理或通过界面方法传入；但存在未翻译的硬编码文字，至少包括：LAN 同步对话框标题/按钮/状态/说明（`LanSyncDialog.cs:34-43,60-85,131`），QQ 缓存分组标签（`QqCacheScanner.cs:15-19` 直接作为 UI 标签，未经过 `T`），后端错误/状态字符串（例如 `IndexEditRecovery`、`LibraryEdits`、QQ/TG/微信运行时中的中文错误），以及部分帮助/通知文本。**完整覆盖率需逐界面实机确认**。证据：`win_frontend/LanSyncDialog.cs:34-43,60-85`、`win_frontend/Runtime/QqCacheScanner.cs:15-19`、`win_frontend/Runtime/LibraryEdits.cs:127-138`、`win_frontend/Desktop/DesktopSession.cs:244-249`。
- **15.4 与文档的冲突（已核实）** — `docs/windows-migration-audit.md` 说“简中、繁中、英语、日语切换仍未迁移”，但 `win_frontend` 当前源码已有语言设置与三个翻译 JSON 并接入设置页；本清单按代码将语言切换列为已有功能。证据：`win_frontend/SettingsPage.xaml.cs:68-69`、`win_frontend/Localization/en.json`、`win_frontend/Localization/ja.json`、`win_frontend/Localization/zh_TW.json`、`docs/windows-migration-audit.md:9`。
- **15.5 文本回退/格式** — 行为：`UiLanguage.T(source, context)` 支持可选的 contextual key（`source::context`），但当前大多数调用不带 context；翻译值必须非空否则回退源中文；`UiLanguage.F` 用 `string.Format` 处理占位符；语言代码在设置中校验；`zh` 不依赖翻译文件；缺失嵌入式资源会抛 `InvalidOperationException`（仅在启动加载时）。证据：`win_frontend/UiLanguage.cs:27-45`。
- **15.6 语言与字体/排版** — 默认字体包含 Microsoft YaHei，`use_system_font` 可切换系统字体；部分翻译存在旧 1.x 键（如“单次渲染上限”、旧 TG/QQ 帮助）而当前 UI 不引用，不能当作功能。证据：`win_frontend/Controls/FluentTheme.cs:8-10`、`win_frontend/Localization/en.json`。

## 16. 开机自启动

- **16.1 设置开关** — 入口：设置 → 窗口设置 → 开机自启动。说明“登录 Windows 后自动启动到托盘；移动程序后请重新开启此选项”。行为：勾选时向当前用户 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 写入 `SuzuEmojy` 字符串，值为启动命令；取消时仅当现有值与自身命令一致才删除；勾选会清除 Windows 在 `Explorer\StartupApproved\Run` / `Run32` 中的禁用记录，并验证 `IsEnabled` 成立，否则抛“Windows 未能启用自启动，请检查系统的启动应用设置。”；取消勾选只删除自己的项。证据：`win_frontend/SettingsPage.xaml.cs:62,134-152`、`win_frontend/Desktop/LoginStartup.cs:34-95`。
- **16.2 注册命令/参数** — 行为：`WindowsCommandLine.QuoteArgument(launcher 或当前可执行文件) + " --autostart"`；若使用 `--data` 自定义图库，则追加 `--data <quoted path>`；`--autostart` 本身只影响本次启动显示方式，**不注册**自启动；程序以 `dotnet.exe` 启动时 `ForCurrentProcess` 返回 null，设置页不显示开关；路径字符串超过 260 字符启用失败并报错。证据：`win_frontend/Desktop/LoginStartup.cs:19-29,41-46`、`win_frontend/App.xaml.cs:96`。
- **16.3 读取/禁用状态** — 行为：`IsEnabled` 要求注册表值与自身命令相同且 Windows StartupApproved 未标记禁用；禁用记录的首字节为 3/7 视为禁用；`ClearDisabled` 仅在确为禁用时删除对应值；`Refresh` 在开关加载/点击后刷新；IOException、UnauthorizedAccessException、SecurityException 时开关禁用并显示 tooltip，点击错误触发 `StartupError` 对话框“开机自启动失败”。证据：`win_frontend/Desktop/LoginStartup.cs:57-95`、`win_frontend/SettingsPage.xaml.cs:134-152`。
- **16.4 启动时托盘** — 行为：`--autostart` + 托盘可用时不显示主窗口，只保留托盘/热键（见 1.1.7）；没有托盘则仍显示主窗口；热键不可用用托盘气泡提示。证据：`win_frontend/Desktop/DesktopSession.cs:175-191`。
- **16.5 限制** — 行为：仅当前 Windows 用户登录项，不注册服务/计划任务/系统级启动；移动程序目录或数据路径后需重新启用；如果 Windows 在启动设置中禁用了本项目，开关显示为关，勾选会清理禁用记录；管理员提权场景可能无法读取/写入，按错误处理。证据：`win_frontend/Desktop/LoginStartup.cs:48-95`、`win_frontend/SettingsPage.xaml.cs:134-152`。

## 17. 窗口位置记忆

- **17.1 存储文件** — 入口：自动；主窗口位置写入 `data/window-placement.windows.json`。字段 `X, Y, Width, Height, Display`（显示器标识）。读取文件 >4096 字节/JSON 异常/无效尺寸视为无记录；写入使用临时文件+原子替换，失败只 Trace。与 `config.json` 分离，避免移动窗口触发图库设置刷新。证据：`win_frontend/Desktop/WindowPlacementStore.cs:8-50`、`win_frontend/Desktop/WindowPlacement.cs:8-16`。
- **17.2 启动/显示前校正** — 入口：启动、从托盘/热键重新显示、显示器变化。行为：主窗口 `WindowStartupLocation=Manual`；若上次记录的显示器仍在，按当前可见窗口/上次普通矩形，选择重叠最大的显示器；若完全不在任何显示器的显示区域内，则在主显示器工作区居中；若上次记录的显示器已移除，则在主显示器居中并保留尺寸；若当前窗口最大化且原显示器已移除，则移动到主显示器的最大化位置；最小化/最大化不覆盖普通矩形；窗口移动开始时暂停采样，结束后 250ms 防抖写入。证据：`win_frontend/Desktop/MainWindowPlacement.cs:27-143`、`win_frontend/Desktop/WindowPlacement.cs:24-69`。
- **17.3 显示变化响应** — 行为：处理 `WM_DISPLAYCHANGE`、`WM_DPICHANGED`、`WM_SETTINGCHANGE`(SPI_SETWORKAREA)、`WM_DEVICECHANGE` 后重新校正；位置记录超过 4096 字节/无效不读；不在移动中/应用位置时避免抖动；最大化窗口的位置单独跟踪标识，不写入普通位置；最小化/隐藏前的普通位置仍缓存。证据：`win_frontend/Desktop/MainWindowPlacement.cs:68-143`。
- **17.4 默认尺寸/首次运行** — 行为：无记录时由原生窗口边界取得尺寸（回退 860×640），居中到主显示器工作区；初建时记录一次，后续使用用户位置；启动时不因居中而弹出隐藏主窗口（自启动仍由显示策略决定）。证据：`win_frontend/Desktop/MainWindowPlacement.cs:36-48,63-71`、`win_frontend/Desktop/WindowPlacement.cs:63-69`。
- **17.5 快速面板位置** — 行为：快速面板不在文件中持久化位置；每次显示按当前鼠标和所在显示器工作区放置，默认在光标右下方 10px DIP，越界时翻到左上，再钳制到工作区；按目标显示器 DPI 调整像素尺寸；快速面板的宽高来自设置。证据：`win_frontend/Desktop/CursorPlacement.cs:12-37`、`win_frontend/Desktop/DesktopSession.cs:332-334`。
- **17.6 悬停预览位置** — 行为：悬停预览不持久化；按鼠标位置和显示器工作区偏移，必要时整体缩小/翻转；用当前窗口 DPI 计算像素大小；窗口移动/状态变化时隐藏。证据：`win_frontend/PreviewPopup.cs:101-132,176-179`、`win_frontend/HoverPreviewPlacement.cs`。
- **17.7 源文件/缓存位置** — 行为：位置文件、锁文件、设置都在图库数据目录；快速面板尺寸/位置在内存中不写文件；拖动预览跟随光标（不持久化）。证据：`win_frontend/Desktop/WindowPlacementStore.cs:10-12`、`win_frontend/QuickPanel.xaml.cs:85-93`、`win_frontend/Desktop/DragPreview.cs:68-80`。

## 18. 其他后台/基础设施与副作用

- **18.1 命令调度与串行队列** — 行为：所有库命令经 `LibraryCommandScheduler` 在后台线程启动，按 5 条通道（图库写、缩略图、详情预览、动画、导入索引）各自串行；图库写入统一一条门，预览不会阻塞写入；取消令牌支持在排队/执行中取消；`LibraryCommands.Run` 把 `export_files` 保留在库不可恢复时的抢救路径，其余库命令先恢复编辑日志；`recent` 命令会处理翻新重命名；`wx_*`、`tg_*`、`import_link`、`import_inbox`、`export_zip` 等路由到对应运行时；未知命令返回“无法完成操作，请检查文件格式、图库状态和访问权限。”。证据：`win_frontend/LibraryCommandScheduler.cs:8-44`、`win_frontend/LibraryCommands.cs:127-180`、`win_frontend/Runtime/WindowsLibraryRuntime.cs:12-77`。
- **18.2 页面任务政策/进度合并** — 行为：`OperationScope` 定义 `CancelOnLeave`（只读扫描，离开即取消）、`FinishBeforeLeaving`（不可中断写入，阻止后退）、`CancelAndWait`（协作取消、等待提交结果）；UI 进度通过 `OperationProgressDispatch` 最多约 30 次/秒合并，批量任务行保留独立终态和标题；`OperationProgress` 显示取消、等待数、已取消状态。证据：`win_frontend/OperationScope.cs:7-71`、`win_frontend/OperationProgressDispatch.cs:7-56`、`win_frontend/Controls/OperationProgress.xaml.cs:38-82`。
- **18.3 偏好写入/乐观预览** — 行为：图库写操作（排序、移动、归类、移除、分类顺序）在写入前先生成 `LibraryEditPreview` 乐观显示并播放对应动画；后端结果覆盖快照；失败回滚；`PreferenceState` 区分预览、待写、已确认；设置/布局保存不阻塞界面（发送媒体等按快照更新）；空闲时 `SaveQueuedSettings` 保持顺序。证据：`win_frontend/LibraryEditPreview.cs:25-85`、`win_frontend/MainWindow.Library.cs:101-171`、`win_frontend/PreferenceState.cs`、`win_frontend/MainWindow.Settings.cs:155-195`。
- **18.4 导入/发送身份索引预热** — 行为：启动维护后并行后台执行 `warm_import_indexes`，图库新增图片时再次预热；导入索引持久化在 features.db（文件、GIF 内容、发送/Android 身份表），避免重启重新扫描原图；缩略图/详情使用独立后台解码通道；相关表在删除/翻新时同步清理或重命名。证据：`win_frontend/Desktop/DesktopSession.cs:251-281`、`win_frontend/Runtime/LibraryImportIndex.cs`、`win_frontend/Runtime/LibraryDeletion.cs:91-106`、`win_frontend/Runtime/LibraryRefurbish.cs:207-227`。
- **18.5 图库缓存/锁文件** — 行为：相似图缓存 `cache/similarity-v1.db`（可重建）；发送静态转 GIF 缓存 `cache/gif_output`；收件箱 `.processing`/`failed`；外观背景 `appearance/window-background`；图库独占锁 `.suzu-library.lock`；临时文件用 `.part`/随机命名并清理；索引编辑日志 `.index-edit-journal.json`；翻新 journal；这些都在 `data` 内，备份/迁移时应知晓（缓存/收件箱不随翻新副本迁移）。证据：`win_frontend/Runtime/LibrarySimilarity.cs:32-37`、`win_frontend/Desktop/DesktopSession.cs:77-89`、`win_frontend/Runtime/InboxLibraryImport.cs:18-27`、`win_frontend/Runtime/ManagedWallpaper.cs:84-100`、`win_frontend/Runtime/LibraryRootLease.cs:14-65`、`win_frontend/Runtime/LibraryRefurbish.cs:88-97`。
- **18.6 设置/配置兼容** — 行为：`config.json` 与旧版共享，保存时只合并给定 key，未知设置及其 JSON 类型保留；读取接受 UTF-8 BOM；设置校验失败拒绝写入；保存原子写并清临时文件。图库设置（分类/关键词/排序/最近）同时支持 SQLite 与旧 JSON 镜像读取。证据：`win_frontend/Runtime/LibraryPreferences.cs:9-51`、`win_frontend/Runtime/LibrarySnapshotReader.cs:28-67,148-160`。
- **18.7 单实例/锁/更新门禁** — 见 1.1.1/1.1.3/1.1.6；更新安装需要无写入、无最近待保存、启动预热完成，且程序必须可更新（详见 12.9）。证据：`win_frontend/WindowsInstance.cs:10-23`、`win_frontend/Runtime/LibraryRootLease.cs:56-65`、`win_frontend/Desktop/DesktopSession.cs:653-671`。
- **18.8 网络访问边界（已检索）** — 行为：源码中网络客户端出现在更新检查/下载（GitHub API/释放页）、URL 导入（任意 http/https 直链）、Telegram（api.telegram.org/自填 HTTPS 反代/本地代理）、局域网同步（UDP 发现/TCP TLS）、微信原图恢复（仅 `.qq.com`/`.qpic.cn` CDN，HTTPS 默认端口、无 userinfo、最多 5 次重定向、20 秒、32 MiB、MD5 精确校验）。未发现遥测/自动上传代码。证据：`win_frontend/Runtime/WindowsReleaseService.cs:20-73`、`win_frontend/Runtime/LinkedImageImport.cs:10-117`、`win_frontend/Runtime/TelegramStickerClient.cs`、`win_frontend/Runtime/LanSyncHost.cs`、`win_frontend/Runtime/WeChat/WeChatOriginalDownload.cs:13-77`。
- **18.9 错误/提示系统** — 行为：主图库非模态 `InlineNotice`：普通/成功 2 秒、警告 6 秒、复制确认 4 秒、可持久显示、右滑进入；操作错误在主图库为内联，其他情况为模态 `FluentDialog`；后台操作错误只 Trace；模态框统一样式/键盘 Esc/焦点；使用帮助/操作日志在 540 宽对话框显示只读文本，可复制/清空。证据：`win_frontend/Controls/InlineNotice.xaml.cs:12-58`、`win_frontend/MainWindow.Library.cs:180-185`、`win_frontend/Controls/FluentDialog.xaml.cs:17-183`。
- **18.10 剪贴板/键鼠底层** — 行为：发送使用原生 `CF_HDROP` + `CF_DIBV5` 的多格式剪贴板，记录剪贴板序列/所有者；自动粘贴用 `SendInput` 发送 Ctrl+V 并校验前台/焦点/修饰键；全局热键使用单独消息窗口 `RegisterHotKey`，不依赖面板可见；`WindowsInput` 会排除桌面、任务栏和资源管理器类窗口作为粘贴目标；Alt 键单独按下不触发 WPF 菜单模式。证据：`win_frontend/Desktop/FileClipboard.cs`、`win_frontend/Desktop/WindowsInput.cs:10-132`、`win_frontend/Desktop/GlobalHotkey.cs:83-126`、`win_frontend/Controls/FluentKeyboard.cs:6-20`。
- **18.11 收件箱/后台维护的启动依赖** — 行为：收件箱监视器在首次维护成功后启动；启动维护/翻新/恢复都在 UI 仍可交互时进行，翻阅/预览不阻塞；启动失败统一弹错误并退出。证据：`win_frontend/Desktop/DesktopSession.cs:215-259`、`win_frontend/App.xaml.cs:66-106`。
- **18.12 其他无 UI 的功能入口** — 行为：`--verify-install` 自检、`--trace-panel-wake`、`--trace-wechat-drag`、`--autostart`、`--data`；`WindowsInstance.IsRunning` 给启动器防重复；`UpdateGate` 防更新冲突；`LibraryRootLease` 跨会话锁；`IndexEditRecovery`/翻新 journal 恢复。没有命令行帮助界面；没有调试 UI。证据：`win_frontend/App.xaml.cs:20-30,53-64`、`win_frontend/WindowsInstance.cs:26-36`、`win_frontend/App.xaml.cs:39-45`、`win_frontend/Runtime/LibraryRootLease.cs`。



## 19. 需要特别注意的长尾功能（专项）

1. **QQ 缓存回收站（不是图库删除）**：只对 QQ 选中项，先内联确认，再校验扫描时文件身份与图片可解码性、商店表情可恢复性，且限定在 QQ 缓存边界内，最后调用 Windows Shell 静默移入回收站；文件已变化/无法验证的保留；成功后从结果列表移除、不修改图库副本；不可取消。证据：`win_frontend/ExternalStickerPage.Cleanup.cs:14-64`、`win_frontend/Runtime/QqStickerOperations.cs:66-107`、`win_frontend/Runtime/WindowsRecycleBin.cs:10-53`。
2. **QQ 缓存分组语义**：`收藏的图片（含聊天图片）` = `pic`，只遍历 `Ori`，收藏与聊天接收图混在一次扫描无法区分；`商店表情` 需 XOR 恢复 GIF；普通分组按“子目录+去 `_N` 文件名”分组并取最高分，可能比客户端多；支持自定义分组。证据：`win_frontend/Runtime/QqCacheScanner.cs:15-18,61-104,211-229`、`win_frontend/Runtime/QqCacheDiscovery.cs:34-50`。
3. **TG 批量打包**：逐行链接、分隔行处理、解析/下载/入库/打包串联、重名分类与输出名自动后缀/不覆盖、失败继续、取消保留已完成 ZIP 与入库图片、每行状态/详情、预取下一包、双击/Enter 看详情。证据：`win_frontend/TelegramBatchPage.xaml.cs:45-58,74-139`、`win_frontend/Runtime/TelegramStickerOperations.cs:187-270`。
4. **TG 单包资源包导出**：默认包标题作 ID，可改；ID 同时作为分类名和 ZIP 文件名；处理全部已解析贴纸（忽略勾选与下载格式）；同名分类已有贴纸一起打包；`TG.txt` 写源链接；不能入库的原文件放 `originals/`；覆盖前需确认，只有新包成功生成才替换；失败/空包不清空图库。证据：`win_frontend/ExternalStickerPage.xaml.cs:366-395`、`win_frontend/Runtime/TelegramStickerOperations.cs:135-185`、`win_frontend/Runtime/ExchangeV1Export.cs:270-292`。
5. **TG 连接默认/安全边界**：UI 字段不落库；字段为空才读环境变量或构建内置 Token/反代对；API 反代必须 HTTPS；本地代理协议/端口校验；net48 非 HTTP 代理需 `curl.exe`；API/文件有限大小与 10 秒单请求超时；日志/错误会抹掉 token/代理；官方直连与反代切换规则；默认没有自动检查更新。证据：`win_frontend/Runtime/TelegramConnectionDefaults.cs:12-22`、`win_frontend/Runtime/TelegramStickerClient.cs:43-97,218-234`、`win_frontend/ExternalStickerPage.xaml.cs:87-122,483-490`。
6. **WeChat 私有拖拽与多开**：仅无标准载荷的微信拖拽走原生；进程发现每 2 秒、按来源 PID/账号隔离、无固定多开上限、同 PID 换账号、首次未创建拖拽对象需重试、一个资源标识约束、当前拖拽优先；标准文件/位图/链接始终优先普通导入。证据：`win_frontend/Desktop/WeChatOleDropBridge.cs:60-118`、`win_frontend/Desktop/WeChatNativeDragSource.cs:66-150,209-250`、`win_frontend/Desktop/WeChatDragCapture.cs`、`win_frontend/MainWindow.WeChat.cs:15-41`。
7. **WeChat 精确原图身份链**：优先按资源 ID 匹配图库已有原图；Android 单帧 GIF 发送身份（保留色/量化/透明索引/LZW）；CDN 原图仅 `qq.com/qpic.cn`、HTTPS 默认端口、最多 5 次重定向、20 秒、32 MiB、MD5 必须等于资源 ID；不使用另一份 `externurl`/有损缓存；多候选/文件变化/歧义不合并；发送缓存清除后该关联不可恢复。证据：`win_frontend/Runtime/WeChat/WeChatStickerOperations.cs:134-161,163-279`、`win_frontend/Runtime/WeChat/WeChatOriginalDownload.cs:13-77`、`win_frontend/Runtime/WeChat/AndroidStaticGifIdentity.cs`、`win_frontend/Runtime/WeChat/WeChatOriginalMatch.cs`。
8. **WeChat WXGF 透明/动画转换**：分离 HEVC 颜色流和 JBIG 透明蒙版，保留画布与帧时间，静态转透明 PNG、动画转透明 GIF；动画需 FFmpeg，45 秒超时；缺依赖报错；不把有损还原图冒充原图。证据：`win_frontend/Runtime/WeChat/WeChatStickerOperations.cs:413-492`。
9. **URL 下载是隐式的**：没有输入框；剪贴板/拖入的 HTML `img src` 优先，其次 uri-list、浏览器 URL、纯文本 HTTP(S)；仅 http/https、无 userinfo/空白；64 MiB、45 秒、10 次重定向；MIME/后缀校验；APNG 直链转 GIF；与普通清洗/查重共用管道；队列顺序而非并行。证据：`win_frontend/ClipboardImageSource.cs:30-89`、`win_frontend/Runtime/LinkedImageImport.cs:16-117`、`win_frontend/MainWindow.Library.cs:650-675`。
10. **收件箱自动入库**：文件系统唯一入口 `data/inbox`；2 秒轮询、1 秒稳定、读写锁检测、`.processing` 抢占、失败转 `failed`、12 秒重试、64 个上限、成功后删除源文件/失败不删、不套当前分类、不抢焦点、隐藏也运行、错误只 Trace、无 7 天自动清理、无 UI。证据：`win_frontend/Desktop/InboxMonitor.cs:20-130`、`win_frontend/Runtime/InboxLibraryImport.cs:15-96`、`win_frontend/MainWindow.Library.cs:575-585`。
11. **导入队列取消的边界**：图片队列只支持取消当前任务，已完成图片保留、后续任务继续；排队任务无法单独撤销；取消在安全边界生效；等待计数提示；ZIP 资源包/导出/TG 批量不走该队列，ZIP 不支持取消；TG 批量是独立协作取消。证据：`win_frontend/ImportQueue.cs:14-49`、`win_frontend/MainWindow.Library.cs:519-573`、`win_frontend/OperationScope.cs`。
12. **按目录自动分类**：根目录名 → 根目录文件的分类，根的直接子目录 → 各自分类，深层继承父分类；非法/保留名回退；自然排序、跳转符号链接、按分类/路径去重；导入批次汇总字段（扫描/图片/忽略/子目录/错误）；按目录拖入分类夹时根目录名优先于当前分类。证据：`win_frontend/Runtime/LocalFolderImport.cs:28-99`、`win_frontend/MainWindow.Library.cs:614-643`。
13. **右键批量操作与分类多选**：多选时右键作用于全部选中；单张才提供“批量选择.../复制路径/显示/设为图标”；批量移动/添加/移除/关键词/置顶置底/删除/导出；分类夹多选只由右键“批量选择”进入，全选只选用户分类，批量删除不删图；单分类删除可勾选删图且只删非共享成员。证据：`win_frontend/MainWindow.Library.cs:46-72,413-485`、`win_frontend/MainWindow.xaml.cs:485-512`、`win_frontend/Runtime/LibraryDeletion.cs:26-37`。
14. **资源包 v1 格式兼容性**：仅 `manifest.json` + `catalog.json` + 资源；v1；PNG 静态 RGBA 身份 `p:` / GIF 文件身份 `f:`；APNG 不支持导出、会通过 `originals/`/skip 表达；关键词只在全量导出；图片质量分、创建时间、分类关系、图标（text/image/default）、哈希/CRC/大小校验、路径安全、元数据上限；分类合并与图片去重。证据：`win_frontend/Runtime/ExchangeV1Archive.cs:24-257`、`win_frontend/Runtime/ExchangeV1Export.cs:248-302`、`win_frontend/Runtime/ExchangeV1Import.cs:13-58`。
15. **资源包分卷**：每卷 100 MB、最多 65534 个 ZIP 条目；stored（不压缩）；新增 GUID 子目录、`stem-partN.zip`；图片完整、不改字节；先把 manifest/catalog 计入大小；源包必须 v1；超过上限的单图报错；写完校验大小/SHA/CRC；原包不修改；没有取消；旧命名 `.part001.zip` 可作为普通 ZIP 导入。证据：`win_frontend/Runtime/ExchangeV1Split.cs:14-149`、`win_frontend/Runtime/StoredZipVolume.cs:11-89`、`docs/资源包分卷.md:5-11`。
16. **点击发送的粘贴交接**：每次点击先快照目标/剪贴板序列，复制期间用户换窗口不强行粘贴；只对非 shell 窗口尝试；目标有窗口/进程身份，控件焦点丢失时可一次恢复；800ms 截止、修饰键未释放跳过；主面板可保持打开并反复点击，快速面板用本次唤醒目标；剪贴板同时提供文件+位图，剪贴板序列变化判 Superseded；失败托盘气泡；主面板可临时“停车”让出焦点；`hide_main_after_paste` 仅在托盘/热键存在时生效。证据：`win_frontend/Desktop/AutoPaste.cs:55-165`、`win_frontend/Desktop/FileClipboard.cs:20-50`、`win_frontend/Desktop/WindowsInput.cs:39-132`、`win_frontend/Desktop/DesktopSession.cs:439-552`。
17. **静态图转 GIF 与发送身份查重**：只转静态 PNG/JPG/WEBP，缓存 `cache/gif_output`；失败回退；导入返回的 GIF/PNG 时可通过原图路径/版本/发送缓存像素/Android 身份精确关联到原图，不按相似合并；缓存清理后关联失效。证据：`win_frontend/Desktop/StickerSendMedia.cs:16-50`、`win_frontend/Runtime/SentImageMatch.cs`、`win_frontend/Runtime/LibraryResourceIngest.cs:235-252`、`docs/windows-2.1.1-changelog.md:23-31`。
18. **相似度页的“结果→检查器→删除确认→自动重匹配”**：阈值改后基于缓存重匹配、范围/类型改后强制重扫；点击大图后方向键跨组、Del 勾选；删除前必须确认；删除是永久删除并清所有分类/关键词/排序；删除部分失败会更新结果；页面有独立返回/阻塞策略。证据：`win_frontend/SimilarityPage.xaml.cs:147-281,407-461`、`win_frontend/Runtime/LibrarySimilarity.cs:184-242`。
19. **LAN 同步协议/合并/安全**：TCP/TLS1.2 自签名 + 二维码指纹 + 配对码 + 承诺-揭示 nonce + 6位校验码；UDP 发现 41731；2 分钟配对、10 次错误、60 秒确认、30 分钟传输；2 GiB 非流式包、40k 条目、48 MiB 资源、16 MiB 元数据；流式同步 SZLAN4；历史 revision 不匹配则停止；无法校验资源 held；三方合并，Windows 冲突优先；电脑先提交等手机确认；无手机地址输入。证据：`win_frontend/Runtime/LanSyncHost.cs:21-107,199-360,403-463`、`win_frontend/Runtime/LanReconciliation.cs:23-181`、`win_frontend/Runtime/LanSyncMerge.cs:76-181`。
20. **启动后台维护/翻新/恢复/回执**：一次性 JSON→SQLite 维护，备份 JSON/DB 到 `maintenance-backups`；一次性图库翻新（>720 静态图缩小 PNG、动画/同步保护图保留、重复仅报告、不可读保留、可回滚 journal、空间不足推迟、写回执）；索引编辑 journal；启动时恢复翻新/LAN 挂起；维护/翻新期间写被阻止、读可用；完成通知因前台/托盘不同；备份不含原图。证据：`win_frontend/Runtime/NativeLibraryMaintenance.cs:23-166`、`win_frontend/Runtime/StartupLibraryRefurbish.cs:58-125`、`win_frontend/Runtime/LibraryRefurbish.cs:71-192`、`win_frontend/Desktop/DesktopSession.cs:215-259`。
21. **多显示器窗口位置与快速面板光标定位**：只保存普通状态的矩形与显示器 ID；显示器移除/离屏时主屏居中；最大化独立处理；DPI/显示变化/设备变化重算；拖动中不写入；快速面板每次按光标与 DPI 选择左右上下位置；预览浮窗按光标适配；均无快速面板位置记忆。证据：`win_frontend/Desktop/MainWindowPlacement.cs:27-143`、`win_frontend/Desktop/WindowPlacement.cs:24-69`、`win_frontend/Desktop/CursorPlacement.cs:12-37`。
22. **侧栏双模式/独立宽度/滚轮缩放/隐藏的布局设置**：双击全部表情切换列表/网格；列表 60–400 宽并 60/140 吸附；网格宽度与图标尺寸独立；Ctrl+滚轮在网格与主图库分别缩放；列表宽度 <100 自动图标模式；tooltip 开关；这些模式/宽度/图标尺寸/快速面板缩略图不在设置页。证据：`win_frontend/MainWindow.xaml.cs:220-274,305-325`、`win_frontend/SettingsPage.xaml.cs`（未包含这些项）。
23. **设置自动保存/预览/回滚**：无保存按钮；250ms 防抖；数字/滑块提交时机；滑块实时预览；失败回滚并重建；布局设置延迟；偏好预览值与已保存快照分离；热键录制时注销全局热键；设置保存失败弹窗。证据：`win_frontend/SettingsPage.xaml.cs:56-57,173-202,236-294,312-356`、`win_frontend/MainWindow.Settings.cs:155-195`、`win_frontend/PreferenceState.cs`。
24. **更新安装的启动门禁/自检**：`--verify-install` 检查启动器/版本/原生依赖；启动时更新器 gate/journal；`UpdateInstallation.For` 拒绝源码/不可更新/UNC/数据在程序目录内的安装；安装前等待写入/最近保存/预热完毕；更新器启动握手超时；仅替换程序，不影响图库；源码模式只下载。证据：`win_frontend/App.xaml.cs:20-30,39-45`、`win_frontend/Runtime/UpdateInstallation.cs:27-90`、`win_frontend/Desktop/DesktopSession.cs:653-671`、`win_frontend/AboutPage.xaml.cs:132-175`。
25. **鼠标中键滚动 / Ctrl+滚轮独立尺寸 / 无预览滚动**：中键拖动或单击中键自动滚动，任何鼠标键/滚轮/Esc/失活停止；滚动期间不弹悬停预览；中键自动滚动与图库虚拟化/缩略图虚拟化配合；主图库/侧栏网格滚轮缩放独立记忆；中键容器覆盖所有 FluentScrollViewer。证据：`win_frontend/Controls/MiddleScroll.cs:40-110`、`win_frontend/Controls/FluentScrollViewer.cs:28-34,98-123`、`win_frontend/VirtualGallery.cs:193-198`、`win_frontend/MainWindow.xaml.cs:248-266`。
26. **拖拽排序的全库锚点/边缘自动滚动/无操作守卫**：拖动只改源相对目标锚点、全库顺序；过滤视图不会重排隐藏项；落在原位置不写；自动滚动期间落点按最新内容重算；分类与图片共享拖影/插入线/自动滚动；多选置顶/置底保持相对顺序。证据：`win_frontend/LibraryEditPreview.cs:87-140`、`win_frontend/MainWindow.Library.cs:63-72`、`win_frontend/Controls/InsertionCue.cs:120-214`、`win_frontend/Controls/ReorderAutoScroll.cs`。
27. **设置/提示中隐藏的语言缺口**：LAN 同步窗口、QQ 缓存分组标签、部分运行时错误/状态为硬编码中文；旧翻译 JSON 含不再使用的 1.x 文案；这意味着 WinUI 若要完全本地化，需要新的字符串清单，不能仅照搬 WPF 的 T 调用。证据：`win_frontend/LanSyncDialog.cs:34-85`、`win_frontend/Runtime/QqCacheScanner.cs:15-19`、`win_frontend/Runtime/LibraryEdits.cs:136-138`。
28. **背景图选择器/后端格式不一致**：选择器列了 BMP/TIFF，但 `ManagedWallpaper` 只识别 PNG/JPEG/WebP/GIF；GIF 被后端支持但不在选择器；这会导致某些文件选择失败或不可发现。迁移时需统一支持的格式列表。证据：`win_frontend/MainWindow.Settings.cs:85-90`、`win_frontend/Runtime/ManagedWallpaper.cs:41-48`。
29. **退出被忽略的边界**：托盘退出遇到正在写入或更新安装时会直接返回且无提示（而关闭主窗口会延迟等待）；用户需再次点退出或等更新结束。WinUI 应决定是否改进这一行为。证据：`win_frontend/Desktop/DesktopSession.cs:636-651`、`win_frontend/Desktop/DesktopSession.cs:596-634`。
30. **只读/无遥测/缓存边界**：图库/设置/缓存/锁均位于 data；网络只在显式功能中使用；微信扫描/拖拽和 QQ/TG 预览不注入进程、不写缓存；除用户确认的 QQ 缓存回收站外，不删除外部缓存。证据：`win_frontend/Desktop/DesktopSession.cs:77-90`、`win_frontend/Runtime/WeChat/`、`win_frontend/Runtime/WeChat/WeChatStickerOperations.cs:16-18`、`win_frontend/Runtime/QqStickerOperations.cs`、`win_frontend/Runtime/TelegramConnectionDefaults.cs`。

## 20. 不能当作 WPF 2.1.2 功能的东西（迁移对照提醒）

以下内容在 **WPF 前端代码/XAML 中没有实现入口**，或在旧文档/翻译键中残留，迁移 WinUI 时不要误认为上游已有：

- **收藏/星标**：无收藏分类、无星标按钮、无收藏视图。侧栏固定 All + 用户分类 + 新建；快速面板只有最近。`README` 的“收藏与分类夹”是 **WinUI 3 面板**描述。
- **独立标签（Tag）系统**：只有关键词；`metadata.db` 的 `tags` 列无 UI。需确认 WinUI 是否要把 tags 作为新功能，否则“标签”栏是新增需求。
- **拼音检索**：没有拼音/首字母/模糊匹配代码；搜索仅为文件名字符串/关键词子串。README 与翻译中的说明来自旧版/其他前端。
- **Mica/亚克力**：没有 Mica 材质启用代码；只有主题底色与背景图。
- **单次渲染上限**：设置页/后端 `LibraryPreferences` 无该键；只有虚拟化和固定缩略图缓存。翻译键是旧版残留。
- **显式 URL 输入框/下载按钮**：没有；只能粘贴/拖入链接或把文件放入 inbox。
- **收件箱 UI/设置**：没有页面、没有超时/清理设置，只有文件系统入口。
- **微信缓存清理**：微信子页没有“删除所选缓存”，只有 QQ 有（`ExternalStickerPage.xaml.cs:167-173`）。
- **独立的“最近”侧栏/主图库最近视图**：没有；最近只在快速面板。
- **分类夹多级层级**：分类是平铺集合；导入目录只利用根/顶层子目录 + 嵌套继承，不是树形浏览器。
- **手动更新开机启动/自启动注册按钮**：只有设置页开关，没有单独注册/卸载工具。
- **独立的备份/恢复 UI**：维护自动备份索引/JSON，但没有“导出/完整备份图库”“从备份恢复”按钮。
- **图片编辑（旋转/裁剪/改名/重命名文件）**：没有。
- **查询/排序方式（按名称、时间、大小、颜色、随机）**：没有；只有自定义拖动顺序与首尾移动；搜索/筛选固定为关键词/分类/动图。
- **QQ/TG 的旧版确认框**：旧翻译中有“确认导出/确认导入”等键，但当前 `ExternalStickerPage` 直接执行；这是与 1.x 的交互差异，不应作为当前 WPF 功能。
- **旧文档的差异项**：`docs/windows-migration-audit.md` 某些描述（如“多语言未迁”）与当前代码不一致；`README` 快速面板默认热键写作 `Ctrl+Shift+D`/`Alt+2`，代码默认是 `Alt+2`。以本次代码行号为准。



## 21. 迁移核对 checklist（按模块—子功能）

> 用法：每项一行，可直接勾选；每一项的具体入口/限制/反馈与证据见前文对应编号。`WPF 无` 项是迁移决策，不是现有上游功能。

### A. 启动、托盘、热键、窗口与页面

- [ ] A1 单实例互斥，第二个实例静默退出
- [ ] A2 便携包/源码目录识别、封包完整性检查与启动错误框
- [ ] A3 图库目录、`--data`、`.suzu-library.lock` 独占
- [ ] A4 命令行参数：`--autostart`、`--trace-panel-wake`、`--trace-wechat-drag`、`--verify-install`、未知参数报错
- [ ] A5 启动恢复：索引编辑日志、翻新 journal、LAN 挂起事务
- [ ] A6 启动时更新器运行/日志门禁
- [ ] A7 启动显示策略：自启动进托盘、非自启动显示、热键错误通知
- [ ] A8 “放错位置的旧图库”引导对话框
- [ ] A9 单实例/图库锁失败、索引恢复失败的错误反馈
- [ ] A10 启动后台维护、翻新、收件箱启动与通知（详见 I 组）
- [ ] A11 托盘图标/左键显示主面板/右键菜单显示主面板、设置、退出
- [ ] A12 托盘气泡：未自动粘贴、快捷键不可用、维护结果
- [ ] A13 无托盘时关闭主窗口即退出
- [ ] A14 自定义标题栏、最小化/最大化/关闭、红色关闭悬停、缩放边框
- [ ] A15 主窗口默认 860×640、最小 400×300、置顶设置（默认开）
- [ ] A16 关闭主窗口收起到托盘、有写入时延迟、无托盘正常关闭
- [ ] A17 托盘退出：写入时直接返回（无提示）、等最近记录、翻新取消、更新中禁用
- [ ] A18 退出清理：释放托盘/热键/微信资源/收件箱/图库锁/单实例
- [ ] A19 主/快速全局热键默认值、注册、占用/非法错误、空白不注册
- [ ] A20 热键录入模式：暂注销两个热键、冲突检测、清除、错误 tooltip/提示
- [ ] A21 主面板热键切换：记录目标、前台为主面板时隐藏、否则显示并恢复焦点
- [ ] A22 快速面板热键切换：首次创建、切换关闭、重置搜索、光标位置、激活确认、无法恢复时通知
- [ ] A23 页面宿主：页面栈、返回/Esc、页眉/工具、父页挂起/恢复、页内返回优先
- [ ] A24 页面离开策略：只读可取消、写入禁止离开、协作取消并等待
- [ ] A25 导入导出页页眉“前往资源站”外链

### B. 主图库—侧栏、搜索、浏览

- [ ] B1 三栏布局、侧栏分隔条、底部选择条、右上提示/进度浮层
- [ ] B2 侧栏“全部表情/用户分类夹/新建分类夹”顺序与图标
- [x] B3 分类图标来源：图片、Emoji、默认 glyph、无效图标处理
- [ ] B4 双击“全部表情”切换列表/图标网格
- [ ] B5 侧栏宽度 60–400、列表/网格分开记忆、60/140 吸附、窗口宽度限制
- [ ] B6 列表模式下图标大小设置、图标模式下 Ctrl+滚轮缩放、tooltip 开关、仅图标模式
- [ ] B7 分类夹拖拽排序、拖动预览、插入线、边缘自动滚动
- [ ] B8 主图库搜索：300ms 防抖、Enter、清除、文件名/关键词大小写不敏感子串（无拼音）
- [ ] B9 筛选菜单：无关键词/未分类/动图/静态、可勾选、清除筛选按需显示
- [ ] B10 搜索+分类+筛选 AND 组合、分类切换保留搜索/筛选
- [ ] B11 虚拟化图库、缩略图按视口/尺寸缓存、选中边框与徽章
- [ ] B12 卡片悬停预览：延迟/大小/类别与关键词信息/动画/位置适配/抑制条件
- [ ] B13 主图库 Ctrl+滚轮缩放（60–300、锚点、持久化）
- [ ] B14 鼠标中键拖动/自动滚动、再次点击/滚轮/Esc/失活停止、滚动期间不预览
- [ ] B15 平滑滚动、悬浮滚动条、主/快/页面统一滚动组件
- [ ] B16 缩略图/详情解码通道、预览资源预算与静态回退（需确认具体预算）

### C. 主图库—选择、右键、分类操作

- [ ] C1 普通点击发送；Ctrl/Shift 点击进入多选、区间/切换、锚点
- [ ] C2 工具栏“批量选择”入口及 `show_multi_select_button` 显隐
- [ ] C3 选择条：计数、全选、批量操作、退出；0 选中禁用
- [ ] C4 全选当前筛选图片；分类多选时全选所有用户分类
- [ ] C5 多选快捷键：Esc 退出、Ctrl+A、Delete、Ctrl+V；搜索框聚焦例外
- [ ] C6 图片右键菜单：添加到分类、移动到分类（当前分类才有）、从分类移出、设为分类图标（单张）
- [ ] C7 图片右键菜单：设置/修改关键词、批量选择、批量添加/移除关键词
- [ ] C8 图片右键菜单：移到最前/最后、彻底删除/批量删除、导出
- [ ] C9 图片右键菜单：资源管理器显示、复制路径（仅单张）
- [ ] C10 删除确认、永久删除、成功率/警告反馈
- [ ] C11 原始文件导出：目录选择、图库外限制、重名后缀、无覆盖、无取消
- [x] C12 分类夹右键菜单：批量选择、重命名、Emoji 图标、恢复默认、导出此分类、删除
- [x] C13 新建分类夹对话框与保留名/重名校验
- [x] C14 单个分类删除：可选同时删图，只删非共享成员
- [x] C15 分类多选模式（只通过右键进入）、批量删除只删分类关系
- [x] C16 分类夹导出原始文件

### D. 主图库—拖拽、排序、标签、发送

- [x] D1 从图库/快速面板拖出文件（CF_HDROP、拖影、翻新稳定路径）
- [x] D2 拖入文件/目录/链接/位图到主图库，当前分类
- [x] D3 拖入真实分类夹按该分类导入；不能拖到全部/新建/空白
- [x] D4 内部图片拖到分类夹执行添加（不执行移动）；已存在静默跳过
- [x] D5 主图库内部拖动排序：全库锚点、过滤视图子集、目标前后、同文件无操作不写
- [ ] D6 图片/分类拖动边缘自动滚动、指针静止持续、滚动后重算落点
- [x] D7 单张/多选“移到最前/最后”，多选保持相对顺序
- [x] D8 排序持久化（order.db/json）、新导入项在前、未记录项排序
- [ ] D9 快速面板无内部拖拽排序
- [ ] D10 单张关键词覆盖写；批量添加/移除空格词；元数据双写
- [ ] D11 关键词在搜索/预览中的显示；无关键词筛选
- [ ] D12 旧 tags 字段不暴露（需确认是否 WinUI 新增）
- [ ] D13 点击复制：CF_HDROP + DIBV5、剪贴板占用重试、序列检查
- [ ] D14 静态图发送转单帧 GIF、缓存、失败回退
- [ ] D15 粘贴目标捕获（热键/快速/主面板最近外部目标）、窗口/控件身份
- [ ] D16 自动粘贴条件：前台/焦点/修饰键/800ms 截止；无合适目标不发送
- [ ] D17 粘贴跳过托盘气泡、主面板 4 秒复制提示、无目标只复制
- [ ] D18 `hide_main_after_paste`、主面板保持/临时让出、快速面板必定隐藏
- [ ] D19 最近使用记录（复制触发、写入 recent.db/json、截断）、快速面板共享
- [ ] D20 粘贴目标排除 shell/桌面/任务栏/资源管理器
- [ ] D21 操作错误对话框 vs 内联提示、警告汇总、乐观预览回滚

### E. 主图库—导入、目录归属、收件箱

- [ ] E1 导入格式集合 `.png/.apng/.jpg/.jpeg/.gif/.webp/.webm/.tgs` 与文件选择器
- [ ] E2 文件选择导入、目录选择导入、默认当前分类
- [ ] E3 拖入文件/目录/链接/位图；文件+链接同时入队；复制效果限制
- [ ] E4 Ctrl+V 优先级：文件/目录 → HTML img src → 文本 URL → 位图；搜索框例外
- [ ] E5 URL 下载规则：HTTP(S)、无 userinfo、64MiB、45s、10 次重定向、MIME/后缀、支持格式识别
- [ ] E6 导入队列 FIFO、分类提交时固定、等待计数、取消当前、已导入保留
- [ ] E7 静态图≤720 等比缩小、去元数据转 PNG、小图不放大
- [ ] E8 多帧 GIF 原字节、单帧 GIF 转 PNG（保留原身份）、APNG/WebP/WebM/TGS 转换
- [ ] E9 去重：p:/f: 身份、GIF 内容、发送身份、重复合并、不覆盖
- [ ] E10 文件重名后缀、源文件不删、导入位置在前
- [ ] E11 目录自动分类：根目录/一级子目录/深层继承/非法名称回退/自然排序/统计
- [ ] E12 目录导入统计对话框、最多 10 条问题、完整成功/失败/取消反馈
- [ ] E13 导入时自动补分类图标（Promote 导入，已有图标不覆盖）
- [ ] E14 收件箱监视器：轮询/稳定/锁检测/processing/failed/重试/64 上限
- [ ] E15 收件箱：成功删除源、失败保留、不套当前分类、不抢焦点/不重置滚动、隐藏也运行
- [ ] E16 后台预热导入/内容索引、库变化时重预热
- [ ] E17 单张/批量结果提示、目录完成对话框、取消保留、错误 Trace/弹框策略

### F. 快速面板（Quick Panel）

- [ ] F1 热键打开/再按关闭、首次创建、复用 HWND、Alt+F4 只关闭
- [ ] F2 失焦关闭、Esc 关闭、激活失败隐藏、HWND 异常重建/托盘通知
- [ ] F3 顶部搜索框、150ms 防抖、Enter、搜索/清除按钮
- [ ] F4 空搜索显示最近使用、搜索只匹配关键词、最多 30 条、空状态文案
- [ ] F5 每次唤醒重置搜索；设置/图库变化即时刷新，不丢面板
- [ ] F6 宽度/高度设置（250–800/150–1000）、固定大小、无任务栏、圆角、置顶、背景图
- [ ] F7 点击发送并关闭；使用本次唤醒目标；主/快共用发送路径
- [ ] F8 Ctrl+滚轮缩略图大小（40–200，独立键，无设置页入口）
- [ ] F9 悬停预览/拖出文件；无多选、无内部排序、无右键菜单
- [ ] F10 光标旁定位、DPI、工作区限制；不持久化位置
- [ ] F11 与主/图库/主题/语言启动行为的互斥

### G. 导入导出页

- [ ] G1 页面入口/范围仅在库页不忙、页面组结构、资源站工具
- [ ] G2 导入资源包：选择 ZIP、无取消、进度、成功/失败反馈
- [ ] G3 导出全部：ZIP 另存、全部分类/关键词/图标/顺序、PNG/GIF 限制、APNG 跳过、图库外路径
- [x] G4 导出指定分类：分类多选、至少一个、无关键词、禁用条件
- [x] G5 按分类分别导出：逐分类独立 ZIP、命名/去重、不覆盖、进度/完成
- [ ] G6 资源包分卷：源 ZIP + 输出目录、新建卷目录、100MB/65534 条目、无取消
- [ ] G7 v1 协议：manifest/catalog、format_version=1、路径/大小/SHA/MD5/CRC/sync_key 校验
- [ ] G8 v1 资源：仅 PNG/GIF、p:/f: 身份、APNG 跳过、关键词范围、图标类型
- [ ] G9 分卷读取/兼容：逐卷导入合并分类、旧 `.part001.zip` 命名可直接导入
- [ ] G10 ZIP 路径安全、图库外限制、源变化检测、完成框仅显示路径
- [x] G11 页面“本地文件”导入图片/目录复用主图库入口
- [ ] G12 页面“第三方导入”QQ/微信/TG 入口与 LAN 入口

### H. QQ 第三方导入

- [ ] H1 子页入口/标题/自动发现、手动目录、`qq_data_path` 记忆
- [ ] H2 账号（数字目录 + nt_qq）与内置/自定义缓存分组，`pic`/`personal` 范围
- [ ] H3 扫描逻辑：分组去重、评分、商店 XOR、进度阶段、失败容忍
- [ ] H4 结果瀑布流、悬停/固定详细预览、动图播放、Ctrl/Shift 多选
- [ ] H5 摘要与全选/清空、选中按钮禁用、导入到分类、新建分类
- [ ] H6 QQ 入库（不可取消、清洗/查重、分类、补图标）
- [ ] H7 QQ 导出（图库/QQ 缓存外、格式补后缀、APNG 回退、不覆盖、可取消）
- [ ] H8 QQ 删除所选缓存：确认、身份/格式校验、安全边界、回收站、移除结果、不可取消
- [ ] H9 QQ 保存路径、操作日志（复制/清空）、使用帮助、token 脱敏
- [ ] H10 QQ 无资源包导出/无“全选已加载”旧语义/无导入确认框

### I. Telegram 下载与批量打包

- [x] I1 TG 子页入口、链接/包名、Token、API 反代、本地代理字段
- [x] I2 连接默认：字段 > 环境变量 `SUZU_TG_BOT_TOKEN`/`SUZU_TG_API_PROXY` > 构建默认；不落库
- [ ] I3 代理/Token 校验与错误、官方/反代切换、10 秒/4MiB/64MiB 限制
- [x] I4 解析（纯名/链接/`tg://`）、包标题/摘要、空包、错误处理
- [ ] I5 测试连通性、恢复默认、解析结果变化清空、日志/帮助、保存路径
- [x] I6 结果浏览与多选、全选/反选/清空、所选按钮禁用
- [x] I7 下载格式 auto/original/png/gif、ZIP 开关、命名/唯一、失败保留原文件
- [x] I8 入库到 `TG_<包名>`、自动构建分类/图标、不可取消
- [x] I9 单包导出资源包：ID 校验/包标题默认/同名分类/`TG.txt`/`originals/`/覆盖确认/失败
- [x] I10 批量页入口、输入/保存目录、开始/取消、行阶段/进度/详情
- [ ] I11 批量包：分类唯一、ZIP 唯一不覆盖、失败继续、解析预取、取消保留已完成
- [ ] I12 批量目录记忆、运行中输入禁用、结束摘要
- [ ] I13 TG 默认网络配置只在构建期/环境变量提供，完整发布配置需确认

### J. 微信扫描与拖拽

- [x] J1 WG 子页入口、微信账号/分组、自动发现、目录记忆
- [ ] J2 微信扫描：当前会话密钥、跳过 Thumb、SHA-256 资源 ID、WXGF 预览、只读
- [x] J3 结果浏览/选择、导入/导出所选/全部、导出格式 auto/original/gif/png
- [x] J4 导入清洗/查重/分类补图标、不可取消；导出保留格式、重复文件跳过、可取消
- [ ] J5 微信无缓存删除按钮/无回收站/不改微信文件
- [ ] J6 主图库拖入：标准文件/位图/链接优先普通导入；私有载荷走原生通道
- [ ] J7 拖到真实分类/当前分类、拖到全部/新建/空白不接受、公共队列/反馈
- [ ] J8 微信拖拽捕获、每 2 秒进程发现、按进程/账号隔离、无固定多开上限、首次重试
- [ ] J9 精确原图：资源 ID、Android 单帧 GIF 发送身份、CDN 原图 MD5 校验
- [ ] J10 WXGF 透明/动画转换、FFmpeg 依赖、失败错误
- [ ] J11 拖拽诊断 `--trace-wechat-drag`、密钥不落盘、日志/帮助

### K. 感知哈希去重

- [ ] K1 子页入口/标题/返回/离开时取消
- [ ] K2 范围（全部/分类）、类型（全部/静态/动图）、阈值 0–16 默认 6
- [ ] K3 手动扫描、取消、进度、状态、缓存复用
- [ ] K4 阈值改动 180ms 重匹配、范围/类型改动清空结果并重扫
- [ ] K5 结果分组（静态/动图分开）、瀑布流、虚拟化缩略图、空结果
- [ ] K6 悬停播放、点击大图、检查器详情/上一张/下一张/方向键/Del
- [ ] K7 勾选、清空、删除所选计数、确认面板（永久删除警告）
- [ ] K8 删除后重匹配、失败移除缺失项、警告、删除时不可取消
- [ ] K9 不自动删除、仅用户确认、缓存特征身份

### L. 局域网同步

- [x] L1 对话入口/模态、二维码、配对码、电脑地址、状态、按钮
- [ ] L2 IPv4 要求、自签名 TLS、6 位配对码、2 分钟配对、错误次数上限
- [ ] L3 UDP 41731 发现、地址列表、自动发现不可用提示；PC 无手机地址输入
- [ ] L4 配对/校验码确认、协议 SZLAN2/3/4、流式能力、连接确认
- [ ] L5 电脑发起：发送到手机、从手机接收、同步两端（是否显示）、等待手机确认
- [ ] L6 手机发起：确认/拒绝、校验码、继续连接
- [ ] L7 发送/接收包：进度、2GiB/40k/48MiB/16MiB、SHA-256、回执/状态
- [ ] L8 同步：三方合并、分类/顺序/关键词/图标、Windows 冲突优先、held、历史不一致停止
- [ ] L9 时长/空闲/确认超时、取消/关闭、连接失败状态、同步后刷新图库
- [ ] L10 网络安全/自签名/二维码指纹、LAN 状态不持久化

### M. 设置页

- [ ] M1 入口/设置页复用、分组、自动保存/250ms 防抖、离开刷新、保存失败回滚重建
- [ ] M2 设置值白名单/类型/范围校验、控件响应式/滑块隐藏规则
- [ ] M3 窗口设置：主窗口始终置顶
- [ ] M4 窗口设置：粘贴后自动隐藏主面板
- [ ] M5 窗口设置：开机自启动开关
- [ ] M6 窗口设置：预览浮窗大小
- [ ] M7 窗口设置：快速面板宽度/高度
- [ ] M8 个性化：语言选择（重启生效）
- [ ] M9 个性化：外观模式（跟随系统/浅/深）
- [ ] M10 个性化：浅色/深色主题颜色
- [ ] M11 个性化：使用系统默认字体
- [ ] M12 个性化：关闭动画
- [ ] M13 个性化：显隐动画时长 0–300ms
- [ ] M14 个性化：缩略图大小
- [ ] M15 个性化：列表模式侧栏图标大小
- [ ] M16 个性化：显示设置入口/显示多选入口
- [ ] M17 个性化：背景图片选择/移除
- [ ] M18 个性化：背景模糊度/亮度/遮罩不透明度、仅背景存在时显示、实时预览
- [ ] M19 高级设置：图标模式悬浮提示
- [ ] M20 高级设置：发送时静态图转 GIF
- [ ] M21 高级设置：悬停预览延迟
- [ ] M22 高级设置：最近使用记录上限
- [ ] M23 高级设置：唤醒快捷键/快速面板快捷键
- [ ] M24 高级设置：旧图库维护按钮
- [ ] M25 高级设置：关于软件按钮
- [ ] M26 未暴露设置：侧栏模式/宽度、网格图标、快速面板缩略图、源/保存路径、旧 theme_mode
- [ ] M27 数字框提交/滑块提交/预览与失败回滚、热键录制生命周期
- [ ] M28 设置项保存时的运行期应用（主题/字体/背景/预览/面板尺寸）

### N. 关于、更新

- [ ] N1 About 页入口/页面结构、返回、检查取消
- [ ] N2 软件信息卡/版本号/GPL/平台/WPF 徽章、项目主页/发布页/更新按钮
- [ ] N3 作者卡、作者主页、QQ 群 834586488 复制、复制失败提示
- [ ] N4 功能列表、Suzu 默认表情说明、致谢仓库链接、GPL 许可链接/声明/版权
- [ ] N5 手动检查更新：38s 超时、GitHub 稳定 2.x、版本/资产名称/digest/大小限制
- [ ] N6 更新状态：无更新/发现版本/notes/检查失败/超时
- [ ] N7 下载更新：可更新包暂存版/仅源码另存版、SHA 校验、独立图库外路径、取消
- [ ] N8 “重启并安装”：等待写入/最近/预热、禁用窗口、启动更新器、失败恢复
- [ ] N9 更新安装适用范围限制、数据/图库不受影响、无自动检查

### O. 旧图库维护与数据兼容

- [ ] O1 启动一次性维护：备份（仅 JSON/DB）/迁移/清理/索引/回执/通知
- [ ] O2 启动一次性翻新：720 缩放、PNG 转换、动画/同步/不可读保留、重复报告不删除
- [ ] O3 翻新 journal 恢复、空间不足延迟、回滚、备份目录、报告文件
- [ ] O4 设置页手动维护：确认、进度、完成/失败、备份位置、不可中断
- [ ] O5 放错位置的旧库提示与打开安装目录/继续
- [ ] O6 索引编辑恢复失败提示、抢救说明
- [ ] O7 翻新/维护期间阻止写操作、允许浏览/发送/拖出稳定字节
- [ ] O8 旧 JSON/SQLite 双读、recent 兼容 `used_at`/`updated_at`、配置未知键保留
- [ ] O9 数据文件/缓存/锁/回执/收件箱/位置文件清单
- [ ] O10 独立 refurbisher 工具不在 WPF UI 内

### P. 外观、主题、背景、字体、动画

- [ ] P1 主题模式/系统跟随/系统主题事件刷新
- [ ] P2 7 种浅/深主题颜色/菜单托盘同步/无自定义取色
- [ ] P3 背景图：管理副本/2560+4M 像素/JPEG 质量 92/方向/原图不动/支持格式
- [ ] P4 模糊/亮度/遮罩；主窗口实时、快速面板保存后、仅背景存在时显示
- [ ] P5 背景图选择器与后端支持格式不一致（需统一）
- [ ] P6 字体默认/系统字体/菜单字体
- [ ] P7 关闭动画/显隐时长/系统减少动画/面板显隐生命周期/输入拦截
- [ ] P8 主窗口自定义 chrome/快速面板差异/圆角/置顶/无任务栏
- [ ] P9 DPI 与预览缩放/快速面板定位
- [ ] P10 无 Mica；Fluent 菜单/滚动条/提示/悬停按钮样式
- [ ] P11 Alt 键不触发 WPF 菜单模式、Tab 焦点提示保留
- [ ] P12 辅助功能名称/状态 live region（部分已实现）

### Q. 语言

- [ ] Q1 四种语言、翻译文件嵌入、默认/非法回退
- [ ] Q2 语言仅在启动初始化、设置提示需重启
- [ ] Q3 框架字符串/格式化/上下文回退
- [ ] Q4 硬编码区域清单（LAN/QQ 分组/后端错误等）与覆盖度验证
- [ ] Q5 旧翻译键不当作功能（单次渲染上限、旧确认框等）

### R. 开机自启动

- [ ] R1 设置页开关、HKCU Run、`--autostart`、`--data`
- [ ] R2 StartupApproved 禁用记录检测/清理、启用后验证、错误提示
- [ ] R3 取消只删自身项、移动后重新启用、dotnet 下隐藏、260 字符限制
- [ ] R4 `--autostart` 本身不注册；启动进托盘/无托盘自动显示

### S. 窗口位置

- [ ] S1 位置文件/默认 860×640/写入原子/损坏回退
- [ ] S2 启动/显示前位置校正：显示器 ID 丢失、离屏、部分可见、最大化显示器丢失
- [ ] S3 显示/DPI/工作区/设备变化重新校正、拖动时暂停、250ms 防抖
- [ ] S4 最小化/最大化不覆盖普通矩形、最大化独立跟踪
- [ ] S5 快速面板光标定位/DPI/翻边、不持久化
- [ ] S6 预览浮窗位置/缩放、不持久化
- [ ] S7 位置文件与 config 分离、读写失败静默

### T. 后台、兼容性与边界

- [ ] T1 命令调度 5 条通道/后台启动/串行写入/取消
- [ ] T2 页面操作策略/进度 30Hz 合并/批量行终态
- [ ] T3 乐观预览/偏好预览/已保存快照分离/失败回滚/保存队列
- [ ] T4 命令分发：图库编辑/导入/导出/维护/QQ/TG/微信/相似度/墙纸
- [ ] T5 导入索引/发送身份/Android 身份缓存与预热
- [ ] T6 缓存/锁/journal/临时文件清理
- [ ] T7 网络访问边界（更新/URL/TG/LAN/微信原图）、无遥测证据
- [ ] T8 错误/提示系统（内联/模态/后台 Trace/日志脱敏）
- [ ] T9 单实例/独占锁/更新器门禁/自检入口
- [ ] T10 托盘退出在写入时被忽略的边界、后台操作期间 UI 状态

### U. WPF 2.1.2 明确没有、需另行决定的新功能

- [ ] U1 收藏/星标视图与持久化（WPF 无）
- [ ] U2 独立 Tag 系统（仅关键词，WPF 无）
- [ ] U3 拼音/首字母/模糊搜索（WPF 无）
- [ ] U4 Mica/亚克力材质（WPF 无）
- [ ] U5 “单次渲染上限”设置（WPF 无）
- [ ] U6 显式 URL 输入/下载界面（WPF 无，仅隐式）
- [ ] U7 收件箱设置/状态界面（WPF 无）
- [ ] U8 微信缓存清理/回收站（WPF 无）
- [ ] U9 主图库“最近”或“收藏”入口（WPF 无）
- [ ] U10 多级分类树/独立文件重命名/图片编辑器（WPF 无）
- [ ] U11 备份/恢复 UI、手动更新开机启动（WPF 无）
- [ ] U12 旧版 1.x 确认导出/导入框、旧快速面板默认热键（WPF 当前无）

## 22. 需确认 / 未核实项

1. **`use_system_font` 是否真正即时全局生效**：代码路径在下次外观应用时更新窗口/菜单/预览字体，但旧翻译文案写“需重启”；需实际运行验证所有已打开的对话框/菜单。
2. **预览动画资源预算**：代码/文档称超出预算只显示静态首帧，但各解码器的精确像素/文件/帧数上限散落在 `ApngDecoder`/`NativeWebp`/`StickerVideoConverter` 等实现，本文未逐一核完；具体哪些文件会播动画需实验确认。
3. **背景图格式组合**：选择器允许 BMP/TIF，后端只接受 PNG/JPEG/WebP/GIF；GIF 支持但选择器未列。需确认这些路径在最终版本中的实际提示/是否被上游视为缺陷。
4. **语言覆盖**：主界面与大部分页面使用 `T`/`LocalizedText`，但 LAN 对话框、QQ 缓存分组标签、部分后端错误/帮助仍是硬编码中文；需要逐界面实机核对完整覆盖率。
5. **TG 代理/默认配置**：.NET Framework 下 HTTP/SOCKS 本地代理依赖 `curl.exe`，.NET 8 走 `SocketsHttpHandler`；不同发布包的行为需确认；默认 Token/反代是否嵌入取决于构建参数 `EmbedSuzuTelegramDefaults` 和构建环境。
6. **TG/Docs/README 冲突项**：README 写快速面板默认 `Ctrl+Shift+D`/`Alt+2`，代码默认 `Alt+2`；`windows-migration-audit.md` 写语言未迁移，当前代码已迁移。需以当前发布包/代码为准并更新文档。
7. **QQ/TG/WeChat/LAN 真实客户端交互**：本文只能证明代码路径；真实微信多开/拖拽、QQ 缓存目录覆盖、真实 Telegram API、真实手机 LAN 同步、Windows 11 输入法/焦点兼容、真实 UAC/高 DPI/多显示器仍需实机验收。
8. **`docs/windows-migration-audit.md` 的旧对照**：其中“分类内拖拽排序”和“多语言未迁移”等条目是 2.0 时期的历史描述，当前代码已使用 `order_anchor` 全库锚点，并已有语言设置；不要把该文档的未迁清单直接用于 2.1.2。
9. **视觉/可访问性的细微差异**：WPF 的 Fluent 菜单/滚动条/提示在 WinUI 3 中的等价实现、字体指标、颜色对比度、屏幕阅读器行为需要专门验收；本文只列了代码层有明确开关/入口的行为。
10. **长文本/本地化占位符**：部分旧翻译键中的 `{0}`/`{status}` 等占位符与当前调用不完全对应（旧版残留），迁移时不应直接复用；需要重构为新的资源键。



