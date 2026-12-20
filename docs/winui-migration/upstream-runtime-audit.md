# SuzuEmojy v2.1.2 业务运行层审计与 WinUI 3 复用评估

- 审计对象：`D:\AI work\emoji\repo`（WPF 2.x，`win_frontend/SuzuEmojy.Windows.csproj` 版本 2.1.2；WinUI 项目版本同为 2.1.2）。
- 审计方式：只读阅读源码、项目文件、构建脚本和文档；未编译、未启动程序、未修改任何源码。
- 本报告中的“运行层”指 `win_frontend/Runtime`（含 `Runtime/WeChat`）、`win_frontend/LibraryCommands.cs`、`LibrarySnapshot.cs`、`LibraryEditPreview.cs`、`GifPreview.cs`、`MediaThumbnail.cs`，以及这些代码直接调用的 `win_updater` 共享文件和 `win_refurbisher` 封装。
- 证据格式：`相对仓库路径:行号` 或 `文件:方法`。无法从代码直接证实的运行时/打包行为标注为“需确认”。
- **并行工作区说明**：审计过程中（2026-12-15 22:26 左右，本报告写入前后）`winui_frontend/SuzuEmojy.WinUI.csproj` 被并行修改，已出现方案 A 的初步集成：`Runtime/**/*.cs` 通配链接、根目录运行文件链接、`System.Drawing.Common` 包引用、Localization 嵌入资源，以及 `Services/UpstreamCompatibility.cs` 的 `AboutPage.InstalledVersion` 桩；原 `Interop/WpfProbe.cs` 与 `Services/SharedNames.cs` 已不在工作区。本报告对 WinUI 的“LibraryStore 写入缺口/命令能力缺口”判断以 `LibraryStore.cs` 和审计开始时的状态为主；csproj 和 UI 的最终状态请以该并行改动稳定后的代码复核。运行层（`win_frontend`）未被修改。

---

## 0. 结论摘要

1. **命令总数：54 个不同 action。** 其中 `remove_category` 按 `DeleteImages` 分成“仅删分类”和“连图删除”两条实现，但 action 名相同，按 1 个计。分布为：`LibraryEdits` 16 个、`WindowsLibraryRuntime` 新增 21 个、`LibraryCommands` 特殊入口 3 个、微信 7 个、Telegram 7 个（16+21+3+7+7=54）。
2. **读取兼容已经很强，写入兼容仍不完整。** 审计开始时 WinUI 复用 `LibrarySnapshot`、`LibrarySnapshotReader` 等 5 个文件读图库，也自己写部分 JSON/SQLite（`winui_frontend/Services/LibraryStore.cs`）；审计末段工作区 `csproj` 已把运行层纳入编译集，但 UI 可见代码仍主要走 `LibraryStore`（`MainWindow.xaml.cs:910`、`2836`）。导入仍需补“清洗/去重/身份索引/事务日志”，且 UI 尚未接入业务命令层、QQ/TG/微信、资源包、LAN、相似度、维护/翻新、更新、收件箱、壁纸和后台索引。
3. **运行层几乎不依赖 WPF UI，但广泛使用 WPF 图像类型。** `Runtime` 内 89 个 `.cs` 中有 21 个直接引用 `System.Windows.*`，全部集中在图像解码/编码/预览；没有 `Dispatcher`、`Window`、`UserControl` 依赖。真正依赖 WPF UI/Dispatcher 的是页面、`Controls`、`Desktop` 以及拖拽/托盘/热键等桌面交互代码，不属于运行层必需复用范围。
4. **预览结果记录是 WinUI 适配的最主要接口障碍。** `ExternalPreview.Native/Still`、`PreviewAnimation.Native` 和 `Controls.PreviewFrames` 直接携带 WPF `BitmapSource`/`ImageSource`；当前 `StickerPreviewMedia` 把 `Data` 设为空且不填 `Animation`，`WindowsLibraryRuntime` 的 `preview_animation` 也不填 base64 帧。WinUI 若直接消费这些结果，必须新增 WPF→WinUI 图像桥，或把现有 base64 回退通道填起来。
5. **原生依赖共 5 个：** `suzu-webp.dll`、`suzu-legacy-palette.dll`、`rlottie.dll`、`suzu-jbig.dll`、精简 `ffmpeg.exe`。它们由 `build_windows.ps1` 和 `scripts/*` 准备并随 WPF 便携包打包；`build_winui.ps1` 目前**没有**复制这些文件，WinUI 项目也没有相应 Content 项。
6. **推荐方案：A（把 Runtime 链接进 WinUI 共享核心并做 WPF 图像适配）作为主方案。** WinUI 项目已经 `FrameworkReference Microsoft.WindowsDesktop.App.WPF`（`SuzuEmojy.WinUI.csproj:24`），并且工作区已开始按 A 增加共享编译项，先以最小构建集成换取功能对等（实际编译/运行行为仍需验证）；后续如要长期双前端维护，再把已稳定的代码抽成 B 方案的共享类库。C 方案（独立 WPF 命令服务）仅在必须彻底切断 WPF 依赖或只补少量后台功能时考虑，主要风险是微信内存会话、预览 DTO、流式 LAN 同步和更新器/启动协议。

---

## 1. 命令全集（按实际分派核对）

### 1.1 入口、字段与调度

`LibraryCommand` 的字段定义在 `win_frontend/LibraryCommands.cs:12-19`：

| 字段 | 默认值 | 含义/实际用途 |
|---|---|---|
| `Action` | 无 | 命令名 |
| `Paths` | null | 文件/目录/图库图片路径；部分命令复用为资源 id（`wx_import`、`qq_import`） |
| `Category` | null | 分类名或源分类 |
| `Value` | null | 命令特定参数：名称、目录、URL、ZIP 路径、壁纸路径等 |
| `Destination` | null | 输出目录或目标 ZIP/目录 |
| `Categories` | null | 分类子集或完整分类顺序 |
| `DeleteImages` | false | 仅用于 `remove_category` |
| `Limit` | 30 | 预览边长或最近使用条数 |
| `Kind` | `"all"` | 相似度类型、QQ/微信分组、Telegram 下载方式、排序锚点类型等复用字段 |
| `Threshold` | 6 | 相似度阈值 0–16 |
| `ReportProgress` | false | 代码库中只见到定义，没有任何读取点（需注意是否为遗留字段） |
| `Account` | null | 微信/QQ 账号 |
| `Items` | null | QQ/微信/TG 选中项（`ExternalSticker[]`） |
| `BotToken`、`ApiProxy`、`NetworkProxy` | null | Telegram 凭据与代理 |
| `OutputFormat` | null | Telegram/微信导出格式 |
| `ZipOutput` | false | Telegram 下载是否打包 ZIP |
| `Links` | null | Telegram 批量包链接 |
| `CancelFile` | null | 代码库中未见读取点（需确认是否为遗留字段） |
| `InboxFiles` | null | 收件箱候选清单 |
| `PackageId`、`SourceUrl`、`OverwritePackage` | null/false | Telegram 单包/批量包 |
| `WeChatFiles`、`WeChatResourceId` | null | 微信拖拽载荷 / 标准导入时的原始资源标识 |

`LibraryCommands.Run` 的总分派顺序见 `win_frontend/LibraryCommands.cs:127-176`：

1. `CommandLane.Lane(action)` 决定通道；`IndexEditRecovery.Recover` 除 `export_files` 外先执行。
2. `recent` 遇到翻新后的旧文件名时会重写路径（`LibraryCommands.cs:139-141`）。
3. `export_files` 直接走 `LibraryFileExport.Copy`（`142-146`）。
4. `import` 在带 `WeChatResourceId` 时先尝试 `WeChatStickerOperations.TryImportOriginal`（`147-150`）。
5. `wx_*` 走 `WeChatStickerOperations.Run`（`151-156`）。
6. `import_link` 走 `LinkedImageImport.TryRun`（`157-161`）。
7. `import_inbox` 走 `InboxLibraryImport.Run`（`162-167`）。
8. `tg_*` 走 `TelegramStickerOperations.Run`（`168-172`）。
9. 其余全部走 `WindowsLibraryRuntime.TryRun`（`173-175`）。
10. 只有 `CanReload` 为真、且 `Error` 为空时才重新读取图库快照（`174-175`）；`import_inbox` 另有 `Count+Skipped>0` 条件（`166`）。

`LibraryCommandScheduler.Lane`（`win_frontend/LibraryCommandScheduler.cs:15-22`）只有 5 个通道：

- `ImportIndex`：`warm_import_indexes`
- `Thumbnails`：`qq_previews`、`tg_previews`、`wx_previews`
- `Inspector`：`qq_detail`、`tg_detail`、`wx_detail`
- `Animation`：`preview_animation`
- 其他所有 action 都在 `Library` 串行通道（包括 `similarity`、`export_*`、`import_*`、`maintain_library`、`startup_maintenance`、`set_wallpaper` 等）

调度器会从后台线程开始执行第一个 await 之前的同步部分，并对每个通道串行化（`LibraryCommandScheduler.cs:24-33`）；`ReleaseWeChat` 会等待所有通道结束再释放微信资源（`LibraryCommands.cs:57`）。

`LibraryResult` 的可用返回字段见 `win_frontend/LibraryCommands.cs:33-39`：`Count`、`Skipped`、`Failed`、`Destination`、`Warnings`、`SimilarityGroups`、`FolderStats`、`Error`、`Items`、`Previews`、`Sources`、`SourceName`、`SourceTitle`、`RemovedIds`、`Cancelled`、`BatchRows`、`SourceUrl`、`LibraryChanged`、`Animation`、`Recent`。

### 1.2 `LibraryEdits` 的 action（16 个 action）

处理入口是 `win_frontend/Runtime/LibraryEdits.cs:19-25`（`Handles`）；编辑实现分别在 `EditCategories`（`92-217`）、`EditTags`（`220-248`）、`EditOrder`（`263-290`）、`AddRecent`（`296-341`）。除标签/排序/最近使用外，分类编辑统一读写 `categories.db` 并同时发布 `categories.json`、`category_icons.json` 镜像；所有成功的编辑会经过 `IndexEditRecovery.Commit` 的日志和原子换位（`LibraryEdits.cs:212-216`、`361-416`）。

| Action | 实际读取的输入字段 | 核心实现 | 数据读写 | 图库变更 | 可显示结果 | 用户可见用途 |
|---|---|---|---|---|---|---|
| `create_category` | `Value`=分类名 | `LibraryEdits.EditCategories` | `categories.db.categories`、`category_images`；镜像 `categories.json`、`category_icons.json` | 索引 | `Count=0` | 新建分类夹 |
| `rename_category` | `Category`=原名，`Value`=新名 | `EditCategories` | 更新 `categories.name`、`category_images.category_name` 及镜像 | 索引 | `Count=0` | 重命名分类夹 |
| `category_icon` | `Category`，`Value`=Emoji/文本；或 `Paths[0]`=图库图标图片 | `EditCategories` | 更新 `categories.icon_path`，写 `category_icons.json` | 索引 | `Count=0` | 设置/清除文本或图片图标 |
| `category_order` | `Categories[]`=完整分类顺序 | `EditCategories` | 重写 `categories.sort_order` 及镜像 | 索引 | `Count=0` | 分类夹排序 |
| `remove_categories` | `Categories[]` | `EditCategories` | 删除分类及其成员关系，写镜像 | 索引 | `Count`=删除分类数 | 批量删除分类夹（保留图片） |
| `add` | `Paths`=图片，`Value`=目标分类 | `EditCategories` | 插入 `category_images` + 镜像 | 索引 | `Count`=受影响图片数 | 加入分类夹 |
| `move` | `Paths`，`Category`=源，`Value`=目标 | `EditCategories` | 删除源关系、插入目标关系 + 镜像 | 索引 | `Count` | 移动分类夹 |
| `remove` | `Paths`，`Category`=源 | `EditCategories` | 删除 `category_images` 行 + 镜像 | 索引 | `Count` | 从分类夹移除 |
| `tags` | `Paths`，`Value`=完整标签串 | `EditTags` | `metadata.db.image_metadata.keywords` + `metadata.json` | 索引 | `Count=0` | 覆盖标签 |
| `add_tags` | `Paths`，`Value`=追加标签 | `EditTags` | 同上，取并集 | 索引 | `Count=0` | 追加标签 |
| `remove_tags` | `Paths`，`Value`=移除标签 | `EditTags` | 同上，取差集 | 索引 | `Count=0` | 移除标签 |
| `order` | `Paths`=可见子集（按新顺序） | `EditOrder` | 重写 `order.db.item_orders` + `order.json`；未选中位置保持（`LibraryOrder.ApplySubset`） | 索引 | `Count=0` | 子集排序 |
| `order_anchor` | `Paths=[source, anchor]`，`Kind`=`before`/`after` | `EditOrder` | 将 source 插到 anchor 前后 + 镜像 | 索引 | `Count=0` | 拖到锚点前后 |
| `order_edge` | `Paths`，`Kind`=`front`/`back` | `EditOrder` | 移到首/尾 + 镜像 | 索引 | `Count=0` | 移到最前/最后 |
| `recent` | `Paths` 只允许 1 张，`Limit`=保留条数 | `AddRecent` | 读写 `recent.db.recent_history`、`recent.json`，按文件存在性过滤 | 索引 | `LibraryResult.Recent`（最新在前） | 记录最近使用并裁剪 |
| `remove_category`（`DeleteImages=false`） | `Category` | `EditCategories` | 删除分类及成员关系，保留图片 | 索引 | `Count=0` | 删除分类夹、保留图片 |

> `remove_category` 且 `DeleteImages=true` 时 `LibraryEdits.Handles` 返回 false（`LibraryEdits.cs:23`），会转入 `WindowsLibraryRuntime` 的 `remove_category` 分支并调用 `LibraryDeletion`。`LibraryEdits` 在 `rename_category`、`add/remove/move` 等操作中还会防范保留名 `全部表情/未分类/新建分类`（`LibraryEdits.cs:96-98`）。

### 1.3 `WindowsLibraryRuntime` 的 action（新增 21 个，`remove_category` 与上面同名）

处理入口是 `win_frontend/Runtime/WindowsLibraryRuntime.cs:12-77`。

| Action | 实际读取的输入字段 | 核心实现 | 数据读写 | 图库变更 | 可显示结果 | 用户可见用途 |
|---|---|---|---|---|---|---|
| `preview_animation` | `Paths[0]`=图库图片，`Limit`=预览边长 | `WindowsLibraryRuntime.cs:18-34`；`NativeWebp.Preview` / `ApngDecoder.TryPreview` | 读 `images`；不写 | 无 | `LibraryResult.Animation`（`PreviewAnimation.Native` 为 WPF `PreviewFrames`） | 图库 APNG/WebP 悬停动画预览 |
| `warm_indexes` | 无 | `LibraryIndexWarmup.Run` | 读 `images`；写 `features.db.image_features.sync_key/file_size/mtime_ns` 和 `sync_key_checks` | 索引 | `Count` | 补全 v1 内容身份 |
| `warm_import_indexes` | 无 | `LibraryImportIndex.Warm` | 读 `images`、`cache/gif_output`；写 `features.db` 三张 import 身份表与 Android 身份 | 索引 | `Count` | 补全导入/发送去重索引 |
| `export_zip` | `Value`=ZIP 路径；`Categories`=可选分类子集 | `ExchangeV1Export.TryRun` | 读分类/图标/元数据/质量分/排序；写交换 ZIP | 无 | `Count`、`Skipped`、`Destination`、`Warnings` | 导出全部或指定分类资源包 |
| `export_category_zips` | `Destination`=输出目录，`Categories[]` | `ExchangeV1Export.ExportSeparately` | 每个分类一个 ZIP | 无 | `Count`、`Destination`、`Warnings` | 按分类分别导出 |
| `split_zip` | `Value`=源 ZIP，`Destination`=输出目录 | `ExchangeV1Split.TryRun` | 读 ZIP；写 `stem-volumes-<guid>/stem-partN.zip`，每卷上限 100 MB（`ExchangeV1Split.cs:14`） | 无 | `Count`、`Destination` | 资源包分卷 |
| `import_zip` | `Value`=ZIP 路径 | `ExchangeV1Import.TryRun` → `LibraryResourceIngest` | 读 ZIP；写 `images`、五个索引、JSON 镜像；必要时写 `category_icons` | 图片（含索引） | `Count`、`Skipped`、`Failed` | 导入资源包并精确去重 |
| `import` | `Paths`=文件/目录，`Category`，`WeChatResourceId` 可选 | `LocalImageImport.TryRun`、`LocalFolderImport`、`LibraryResourceIngest` | 读源文件/目录；清洗后写 `images` 与索引/镜像；临时文件在 `%TEMP%` | 图片（含索引） | `Count`、`Skipped`、`Failed`、`FolderStats`、`Warnings` | 本地文件/目录导入 |
| `delete` | `Paths`=图库图片 | `LibraryDeletion.TryRun` | 先移入暂存，成功后删图并清理各库/镜像/图标引用 | 图片（含索引） | `Count`、`Failed`、`Warnings` | 永久删除图片 |
| `remove_category`（`DeleteImages=true`） | `Category` | `LibraryDeletion.TryRun` | 删除该分类及只属于该分类的图片，清理引用（`LibraryDeletion.cs:26-37`） | 图片（含索引） | `Count`、`Failed`、`Warnings` | 删除分类连同其独占图片 |
| `similarity` | `Category` 可选，`Kind`=all/类型，`Threshold` | `LibrarySimilarity.TryRun` | 读 `images`；写 `cache/similarity-v1.db`；特征缓存按文件大小/修改时间和路径校验（`LibrarySimilarity.cs:35-83`） | 缓存 | `SimilarityGroups`、`Count`、`Warnings` | 相似/重复表情检测 |
| `maintain_library` | 无 | `NativeLibraryMaintenance.TryRun` | 备份到 `maintenance-backups`；迁移旧 JSON、清理失效引用、重建索引与相似索引（`NativeLibraryMaintenance.cs:58-166`） | 索引（含备份） | `Count`、`Failed`、`Destination`（备份路径）、`Warnings`、`LibraryChanged` | 手动修复/升级旧图库 |
| `startup_maintenance` | 无 | `NativeLibraryMaintenance.RunOnce` | 同上，并写 `.windows-library-maintenance-v1` 回执 | 索引（含备份） | 同上 | 首次启动后台维护 |
| `qq_discover` | `Value`=可选 QQ 数据目录 | `QqCacheScanner.TryRun`（`29-58`） | 读 `UserDataInfo.ini`/目录结构 | 无 | `Sources`、`Destination` | 自动/手动发现 QQ 账号与分组 |
| `qq_scan` | `Value`=数据目录，`Account`，`Kind` | `QqCacheScanner.Scan` | 读 QQ 缓存；不写图库 | 无 | `Items` | 扫描 QQ 表情缓存 |
| `qq_previews` | `Value`、`Account`、`Kind`、`Items` | `QqStickerOperations.Preview` | 读 QQ 缓存；市场表情按 XOR 回收 | 无 | `Previews` | QQ 表情缩略图 |
| `qq_detail` | 同上，最多 1 项 | `QqStickerOperations.Preview` | 同上 | 无 | `Previews` | QQ 表情大图详情 |
| `qq_recycle` | 同上，另加 `Items` | `QqStickerOperations.Recycle` + `WindowsRecycleBin` | 将 QQ 缓存文件移到系统回收站 | 外部 | `RemovedIds`、`Count`、`Failed`、`Warnings` | 清理 QQ 缓存 |
| `qq_export` | 同上，另加 `Destination` | `QqStickerOperations.Export` | 写用户选定目录（排除图库和 QQ 缓存目录） | 无 | `Count`、`Failed`、`Destination`、`Warnings` | 导出 QQ 缓存文件 |
| `qq_import` | `Value`、`Account`、`Kind`、`Paths`=缓存文件 id、`Category` | `QqStickerOperations.Import` | 读 QQ 缓存；经 `LocalImageImport` 入库 | 图片（含索引） | `Count`、`Skipped`、`Failed`、`Warnings` | QQ 表情导入图库 |
| `set_wallpaper` | `Value`=本地图片路径 | `ManagedWallpaper.TryRun` | 读图片；写 `appearance/window-background`（规范化的 PNG/JPEG 副本） | 外观 | `Error` 可能返回 | 设置 WPF 窗口背景 |
| `clear_wallpaper` | 无 | `ManagedWallpaper.TryRun` | 删除 `appearance/window-background` | 外观 | `Error` 可能返回 | 清除背景 |

### 1.4 `LibraryCommands` 特殊入口的 action（3 个）

| Action | 实际读取的输入字段 | 核心实现 | 数据读写 | 图库变更 | 可显示结果 | 用户可见用途 |
|---|---|---|---|---|---|---|
| `export_files` | `Paths`=图库图片，`Value`=目标目录 | `LibraryCommands.cs:142-146` → `LibraryFileExport.Copy` | 只复制文件到图库外；拒绝目标位于图库内 | 无 | `Count` | 手工导出原图（抢救） |
| `import_link` | `Value`=http/https URL，`Category` | `LinkedImageImport.TryRun` | 下载到 `%TEMP%`（最大 64 MB、45 秒、最多 10 次重定向），再走 `LocalImageImport` | 图片（含索引） | `Count`、`Skipped`、`Failed`、`Warnings` | 网页图片链接导入 |
| `import_inbox` | `InboxFiles[]`（`Name`、`Length`、`Modified`、`Staged`） | `InboxLibraryImport.Run` | 认领 `data/inbox` 文件并移入 `.processing`，失败移入 `inbox/failed`，经 `LocalImageImport` 入库 | 图片（含索引）；同时移动收件箱文件 | `Count`、`Skipped`、`Failed`、`Warnings` | 收件箱自动导入 |

收件箱扫描由 WPF 的 `Desktop/InboxMonitor.cs` 完成（读取、稳定性检查、1 秒观察窗口、12 秒重试），见 `InboxMonitor.cs:53-130`；运行层只负责认领和入库。

### 1.5 微信 action（7 个）

微信命令统一由 `WeChatStickerOperations.Run` 分派（`win_frontend/Runtime/WeChat/WeChatStickerOperations.cs:46-88`）。**注意：`wx_scan` 产生的 `assets`、`keys`、`indexes` 只存在于当前 `WeChatStickerOperations` 实例的内存中，`wx_previews`、`wx_detail`、`wx_import`、`wx_export` 依赖同一实例先前的扫描结果。**

| Action | 实际读取的输入字段 | 核心实现 | 数据读写 | 图库变更 | 可显示结果 | 用户可见用途 |
|---|---|---|---|---|---|---|
| `wx_discover` | `Value`=可选微信数据目录 | `WeChatStickerOperations.Run`（`51-57`）→ `AccountDiscovery.Find` | 读微信配置和账号目录 | 无 | `Sources`、`Destination` | 发现微信账号及分类 |
| `wx_scan` | `Value`=数据目录，`Account`，`Kind`=all/chat/personal/store | `Scan`（`281-345`） | 读取/解密微信缓存；生成的临时文件在 `%TEMP%/suzu-wechat-*`；不写图库 | 无（临时缓存） | `Items`、`Count`、`Failed`、`Warnings` | 扫描微信聊天/个人/商店表情 |
| `wx_previews` | `Items`（来自前一次扫描） | `Run`（`59-71`） | 读内存资产和临时文件；可能生成临时预览 | 无（临时缓存） | `Previews` | 缩略图 |
| `wx_detail` | `Items`，最多 1 项 | 同上 | 按需生成大图/动画临时文件 | 无（临时缓存） | `Previews` | 大图详情 |
| `wx_drag` | `WeChatFiles[]`（`Name`、`Bytes`、`Source`、`ResourceId`、`Account`、`Error`、`OriginalUrl`），`Category` | `ImportDrop`（`163-279`） | 原图匹配、解密、WXGF 转码、临时文件，最终经 `LocalImageImport` 入库 | 图片（含索引） | `Count`、`Skipped`、`Failed`、`Warnings` | 微信拖拽表情入库 |
| `wx_import` | `Paths`=先前扫描得到的资源 id，`Category` | `Import`（`129-132`） | 读内存资产 → 临时文件 → `LocalImageImport` | 图片（含索引） | `Count`、`Skipped`、`Failed` | 选中微信表情入库 |
| `wx_export` | `Destination`，`Items`，`OutputFormat`，`Value`=数据目录（用于排除校验） | `Export`（`90-127`） | 写导出目录；禁止导出到图库或微信数据目录 | 无 | `Count`、`Skipped`、`Failed`、`Destination`、`Warnings` | 微信表情导出 |

关键实现细节：加密缓存的密钥来自只读读取 `Weixin` 进程内存（`WeChat/EmoticonCache.cs:65-114`），不写入图库；`wx_drag` 支持 WXGF 的 HEVC 解码、JBIG 透明层和原图精确匹配；相关代码在 `WeChatStickerOperations.cs:163-279`、`ConvertWxgf`（`413-492`）。

### 1.6 Telegram action（7 个）

Telegram 命令统一由 `TelegramStickerOperations.Run` 分派（`win_frontend/Runtime/TelegramStickerOperations.cs:20-61`），网络客户端在 `TelegramStickerClient`。

| Action | 实际读取的输入字段 | 核心实现 | 数据读写 | 图库变更 | 可显示结果 | 用户可见用途 |
|---|---|---|---|---|---|---|
| `tg_test_connection` | `BotToken`、`ApiProxy`、`NetworkProxy` | `TelegramStickerClient.Check` | 网络 `getMe` | 无 | `Error` | 测试连接 |
| `tg_parse` | `Value`=贴纸包链接/包名，凭据 | `ReadPack` | 网络读取贴纸集 | 无 | `Items`、`SourceName`、`SourceTitle`、`SourceUrl` | 解析贴纸包 |
| `tg_previews` | `Items`、`BotToken`/`ApiProxy`/`NetworkProxy` | `Preview`（`63-72`） | 下载/转换（TGS/WebM→PNG/GIF） | 无 | `Previews` | 缩略图预览 |
| `tg_detail` | 同上，最多 1 项 | 同上，详情会把动画转 GIF | 同上 | 无 | `Previews` | 大图/动画详情 |
| `tg_download` | `Value`=精确包名，`Kind`=`files`/`library`，`Destination`、`Items`、`OutputFormat`=auto/original/png/gif、`ZipOutput`、凭据 | `Download`（`74-133`） | `files` 写目录并可打包 ZIP；`library` 以 `TG_<包名>` 分类入库 | `library` 时图片（含索引）；否则无 | `Count`、`Failed`、`Destination`、`Warnings`、`LibraryChanged` | 下载所选/全部，或入库 |
| `tg_single_package` | `Value`=包名，`Items`、`PackageId`=分类名、`Destination`、`SourceUrl`、`OverwritePackage`、凭据 | `Single`（`135-185`） | 原文件下载 → `LocalImageImport` 入库 → `ExchangeV1Export` 按分类导出 ZIP；`originals/` 存放清洗失败的原文件 | 图片（含索引） | `Count`、`Skipped`、`Failed`、`Destination`、`Warnings`、`LibraryChanged` | 下载并导入，同时生成资源包 |
| `tg_batch_package` | `Links[]`、`Destination`、凭据 | `Batch`（`187-278`） | 逐个执行 `Single`，写多个 ZIP；同名分类自动加序号 | 图片（含索引） | `BatchRows`、`Count`、`Failed`、`Cancelled`、`LibraryChanged` | 批量打包多个贴纸包 |

### 1.7 命令覆盖的补充结论

- `LibraryCommands` 构造时还可直接调用：`ReadForLanSync`（`63`）、`RefurbishOnStartup`（`65-83`）、`CaptureRefurbishingImage`（`87-109`）、`Synchronize`（`111-117`，LAN 同步流，不在 action 表中）、`SaveSettings`（`119-125`）、`ReleaseWeChat`（`57`）。这些不是 `LibraryCommand` action，但 WinUI 若追求功能对等也要接。
- `LibraryCommandScheduler.cs:15-22` 中没有把 QQ、TG、微信、相似度等扫描与大写入分 lane；它们与图库写入共用 `Library` lane。WinUI 若自行加并发层，必须保持同样的串行化或接受更多锁/事务设计。
- `ReportProgress`、`CancelFile` 只出现在记录定义和 `LibraryCommands.cs` 中，未找到消费处；实现 WinUI 命令转发时不要误认为有对应语义。
- 代码中**不存在** `tx_*` 或 `wechat_*` action：Telegram 实际前缀是 `tg_`，微信实际前缀是 `wx_`（`ExternalStickerPage.xaml.cs:72`、`285-288` 按页面类型拼接 `tg_`/`wx_`/`qq_` 前缀）；本报告已按实际字符串核对。

---

## 2. 运行层用户功能模块

### 2.1 本地文件/目录/链接/剪贴板/收件箱导入

- **本地文件与目录**：`LocalImageImport`（`Runtime/LocalImageImport.cs`）负责清洗、缩放（静态图长边 ≤ 720，`ImportImageSize.cs:9`）、静态图重编码 PNG、动态图转 GIF/透传；`LocalFolderImport`（`Runtime/LocalFolderImport.cs`）负责递归扫描、按目录名自动分类、去重路径、自然排序、返回 `FolderImportStats`；`ImportFormats`（`win_frontend/ImportFormats.cs:5-8`）列出支持扩展名。
- **链接导入**：`LinkedImageImport`（`Runtime/LinkedImageImport.cs`）限制 http/https、大小 64 MB、45 秒、无用户信息 URL、最多 10 次重定向；下载后仍走 `LocalImageImport`。
- **剪贴板导入**：WPF 入口在 `win_frontend/MainWindow.Library.cs:657-690`（`ImportClipboardData`、`ImportBitmap`）和 `win_frontend/ClipboardImageSource.cs`，最终也走同一导入清洗管线；WinUI 目前用自己的 `LibraryStore.ImportClipboardImageAsync`（`winui_frontend/Services/LibraryStore.cs:219-266`），直接写图库，不复用清洗/身份逻辑。
- **收件箱**：WPF `Desktop/InboxMonitor` 轮询 `data/inbox`（每 2 秒，`InboxMonitor.cs:20-26`），经稳定性检查后调用 `import_inbox`；`InboxLibraryImport` 负责认领、移动 `.processing`、失败移入 `failed` 并在清理时删除已处理文件。WinUI 目前没有该模块。
- **导入队列**：`win_frontend/ImportQueue.cs` 统一调度手动导入、文件/载荷数量和串行写入，依赖 `LibraryCommands`；WinUI 目前没有对应队列（需确认是否有未涉及的 WinUI 分支）。

### 2.2 资源包 ZIP v1 导入/导出/分卷

- **读取与校验**：`Runtime/ExchangeV1Archive.cs` 安全解析 `manifest.json`/`catalog.json`，校验 SHA-256、MD5、Crc32、路径合法性、图标和资源数量，限制元数据 32 MB、单个非同步资源 48 MB；`ExchangeV1Import.cs` 将资源转成 `LibraryIngestPlan` 交给 `LibraryResourceIngest`。v1 只导出静态 PNG 和 GIF（`ExchangeV1Export.cs:167-189`），APNG 不进入 v1 资源。
- **导出**：`ExchangeV1Export.cs` 支持全部分类或分类子集；静态 PNG 键为 `p:md5(RGBA)`，动图 GIF 键为 `f:md5(file bytes)`；按图标/资源校验 SHA-256；支持给 Telegram 包写入 `TG.txt`、`originals/`。分类导出分开打包在 `ExportSeparately`（`39-60`）。
- **分卷**：`ExchangeV1Split.cs` 先完整校验版本包，再用二分计算每卷（上限 100 MB，`ExchangeV1Split.cs:14`），写 `manifest.json`、`catalog.json` 和相应资产，输出 `stem-volumes-<guid>/stem-partN.zip`。`StoredZipVolume.cs` 精确写 stored ZIP 并校验 CRC/大小。
- **当前 UI 入口**：WPF `MainWindow.Pages.cs:80-135`、`ExchangePage.xaml.cs:25-33`。

### 2.3 QQ 缓存发现/扫描/预览/回收站/导出/导入

- 发现：`QqCacheDiscovery` 读 `C:\Users\Public\Documents\Tencent\QQ\UserDataInfo.ini`，以及 `Environment.SpecialFolder.CommonDocuments`、用户文档目录和注册表 `Shell Folders` 回退（`Runtime/QqCacheDiscovery.cs:15-31`）。`qq_discover` 另外列出 `nt_qq/nt_data/Emoji/<分组>` 与 `Pic` 等目录（`QqCacheScanner.cs:34-51`、`174-193`）。
- 扫描/预览：`QqCacheScanner` 支持 `personal_emoji`、`emoji-recv`、`marketface`、`BaseEmojiSyastems`、`emoji-related`、`pic` 分组；市场表情用字节 XOR 255 恢复 GIF（`QqCacheScanner.cs:295-331`）；大小/动画信息由 `NativeWebp` 或 WPF `BitmapDecoder` 取得。
- 回收站：`WindowsRecycleBin.Recycle`（`Runtime/WindowsRecycleBin.cs:12-59`）通过 Shell COM 对象删除到回收站，在 STA 线程中执行且禁止弹确认窗；`qq_recycle` 在删除前复核文件身份（`QqStickerOperations.cs:80-95`）。
- 导出/导入：`QqStickerOperations.Export/Import`（`135-254`）；APNG 导出在 `LegacyAnimatedGif.Available` 时优先转 GIF，导入一律经 `LocalImageImport`。
- WinUI 入口：当前没有 QQ 功能。

### 2.4 Telegram 下载、批量打包与代理

- 解析与下载：`TelegramStickerClient` 支持 `t.me/addstickers`、`t.me/addemoji`、`tg://resolve` 链接和包名；严格校验 Bot Token/包名/文件 id；按官方/反代地址重试；支持 `getMe`、`getStickerSet`、`getFile`（`TelegramStickerClient.cs:126-184`）。默认 Bot Token/API 反代来自环境变量或打包元数据（`TelegramConnectionDefaults.cs:6-33`）。
- 格式转换：`TelegramStickerOperations.ConvertAsset`（`336-369`）按目标格式进行 APNG→GIF/首帧 PNG（`LegacyAnimatedGif`/`ApngDecoder`）、WebM→GIF/PNG（`StickerVideoConverter` + ffmpeg）、TGS→GIF/PNG（`NativeLottie`）、WebP→GIF/PNG（`NativeWebp`）。
- 批量打包：`Batch` 会为每个链接分配不重复的分类名、调用 `Single` 入库并生成 ZIP，返回逐行结果 `BatchRows`，输出目录/文件名冲突时不覆盖（`TelegramStickerOperations.cs:187-278`）。
- 代理：.NET 8 路径使用 `HttpClientHandler.Proxy`，支持 `socks5h`→`socks5` 映射（`TelegramStickerClient.cs:80-94`）；`WindowsTelegramProxy` 仅在 `NETFRAMEWORK` 下用系统 `curl.exe`。WinUI 目标为 .NET 8，不走 curl 分支。
- WPF UI：`ExternalStickerPage.xaml.cs` 的请求前缀 `tg_`（`72`、`285-288`），以及 `TelegramBatchPage.xaml.cs`。

### 2.5 微信拖拽与资源解析

- 运行层：`WeChatStickerOperations`（上文）、`EmoticonCache`（读取微信 `business/emoticon`、`cache/Emoticon` 文件，用 AES-256 解密并验证密钥，`EmoticonCache.cs:33-169`）、`AccountDiscovery`（读取 `%APPDATA%/Tencent/xwechat/config/*.ini` 和账号目录，`WeChat/AccountDiscovery.cs`）、`WeChatOriginalMatch`（按原图字节和发送缓存精确匹配，`WeChat/WeChatOriginalMatch.cs`）、`WeChatOriginalDownload`（`WeChat/WeChatOriginalDownload.cs`）、`WxgfContainer`/`WxgfOpacity`（WXGF 容器、HEVC 颜色、JBIG 透明层）、`AndroidStaticGifIdentity`（复现 Android 单帧 GIF 身份）。
- 拖拽采集（WPF 专属适配层）：`Desktop/WeChatOleDropBridge.cs` 替换窗口的 `OleDropTargetInterface`，接管微信“无标准格式”的私有投放；`Desktop/WeChatDragCapture.cs` 采样鼠标按下时前台进程是否为 `Weixin`（`16ms` 计时器）；`Desktop/WeChatNativeDragSource.cs`、`Desktop/WeChatPreparationQueue.cs` 准备拖拽载荷；`MainWindow.WeChat.cs:15-41` 处理落点分类并投递 `wx_drag`。
- WinUI 适配影响：`wx_drag` 的命令接口可以复用，但如何取得 `WeChatDragFile[]`（私有 OLE 载荷、进程/窗口/账号识别、拖拽生命周期）不能直接沿用 WPF `WindowInteropHelper`/`RegisterDragDrop` 与 `DispatcherTimer`，需要在 WinUI 窗口上重做等价的 Win32 OLE 桥接。仅做普通文件/位图拖放无法覆盖微信私有载荷。

### 2.6 相似度去重

- `LibrarySimilarity.TryRun`（`Runtime/LibrarySimilarity.cs:24-84`）对图片提取 64 位感知哈希；静态图每张 1 个，动图按时间均匀采样 8 帧（`SampleIndices`，`158-170`）；结果写入 `cache/similarity-v1.db`。
- 动图读取：APNG 走 `ApngDecoder.ReadFullFrames`，WebP 走 `NativeWebp.ReadFullFrames`，GIF 优先走 `GifPreview`（`System.Drawing` 解码），失败时才逐个用 WPF `GifBitmapDecoder` 解码（`LibrarySimilarity.cs:90-156`）。
- 分组：静态用 BK-tree 按阈值匹配，动图按 8 帧哈希做逐帧距离比对（`184-286`）。结果仅作为 UI 候选，删除仍由用户确认后走 `delete`（WPF `SimilarityPage.xaml.cs`）。

### 2.7 LAN 同步

- 协议与配对：`LanSyncHost` 使用自签名 TLS1.2、六位配对码、SHA-256 承诺校验、UDP 41731 发现、TCP TLS 服务（`Runtime/LanSyncHost.cs:21-30`、`60-107`、`199-361`），协议版本 2/3/4（`SZLAN2/3/4`）；支持单次发送/接收资源包，以及流式双向同步（`StreamingSync`）。
- 双向合并：`LanSyncWindowsLibrary` 扫描电脑图库生成 `SyncLibrary`（分类、资源、排序、图标），`LanSyncMerge` 做基于上次共同检查点的三路合并，`LanReconciliation` 处理两端交互；删除的本地文件移到 `lan-sync-trash`，暂存和恢复日志在 `.lan-sync-stage`；设备标识在 `.lan-sync-device`；同步检查点写入 `features.db.lan_sync_state`（`LanSyncWindowsLibrary.cs:16-26`、`190-300`、`390-438`、`LanReconciliation.cs:23-138`、`LanSyncMerge.cs:76-159`）。详细协议说明见 `docs/lan-sync.md`。
- WPF UI：`LanSyncDialog.cs`（QR 使用 `QRCoder`，`LanSyncDialog.cs:145-147`）、`MainWindow.LanSync.cs`；导出/导入仍复用 `export_zip`/`import_zip`，同步通过 `LibraryCommands.Synchronize`。
- WinUI 影响：UI 需要重新实现配对码/二维码/切换确认；同步核心可在同一进程复用，但如果用 C 方案会涉及流式 TCP 透传和超时/进度回调，难度显著。

### 2.8 索引、数据库维护、旧图库迁移/翻新

- 读取：`LibrarySnapshotReader` 始终只读打开 SQLite；JSON 是兼容回退（`Runtime/LibrarySnapshotReader.cs:20-68`、`114-161`）。
- 写入/编辑：`WindowsSqlite`（直接 P/Invoke `winsqlite3.dll`，`Runtime/WindowsSqlite.cs:14-16`、`162-218`）、`LibraryDatabases`（跨库 attach + rollback-journal 检查，`Runtime/LibraryDatabases.cs:11-79`）、`IndexEditRecovery`（单库编辑 + JSON 镜像的日志与恢复，`.index-edit-journal.json`，`Runtime/IndexEditRecovery.cs:14-199`）、`LibraryEdits`（见上）。
- 旧库迁移：`NativeLibraryMaintenance` 备份现有 JSON/SQLite 到 `maintenance-backups/<timestamp-guid>`；把旧 JSON 迁移进五个 DB；清理指向不存在图片的记录；重建 `sync_key` 和相似索引；成功后写 `.windows-library-maintenance-v1`。
- 翻新：`StartupLibraryRefurbish` 在启动时以日志事务把整个图库复制到临时目录、翻新后换位，原图库逐文件保留在 `maintenance-backups/refurbish-v1-<guid>/original`，成功后写 `.windows-library-refurbish-v1`；空间不足则跳过（`Runtime/StartupLibraryRefurbish.cs:22-125`）。`LibraryRefurbish` 只重编码超过 720 像素的静态图，不删除动图/不可读/重复图片，只报告（`Runtime/LibraryRefurbish.cs:11-21`、`71-192`，`docs/windows-library-refurbish.md`）。独立工具 `win_refurbisher/Program.cs` 引用 WPF 项目并通过锁文件共享读取（`win_refurbisher/Program.cs:8-39`）。
- 启动时找回旧位置图库：`StartupLibraryMigration.FindMisplaced` 检测 1.x/2.0 误放在 `bin/data` 的图库（`Runtime/StartupLibraryMigration.cs:9-20`、`win_frontend/App.xaml.cs:66-80`）。
- WinUI 当前没有以上任何启动恢复/维护/翻新，也不拿 `.suzu-library.lock`。

### 2.9 更新检查、下载、安装

- 检查/下载：`WindowsReleaseService` 请求 GitHub Releases Latest，只接受 `v2.x.y` 稳定版且必须存在唯一精确命名的 `SuzuEmojy-Windows-<version>-win-x64-system-runtime.zip`，校验附件 `sha256:`、长度 ≤ 20 MB，下载时校验 SHA-256 并验证 ZIP 布局（`Runtime/WindowsReleaseService.cs:18-123`）；`PackageLayout` 要求包内包含 `SuzuEmojy.exe`、`bin/SuzuEmojy.Windows.exe`（及 `.config`）、`windows-preview.json`、`bin/SuzuEmojy.Updater.exe` 和原生 DLL/`ffmpeg/ffmpeg.exe` 等（`win_updater/PackageLayout.cs:14-29`、`83-100`）。
- 安装：`UpdateInstallation` 要求 `install.Updatable`、存在外层 launcher，将 updater 复制到 `.suzu-update-payload` 并启动 `SuzuEmojy.Updater.exe --install <pid> ...`（`Runtime/UpdateInstallation.cs:27-89`）；`win_launcher`/`win_updater` 通过 `windows-preview.json`、`PortableLayout` 和 `UpdateTransaction` 做启动探测、回滚恢复（`win_launcher/Program.cs:10-42`、`win_updater/Program.cs:10-77`、`win_updater/UpdateTransaction.cs`）。
- 关键限制：**当前更新协议和包布局是 WPF 专用的**（程序名 `SuzuEmojy.Windows.exe`、要求 WPF 版打包标记）。WinUI 要就地更新需要新增包布局/updater 支持或采用其他更新渠道；仅复用 `WindowsReleaseService` 只能做到“检查/下载 WPF 包”，不能直接安装到 WinUI 进程。WPF 的 `AboutPage.InstalledVersion`（`win_frontend/AboutPage.xaml.cs:22-23`，从程序集 InformationalVersion 取版本）也需要为 WinUI 提供等价版本来源。
- 本地/环境变量打包的 Telegram 默认配置：`build_windows.ps1:103-114`、`26-29`。

### 2.10 图像编解码与格式转换

| 格式/能力 | 运行层实现 | 依赖 | 说明 |
|---|---|---|---|
| 静态 PNG/JPEG/GIF/WebP 读取与预览 | `MediaThumbnail`、`ResourceIdentityV1`、`StickerPreviewMedia`、`BitmapDecoder` | WPF WIC；WebP 可选原生 | 静态图清洗为 PNG（长边 720）；预览缩略图 ≤160/380 像素 |
| GIF 动画 | `GifPreview`（`System.Drawing` + WPF `WriteableBitmap`）、`GifBitmapDecoder`、`SingleFrameGif`、`LegacyAnimatedGif` | 系统 GDI+；`suzu-legacy-palette.dll` 用于重新编码 | 多帧 GIF 直接复制原字节作为 `f:` 身份（`ResourceIdentityV1.cs:37-49`）；单帧 GIF 清洗为 PNG（`LocalImageImport.cs:199-209`） |
| APNG | `ApngDecoder`（WIC 解码补丁帧）+ 自写合成 | WPF WIC；转 GIF 需 `suzu-legacy-palette.dll` | acTL/帧数/PLAY/序号/CRC/透明度合成由托管代码实现；最多 600 帧，像素预算 4M / 输入 48 MB（`ApngDecoder.cs:18-41`） |
| WebP | `NativeWebp` | `suzu-webp.dll` | 静态/动画解码、尺寸、GIF 导出、全帧读取；ABI/像素上限在 `NativeWebp.cs:14-17` |
| TGS (Lottie) | `NativeLottie` | `rlottie.dll`；转 GIF 需 palette DLL | gzip JSON 校验，帧数/尺寸/资源白名单，输出 PNG/帧像素；`NativeLottie.cs:21-119` |
| WebM | `StickerVideoConverter` | `ffmpeg.exe`（精简） | VP9 含 alpha 解码、GIF 调色板、PNG 抽帧；15 fps（短片段按原时间），`StickerVideoConverter.cs:30-145`；`docs/ffmpeg-minimal.md` |
| 微信 WXGF | `WeChat/WxgfContainer`、`WxgfOpacity`、`WeChatStickerOperations.ConvertWxgf` | `ffmpeg.exe`（HEVC 颜色）+ `suzu-jbig.dll`（透明层）+ palette DLL（GIF） | 容器解析、帧时长/调色板模式/扩展布局、透明层与颜色帧合成；`docs/wxgf-decoder.md` |
| 微信缓存格式/解密 | `EmoticonCache`、`ImageBytes`、`GifContainer`、`WeChatAccountIdentity` | 无额外原生 | 只读读取微信进程内存找密钥；AES-256-CBC 解密；GIF 子块切分检测一个载荷内多张表情 |
| Android 单帧 GIF 身份 | `WeChat/AndroidStaticGifIdentity` | WPF 图像解码；无原生额外依赖 | 复现 Android 的调色板保留色、NeuQuant 等生成逻辑，用 MD5 精确匹配（`docs/wxgf-decoder.md:61-72`） |
| 发送用单帧 GIF 缓存 | `StaticGifCache` | WPF 图像解码/调色板 | 将静态 PNG/JPEG/WebP 写为单帧 GIF 到 `cache/gif_output`，供聊天窗口更适合的图像剪贴板/文件路径（`StaticGifCache.cs:15-113`） |

### 2.11 StaticGifCache、剪贴板发送媒体

- `StaticGifCache.TryPrepare`（`Runtime/StaticGifCache.cs:15-113`）生成单帧 GIF，文件名为 `SHA256("native-send-v1:<绝对路径>:<revision>") + ".gif"`（`CachePath`，`115-121`）；成功后 `LibraryImportIndex.RecordSend` 记录发送关系，后续导入可以靠 `SentImageMatch` 回收原图（`docs/windows-import-performance.md:8-16`）。
- WPF 发送路径 `Desktop/StickerSendMedia.cs`：若设置项 `convert_static_to_gif` 为真，先调用 `StaticGifCache`，然后 `MediaThumbnail.Load(path, 2048)` 生成 `DIBV5`、保留文件路径（`StickerSendMedia.cs:16-50`）。
- WinUI 当前用自己的 `Services/StickerClipboard.cs` 写 `CF_HDROP`、`DIBV5` 和 PNG；它不复用 `StaticGifCache`，也不写发送身份索引，因此**缺少 `convert_static_to_gif` 行为以及微信/Android 发送缓存回收的精确身份记录**（`winui_frontend/Services/StickerClipboard.cs:17-63`）。
- 发送缓存关系的精确匹配、歧义拒绝在 `SentImageMatch.cs`、`LibraryImportIndex.cs`、`GifContentMatch.cs`；这些是导入去重语义的一部分，不能只复制“看起来相同”的图片。

---

## 3. 落盘数据格式、路径与关键结构

术语：配置/索引文件默认位于数据目录（WPF 默认是安装目录同级的 `data/`，WinUI 默认是 `AppContext.BaseDirectory/data`，可通过 `--data` 指定，`winui_frontend/Services/LaunchOptions.cs:76-79`）。以下路径均相对数据目录。

### 3.1 JSON 格式与镜像

| 路径 | 格式/字段 | WPF 写入者 | 读取者 | WinUI 当前 |
|---|---|---|---|---|
| `config.json` | JSON 对象；`LibraryPreferences.Valid` 允许的键见下；未知键与原始 JSON 类型必须保留，保存时只合并变更键（`Runtime/LibraryPreferences.cs:9-38`、`53-81`） | `LibraryCommands.SaveSettings` → `LibraryPreferences.Save` | `LibrarySnapshot`、`App`、各设置页 | 不写；面板设置另存 `winui-panel.json` |
| `categories.json` | 对象：分类名 → 图片名数组；保留分类被读写时排除（`LibraryEdits.cs:96-98`、`215-216`） | `LibraryEdits`、`LibraryResourceIngest`、`LibraryDeletion`、LAN 同步 | `LibrarySnapshotReader.ReadCategories` 回退、`LibraryEdits` 兼容导入 | 新建/加/移出/删除时自己写；无排序/重命名/图标/删除分类完整逻辑 |
| `category_icons.json` | 对象：分类名 → 字符串（Emoji 文本或图片文件名/相对路径/`category_icons/...`） | `LibraryEdits`、`LibraryResourceIngest`、`LibraryDeletion`、LAN 同步 | `LibrarySnapshotReader`、`LibraryEdits`、导出/同步 | 仅在删除图片时清理引用，不新增/改图标 |
| `metadata.json` | 对象：图片名/路径 → 关键词字符串；读取兼容布尔/数字（`LibrarySnapshotReader.Keyword`，`188-194`；`LibraryEdits.LegacyTag`，`253-261`） | `LibraryEdits.EditTags`、`LibraryResourceIngest`、`LibraryDeletion`、LAN 同步 | 快照、导出、同步 | 标签编辑和删除时维护；不处理导入时的合并逻辑 |
| `order.json` | 字符串数组：图片名顺序 | `LibraryEdits.EditOrder`、`LibraryResourceIngest`、`LibraryDeletion`、LAN 同步 | `LibrarySnapshotReader.OrderedImages` | 仅删除时移除条目，不写入排序 |
| `recent.json` | 字符串数组：最近使用（最新在前） | `LibraryEdits.AddRecent`、`LibraryDeletion`、LAN 同步 | `LibrarySnapshotReader.ReadRecent` | 仅删除时移除，不记录最近使用（收藏在 `winui-panel.json`） |
| `hashes.json` | 对象：默认 `md5 → 图片名`；历史兼容反向 `图片名 → md5`（`NativeLibraryMaintenance.cs:148-152`、`233`） | 旧版镜像；翻新/删除维护（`LibraryRefurbish.cs:234-237`、`LibraryDeletion.cs:103`） | 迁移到 `features.db.image_features`；删除清理 | 仅删除时移除 |
| `winui-panel.json` | 对象：`dpi`（数字或 null）、`round_corners`、`hide_on_mouse_leave`、`hide_on_focus_lost`、`hide_on_double_click_blank`、`hide_on_double_click_placeholder`、`hide_after_insert`、`favorites` 数组（`winui_frontend/Services/PanelPreferences.cs:9-17`、`76-113`） | WinUI `PanelPreferencesStore.Write` | WinUI | 已写；WPF 不读 |
| `winui-clipboard.json` | 对象：`hashes` 数组（SHA-256 文件哈希，`LibraryStore.cs:866-907`） | WinUI `LibraryStore` | WinUI | 已写；与 WPF 的 v1 身份/MD5 不通用 |
| `window-placement.windows.json` | 对象：`X`、`Y`、`Width`、`Height`、`Display`（`SavedWindowPlacement`，`Desktop/WindowPlacement.cs:8-16`） | WPF `Desktop/WindowPlacementStore` | WPF | 不写；面板有自己的状态 |
| `refurbish-report.json` | 对象：`LongEdge`、`Images`、`Recleaned`、`Resized`、`PreservedAnimations`、`UnchangedBecauseUnreadable`、`PreservedSyncIdentity`、`Renames`、`ExactDuplicateGroups`（`Runtime/LibraryRefurbish.cs:19-21`） | 翻新副本（启动翻新时作为 Payload 安装） | 用户/诊断 | 不写 |

`config.json` 中 WPF 代码实际读取的常见键（来自 `LibrarySnapshot`、`SettingsPage.xaml.cs`、`MainWindow.*`、`DesktopSession.cs`、`WallpaperSurface.xaml.cs`）：

- 界面/语言：`language`（`zh`、`zh_TW`、`en`、`ja`）、`appearance_mode`（`system`/`light`/`dark`，旧键 `theme_mode` 用于回退）、`light_theme_key`、`dark_theme_key`（`white/black/rouge/sky/lavender/sage/apricot`，`Runtime/LibraryPalettes.cs:5-20`）
- 窗口/面板：`always_on_top`、`hide_main_after_paste`、`show_setting_button`、`show_multi_select_button`、`convert_static_to_gif`、`sidebar_is_grid_mode`、`use_system_font`、`show_sidebar_tooltip`、`disable_animations`、`global_hotkey`、`quick_panel_hotkey`
- 尺寸/预览：`thumbnail_size`、`sidebar_icon_size`、`category_grid_icon_size`、`sidebar_width_grid`、`sidebar_width_list`、`preview_delay`、`preview_size`、`quick_panel_width`、`quick_panel_height`、`quick_panel_thumbnail_size`、`recent_limit`、`surface_animation_duration`
- 壁纸：`wallpaper_blur`、`wallpaper_brightness`、`wallpaper_overlay_opacity`
- 来源目录：`wechat_data_path`、`wechat_save_path`、`qq_data_path`、`qq_save_path`、`tg_save_path`、`tg_batch_save_path`

`LibraryPreferences.Valid`（`Runtime/LibraryPreferences.cs:53-80`）是对外写入的白名单；读取端（例如 `theme_mode`、`wallpaper_*`）可能比白名单更宽。WinUI 若移植设置页，应复用这个白名单而不是自建一套。

### 3.2 SQLite 库与关键表结构

五个库由 `features.db` 通过 `ATTACH DATABASE` 关联读取/写入（`LibraryDatabases.cs:25-57`）；数据库编辑使用 `.index-edit-journal.json` 与回执表 `suzu_index_edit_marker`（`IndexEditRecovery.cs:14-24`、`111-115`）。

**`features.db`**：

```sql
CREATE TABLE IF NOT EXISTS image_features (
  image_path TEXT PRIMARY KEY, md5 TEXT, dhash TEXT, phash TEXT,
  quality_score REAL DEFAULT 0.0, created_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP,
  sync_key TEXT, file_size INTEGER, mtime_ns INTEGER);          -- LibraryIndexWarmup.cs:95-100
CREATE INDEX IF NOT EXISTS idx_features_sync_key ON image_features(sync_key);

CREATE TABLE IF NOT EXISTS sync_key_checks (
  image_path TEXT PRIMARY KEY, rule_version INTEGER NOT NULL,
  file_size INTEGER NOT NULL, mtime_ns INTEGER NOT NULL);        -- LibraryIndexWarmup.cs:102-103

CREATE TABLE IF NOT EXISTS import_file_identities_v1 (
  image_path TEXT PRIMARY KEY, revision TEXT NOT NULL, file_size INTEGER NOT NULL,
  mtime_ns INTEGER NOT NULL, md5 TEXT NOT NULL, gif_md5 TEXT, gif_length INTEGER);
-- 索引 idx_import_file_md5_v1(md5)、idx_import_gif_md5_v1(gif_md5)

CREATE TABLE IF NOT EXISTS import_sent_identities_v1 (
  image_path TEXT PRIMARY KEY, source_revision TEXT NOT NULL, gif_path TEXT NOT NULL,
  gif_revision TEXT NOT NULL, file_size INTEGER NOT NULL, mtime_ns INTEGER NOT NULL,
  md5 TEXT NOT NULL, pixel_key TEXT NOT NULL);
-- 索引 idx_import_sent_md5_v1(md5)、idx_import_sent_pixels_v1(pixel_key)

CREATE TABLE IF NOT EXISTS import_android_identities_v1 (
  image_path TEXT PRIMARY KEY, revision TEXT NOT NULL, width INTEGER NOT NULL,
  height INTEGER NOT NULL, md5 TEXT);                           -- LibraryImportIndex.cs:27-38
-- 索引 idx_import_android_md5_v1(md5, width, height)

CREATE TABLE IF NOT EXISTS lan_sync_state (key TEXT PRIMARY KEY, value TEXT NOT NULL);
-- key = "revision:<peer>" 或 "bindings:<peer>"，value 为 JSON；LAN 同步专用
```

**`metadata.db`**（`LibraryEdits.CreateMetadata`，`LibraryEdits.cs:62-63`）：

```sql
CREATE TABLE IF NOT EXISTS image_metadata (
  image_path TEXT PRIMARY KEY, tags TEXT, keywords TEXT,
  created_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP);
```

**`categories.db`**（`LibraryEdits.cs:58-61`）：

```sql
CREATE TABLE IF NOT EXISTS categories (
  id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT UNIQUE NOT NULL,
  icon_path TEXT, sort_order INTEGER DEFAULT 0);
CREATE TABLE IF NOT EXISTS category_images (
  category_name TEXT, image_path TEXT, PRIMARY KEY(category_name, image_path));
```

**`order.db`**（`LibraryEdits.CreateOrder`，`LibraryEdits.cs:64`）：

```sql
CREATE TABLE IF NOT EXISTS item_orders (image_path TEXT PRIMARY KEY, sort_order INTEGER NOT NULL);
```

**`recent.db`**（`LibraryEdits.cs:292-293`、`NativeLibraryMaintenance.cs:16-17`）：

```sql
CREATE TABLE IF NOT EXISTS recent_history (
  id INTEGER PRIMARY KEY AUTOINCREMENT, image_path TEXT UNIQUE NOT NULL,
  updated_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP);
-- 旧库可能还有 used_at 列；NativeLibraryMaintenance 会迁移/兼容读取 used_at
```

**`cache/similarity-v1.db`**（`LibrarySimilarity.cs:35-40`）：

```sql
CREATE TABLE IF NOT EXISTS similarity_v1 (path TEXT PRIMARY KEY, payload TEXT);
-- payload 为 JSON Feature（SnakeCase）：path,size,mtime_ns,width,height,hashes[],duration
```

注意：每个库创建/编辑后会带 `suzu_index_edit_marker(id TEXT PRIMARY KEY)`（`IndexEditRecovery.cs:111-113`），用于崩溃后判断事务提交；它不是业务表。`features.db` 由 `LibraryIndexWarmup.EnsureSchema` 和 `LibraryImportIndex.EnsureSchema` 共同维护完整 schema；WinUI 目前不会创建这些表。

### 3.3 目录、缓存、日志与临时文件

| 路径 | 内容/生命周期 | 证据 |
|---|---|---|
| `images/` | 图库原图；支持 png/apng/jpg/jpeg/gif/webp/webm/tgs（`LibrarySnapshotReader.cs:13`） | 各导入/删除/翻新 |
| `category_icons/` | 导出/ZIP/LAN 同步用的独立分类图标附件，文件名通常为内容 SHA-256 + 扩展名 | `ExchangeV1Export.cs:110-118`、`LanSyncWindowsLibrary.cs:245-261` |
| `appearance/window-background` | 规范化后的窗口背景 PNG/JPEG；`set_wallpaper` 写入、`clear_wallpaper` 删除 | `ManagedWallpaper.cs:12`、`216-227` |
| `inbox/`、`inbox/.processing/`、`inbox/failed/` | 收件箱待导入/已认领/失败文件；`InboxLibraryImport.EnsureFolders` 创建；WPF `InboxMonitor` 监听 | `InboxLibraryImport.cs:18-26`、`78-83`、`InboxMonitor.cs:53-91` |
| `cache/gif_output/` | 发送时生成的单帧 GIF，文件名 `SHA256(native-send-v1:<path>:<revision>)+".gif"` | `StaticGifCache.cs:115-121` |
| `cache/similarity-v1.db` | 相似度特征缓存，可重建 | `LibrarySimilarity.cs:32-38` |
| `cache/refurbish-send/<sha>/<image>` | 翻新切换期间为已取路径的发送保存稳定原图副本（`CaptureRefurbishingImage`） | `LibraryCommands.cs:87-108` |
| `maintenance-backups/<yyyyMMddHHmmss>-<guid>/` | 旧库维护前对六个 JSON + 五个 DB 的备份（DB 用 SQLite backup API，JSON 直接复制） | `NativeLibraryMaintenance.cs:85-105` |
| `maintenance-backups/refurbish-v1-<guid>/` | 启动翻新工作目录，含 `next/` 与 `original/`；原图和原索引保留；成功后删除 `next`，失败/中断可恢复 | `StartupLibraryRefurbish.cs:24-56`、`81-123`、`148-155` |
| `.index-edit-journal.json` | 单库编辑的镜像发布日志；格式 `{id, database, entries:[{name,existed}]}` | `IndexEditRecovery.cs:14-24` |
| `.index-<guid>-<mirror>.tmp/.bak/.restore`、`.index-<guid>-journal.tmp` | 镜像原子发布临时/备份文件；孤儿清理只处理该命名模式 | `IndexEditRecovery.cs:25-27`、`164-182` |
| `.windows-library-maintenance-v1` | 首次维护完成回执 | `NativeLibraryMaintenance.cs:19-31` |
| `.windows-library-refurbish-v1` 及 `.journal` | 翻新完成回执 / 换位事务日志；`Recover` 在启动时尝试恢复 | `StartupLibraryRefurbish.cs:14-22`、`24-56`、`127-146` |
| `.suzu-library.lock` | 图库目录协调锁；WPF 启动时 `LibraryRootLease.Acquire` 独占，翻新工具只读共享；进程结束后由 OS 释放 | `App.xaml.cs:65`、`LibraryRootLease.cs:9-67` |
| `.lan-sync-device` | 电脑端 LAN 设备 id（UUID） | `LanSyncWindowsLibrary.cs:26`、`37-55` |
| `.lan-sync-stage/<revision>/` | 同步暂存（add、index、changes.json） | `LanSyncWindowsLibrary.cs:24`、`190-300`、`388-438` |
| `lan-sync-trash/<revision>/` | 同步删除的原图移入此处，可恢复 | `LanSyncWindowsLibrary.cs:25`、`288-290`、`401-424` |
| `.windows-update` 相关（根目录 `windows-preview.json`、`.suzu-update`、`.suzu-update-payload`） | WPF/Updater 包装标记与更新事务；`PackageLayout`/`PortableLayout` 使用 | `win_frontend/PortableLayout.cs:5-16`、`win_updater/PackageLayout.cs`、`build_windows.ps1:193-195` |

另外，`WindowsInstall.Locate` 要求程序目录有 `suzu-webp.dll`、`suzu-legacy-palette.dll`、`rlottie.dll`、`ffmpeg/ffmpeg.exe`，缺任一项会抛出“封包不完整”（`win_frontend/WindowsInstall.cs:12-22`）。

### 3.4 WinUI 这次已经会写的 vs 迁移必须补齐的

`winui_frontend/Services/LibraryStore.cs` 当前写入行为：

| 数据 | WinUI 当前行为 | 证据 |
|---|---|---|
| `images/` | 剪贴板图片用 WinRT 编码为 PNG 写入；本地文件直接 `File.Copy`；文件名为 `clipboard_*`/`import_*`；不做 720 长边清洗、格式转换、v1 身份/导入索引 | `LibraryStore.cs:268-304`、`306-344`、`346-401` |
| `metadata.json` / `metadata.db` | 标签编辑写 `keywords`；先更新 DB（若 DB 存在）再写 JSON；没有日志/镜像事务 | `LibraryStore.cs:85-103`、`703-718` |
| `categories.json` / `categories.db` | 新建分类、加/移出成员、删除引用；DB 存在且 `categories` 非空时才写 DB；不处理重命名、图标、分类排序、删除分类夹 | `LibraryStore.cs:105-129`、`131-199`、`647-666`、`720-786` |
| `category_icons.json` | 仅删除图片时清理指向该图的图标引用；不写图标 | `LibraryStore.cs:524-538` |
| `order.json` / `order.db` | 仅删除时移除条目；不写入用户排序 | `LibraryStore.cs:481`、`630` |
| `recent.json` / `recent.db` | 仅删除时移除；不记录最近使用 | `LibraryStore.cs:482`、`631` |
| `hashes.json` | 仅删除时移除；没有迁移/补全 | `LibraryStore.cs:540-554` |
| `features.db` | 仅删除相关行（`image_features`、`sync_key_checks`、三张 import 表）；不建表、不写 sync_key/import 身份/`lan_sync_state` | `LibraryStore.cs:623-645`、`668-678` |
| SQLite 事务 | 每个 DB 用短事务；但 JSON 与 DB 分开写、无 `IndexEditRecovery` 日志 | `LibraryStore.cs:788-802` |
| `winui-panel.json` | 写面板偏好/收藏（WinUI 自有） | `PanelPreferences.cs:76-113` |
| `winui-clipboard.json` | 写剪贴板导入 SHA-256 去重集合（WinUI 自有） | `LibraryStore.cs:850-907` |

因此，**必须由 WinUI 迁移补齐的最小集合**至少包括：

1. 导入清洗、去重、720 缩放、格式转换、v1 身份、`features.db` 索引写入和原子镜像事务（`LibraryCommands` + `LocalImageImport` + `LibraryResourceIngest`）。
2. 完整的分类/标签/排序/最近使用/删除写入，包括 `category_icons.json`、`order.db`、`recent.db`、`hashes.json` 迁移与 `categories.sort_order`。
3. 启动/退出保护：`.suzu-library.lock`（`LibraryRootLease`）、`IndexEditRecovery.Recover`、`StartupLibraryRefurbish.Recover`、`LanSyncWindowsLibrary.RecoverPending`、首次维护和 `warm_indexes`。
4. 与 WPF 共存时的单实例/写入串行化策略；目前 WinUI 另有自己的互斥量（`winui_frontend/App.xaml.cs:11-12`），不阻止与 WPF 同时写同一图库。
5. 其余功能模块所需的额外目录/文件：`inbox`、`cache/gif_output`、`appearance`、`maintenance-backups`、`cache/similarity-v1.db`、LAN 状态、维护/翻新回执与日志、更新包布局。

> 读取兼容性本身已较完整：WinUI 在审计起点链接了 `LibrarySnapshot.cs`、`LibrarySnapshotReader.cs`、`LibraryPalettes.cs`、`RuntimePrimitives.cs`、`WindowsSqlite.cs`，当前工作区 csproj 又扩展了完整 Runtime（`winui_frontend/SuzuEmojy.WinUI.csproj:34-49`），因此分类、标签、排序、最近、索引的**读取**语义基本与 WPF 一致（包括 `categories.db` 非空优先、JSON 回退）。问题集中在写入和命令能力。

---

## 4. Runtime 的 WPF 依赖逐文件调查

### 4.1 直接依赖 WPF 的 Runtime 文件（21 个）

判定口径：文件内出现 `System.Windows.*` 或经 `using System.Windows...` 引用的 WPF 类型。所有依赖都集中在图像解码/编码/预览，不涉及窗口、控件或 Dispatcher。

| 文件 | 依赖的 WPF 类型/来源 | 用途 | 归类 |
|---|---|---|---|
| `Runtime/ApngDecoder.cs` | `BitmapSource`、`PixelFormats`、`FormatConvertedBitmap`、`TransformedBitmap`、`ScaleTransform`、`PngBitmapDecoder`、`BitmapCreateOptions`、`BitmapCacheOption` | WIC 解码 APNG 补丁帧，组成缩略帧与像素合成 | 图像编解码 + 预览 DTO |
| `Runtime/ExchangeV1Archive.cs` | `BitmapDecoder`、`GifBitmapDecoder`、`BitmapCreateOptions`、`BitmapCacheOption` | 校验 ZIP 图标/资源的可解码性；非 WIC 路径下验证 GIF | 图像编解码 |
| `Runtime/ExchangeV1Export.cs` | `PngBitmapDecoder`；`MediaThumbnail.Load`；`UiLanguage`；`AboutPage.InstalledVersion` | ZIP 内 PNG 尺寸、图标有效性、进度/文案、manifest `app_version` | 编解码 + 资源/文案/版本耦合 |
| `Runtime/ImportImageSize.cs` | `BitmapSource`、`FormatConvertedBitmap`、`TransformedBitmap`、`PixelFormats`、`ScaleTransform` | 静态图长边 720 缩放 | 图像处理 |
| `Runtime/LibraryContentMatch.cs` | `BitmapSource` | 静态图逐像素精确匹配（导入去重） | 图像处理 |
| `Runtime/LibraryImportIndex.cs` | `System.Windows.Media.Imaging.BitmapSource`（`InspectAndroid`） | Android 静态 GIF 身份哈希 | 图像处理（仅一个方法） |
| `Runtime/LibrarySimilarity.cs` | `BitmapSource`、`PixelFormats`、`FormatConvertedBitmap`、`GifBitmapDecoder`、`BitmapCreateOptions`、`GifPreview` | 感知哈希提取、GIF 帧解码 | 图像处理 |
| `Runtime/LocalImageImport.cs` | `BitmapDecoder`、`GifBitmapDecoder`、`BitmapSource`、`PixelFormats`、`PngBitmapEncoder`、`BitmapFrame`、`BitmapCreateOptions` | 静态图清洗/PNG 编码、GIF/APNG/WebP/TGS 准备 | 图像编解码（导入核心） |
| `Runtime/ManagedWallpaper.cs` | `BitmapSource`、`BitmapDecoder`、`FormatConvertedBitmap`、`TransformedBitmap`、`BitmapEncoder`、`JpegBitmapEncoder`、`BitmapFrame`、`BitmapMetadata`、`PixelFormats` | 壁纸缩放/方向/重新编码 | 图像处理 |
| `Runtime/NativeLottie.cs` | `BitmapSource`、`PixelFormats`（仅 `FirstFrame` 结果）；核心 TGS 解析用 `rlottie` | TGS 原生渲染结果包装 | 图像结果包装 |
| `Runtime/NativeWebp.cs` | `BitmapSource`、`FormatConvertedBitmap`、`TransformedBitmap`、`PixelFormats`、`ScaleTransform`、`PreviewFrames` | WebP 原生解码结果转为 WPF 位图/预览帧 | 图像编解码 + 预览 DTO |
| `Runtime/QqCacheScanner.cs` | `BitmapDecoder`、`GifBitmapDecoder`、`PngBitmapDecoder`、`BitmapCreateOptions`、`BitmapCacheOption` | 获取尺寸/动画帧数、验证市场表情 | 图像编解码（扫描） |
| `Runtime/QqStickerOperations.cs` | `BitmapDecoder`、`PreviewFrames`（经 `StickerPreviewMedia.Read`） | 回收前验证图片、预览结果 | 图像验证 + 预览 DTO |
| `Runtime/ResourceIdentityV1.cs` | `BitmapSource`、`PngBitmapDecoder`、`BitmapDecoder`、`FormatConvertedBitmap`、`PixelFormats`、`Int32Rect` | PNG 像素身份 `p:md5(RGBA)`、静态图解码 | 图像处理（身份核心） |
| `Runtime/SentImageMatch.cs` | `GifBitmapDecoder`、`BitmapSource`、`BitmapCreateOptions` | 发送 GIF 缓存像素身份回收 | 图像处理 |
| `Runtime/SimilarityV1Hash.cs` | `BitmapSource` | 感知哈希（dHash/采样） | 图像处理 |
| `Runtime/SingleFrameGif.cs` | `BitmapSource`、`BitmapFrame`、`PixelFormats` | 历史单帧 GIF 解码为静态 PNG | 图像编解码 |
| `Runtime/StaticGifCache.cs` | `BitmapDecoder`、`BitmapSource`、`BitmapPalette`、`FormatConvertedBitmap`、`Color` | 静态图单帧 GIF 缓存、调色板 | 图像编解码 |
| `Runtime/StickerPreviewMedia.cs` | `BitmapSource`、`PreviewFrames`、`BitmapDecoder`、`PngBitmapEncoder`、`FormatConvertedBitmap`、`TransformedBitmap`、`ScaleTransform`、`GifPreview` | QQ/TG/微信预览结果构造 | 图像编解码 + 预览 DTO |
| `Runtime/WeChat/AndroidStaticGifIdentity.cs` | `BitmapDecoder`、`BitmapSource`、`FormatConvertedBitmap`、`PixelFormats`、`ApngDecoder` | Android 静态图的精确身份 | 图像处理 |
| `Runtime/WeChat/WeChatStickerOperations.cs` | `BitmapDecoder`、`PngBitmapEncoder`、`GifBitmapEncoder`、`BitmapFrame`、`FormatConvertedBitmap`、`BitmapSource`、`System.Windows.Media.PixelFormats`、`Int32Rect` | 微信预览/格式转换、WXGF 帧合成 | 图像编解码 |

**仅有 using、没有实际类型使用的 System.Drawing**：`Runtime/WeChat/AccountDiscovery.cs`、`ImageBytes.cs`、`GifContainer.cs`、`EmoticonCache.cs` 仅出现 `using System.Drawing`，未找到实际 `System.Drawing` 类型引用；真正使用 `System.Drawing.Common` 的是根目录 `win_frontend/GifPreview.cs`（`Drawing.Image`、`Bitmap`、`Graphics`、`FrameDimension`、`PixelFormat`、`LockBits` 等，见 `GifPreview.cs:4-8`、`56-59`、`126-147`）。

### 4.2 运行层入口/根文件的 WPF 依赖

| 文件 | WPF 相关依赖 | 说明 |
|---|---|---|
| `win_frontend/LibraryCommands.cs` | `ExternalPreview.Native` 为 `Controls.PreviewFrames?`，`ExternalPreview.Still` 为 `System.Windows.Media.Imaging.BitmapSource?`，`PreviewAnimation.Native` 为 `Controls.PreviewFrames?`（`43-49`） | 所有命令结果记录都受这两类预览 DTO 牵连；`LibraryResult` 通过 `Previews`/`Animation` 暴露它们 |
| `win_frontend/Controls/PreviewFrames.cs` | `BitmapSource[]`、`ImageSource`（`9-14`、`24-35`） | WPF 预览帧容器与播放游标；`LibraryCommands`、`ApngDecoder`、`NativeWebp`、`StickerPreviewMedia`、`GifPreview` 共同使用 |
| `win_frontend/GifPreview.cs` | `WriteableBitmap`、`PreviewFrames`、`System.Windows.Media` 类型 + `System.Drawing.Common` | GIF 预览解码（`PreviewFrames.DecodeFrames`）及相似度帧率；使用 WPF 图像类型和 GDI+ |
| `win_frontend/MediaThumbnail.cs` | `BitmapSource`、`BitmapDecoder`、`BitmapImage`、`BitmapCacheOption`、`BitmapCreateOptions` | 缩略图加载；被 `LibraryResourceIngest` 的图标校验和 `StickerSendMedia` 调用 |
| `win_frontend/UiLanguage.cs` | `System.Windows.Markup.MarkupExtension`（`50-56`） | 核心 `UiLanguage` 类本身只处理 JSON/字典；同文件的 `LocalizedTextExtension` 是 WPF XAML 标记扩展。若整文件链接需 WPF 引用，否则可用纯实现替代 |
| `win_frontend/LibraryEditPreview.cs` | 无 WPF；提供 `LibraryOrder` | `LibraryEdits` 依赖其中的 `LibraryOrder`，必须纳入共享编译集 |
| `win_frontend/LibraryPreferences.cs` | 无 WPF；调用 `UiLanguage.IsSupported`（`55`） | 若链接整个 `UiLanguage.cs`，会间接带入 XAML MarkupExtension |
| `win_frontend/Runtime/LibraryResourceIngest.cs` | 无直接 using；通过 `MediaThumbnail.Load` 校验图标（`321`） | 间接依赖图像模块 |
| `win_frontend/Runtime/LibraryRefurbish.cs` | 无直接 using；经 `LocalImageImport` 使用 WPF | 间接依赖 |
| `win_frontend/Runtime/LibraryIndexWarmup.cs` | 无直接 using；经 `ApngDecoder`/`ResourceIdentityV1` | 间接依赖 |
| `win_frontend/Runtime/LanSyncWindowsLibrary.cs` | 无直接 using；经 `ApngDecoder`、`ResourceIdentityV1` | 间接依赖 |
| `win_frontend/Runtime/TelegramStickerOperations.cs` | 无直接 using；经 `StickerPreviewMedia` 和 `ExternalPreview` | 间接依赖（预览路径） |

### 4.3 纯 .NET 逻辑（无直接 WPF 类型引用）

`Runtime` 中其余 68 个 `.cs` 文件未出现 `System.Windows.*`；代表性文件包括命令支撑 `WindowsLibraryRuntime`、`LibraryEdits`、`LibraryDeletion`、`LibraryDatabases`、`WindowsSqlite`、`IndexEditRecovery`、`LibrarySnapshotReader`、`LocalFolderImport`、`LinkedImageImport`、`LibraryFileExport`、`ExchangeV1Split`、`StoredZipVolume`、`GifSyncValidation`、`GifContentMatch`、`NativeLibraryMaintenance`、`StartupLibraryRefurbish`、`StartupLibraryMigration`、`LanSyncHost`、`LanSyncMerge`、`LanReconciliation`、`LanSyncWindowsLibrary`、`WindowsReleaseService`、`UpdateInstallation`、`TelegramStickerClient`、`TelegramStickerOperations`，以及微信辅助模块（`EmoticonCache`、`WxgfContainer`、`WxgfOpacity`、`QtSourceProbe` 等）和 `RuntimePrimitives`、`Crc32`、`UniqueStickerFile`、`WindowsRecycleBin`、`WindowsCommandLine` 等。完整名单见附录 A；本报告已逐项核对，只有 4.1 所列 21 个文件直接引用 WPF，`LibraryImportIndex` 因 `InspectAndroid` 属其中之一。

**不包含**：`LibraryCommands`、`GifPreview`、`MediaThumbnail`、`UiLanguage`、`Controls/PreviewFrames` 位于 `win_frontend` 根目录/`Controls`，在上述 68 个之外，但它们属于共享必需文件。

### 4.4 真正的 WPF UI / Dispatcher 依赖

运行层内部**没有** `Window`、`UserControl`、`DispatcherTimer`、`Dispatcher.BeginInvoke` 等 UI 线程依赖；`Runtime` 中也没有 `System.Windows.Controls` 的使用。真正依赖 WPF UI/Dispatcher 的模块是：

- 页面与主窗口：`MainWindow*.cs`、`SettingsPage.xaml.cs`、`AboutPage.xaml.cs`、`ExternalStickerPage*.cs`、`SimilarityPage.xaml.cs`、`ExchangePage.xaml.cs`、`TelegramBatchPage.xaml.cs`、`QuickPanel.xaml.cs`、`LanSyncDialog.cs` 等。
- `Controls/`：`VirtualGallery`、`GifPlayback`（使用 `Image`、`CompositionTarget.Rendering`，`GifPlayback.cs:69-87`）、`PreviewFrames`、`Fluent*` 等。
- `Desktop/`：`InboxMonitor`（`DispatcherTimer`，`InboxMonitor.cs:7`、`24`）、`WeChatOleDropBridge`（`WindowInteropHelper`）、`WeChatDragCapture`（`DispatcherTimer`）、`StickerSendMedia`（WPF 图像）、`TrayIcon`、`GlobalHotkey`、`FileClipboard` 等。
- `Runtime/TelegramStickerOperations`/`StickerPreviewMedia` 的预览结果虽然是数据，但类型是 WPF 图像；这部分需要 DTO 适配（见 4.5）。

这些 UI/Dispatcher 文件不应当也不必要逐行移植：WinUI 用自己的 XAML、DispatcherQueue 和窗口消息机制实现对应的 UI/拖拽/托盘部分；共享范围应止于运行层和少量平台适配接口。

### 4.5 重点：`ExternalPreview` / `PreviewAnimation` 对 WinUI 适配的影响

1. **现有记录形状**（`win_frontend/LibraryCommands.cs:41-50`）：

```csharp
internal sealed record ExternalPreview(string Id, string Data, string? Animation = null,
    [JsonIgnore] Controls.PreviewFrames? Native = null,
    [JsonIgnore] System.Windows.Media.Imaging.BitmapSource? Still = null);
internal sealed record PreviewAnimation(PreviewFrame[]? Frames, int Plays,
    [JsonIgnore] Controls.PreviewFrames? Native = null);
internal sealed record PreviewFrame(string Png, int Ms);
```

2. **实际生产端**：
   - `StickerPreviewMedia.Read` 在大多数分支把 `Data` 设为 `""`，把结果放在 `Native` 或 `Still`（`Runtime/StickerPreviewMedia.cs:15-57`）；WPF 页面优先使用 `Still`，再回退到 `Decode(Data)`（`win_frontend/ExternalStickerPage.Media.cs:155`、`232`），详情动画优先 `Native`，没有才回退 `Animation` base64（`234-239`）。
   - `WindowsLibraryRuntime` 的 `preview_animation` 只返回 `Animation: new(null, 0, frames)`（`Runtime/WindowsLibraryRuntime.cs:27-34`）；WPF `GifPlayback.Load` 用 `response.Native`，只有为空时才解析 base64 `response.Frames`（`Controls/GifPlayback.cs:44-51`）。
   - `ApngDecoder.TryPreview` 也构造 `new(null, plays, new PreviewFrames(...))`（`Runtime/ApngDecoder.cs:62-63`）；`PreviewAnimation.Frames` 未被填充。

3. **对 WinUI 的直接后果**：
   - WinUI 不能把 `BitmapSource`/`PreviewFrames` 直接赋给 `Microsoft.UI.Xaml.Controls.Image.Source`；需要把 WPF `BitmapSource` 的像素转换为 WinUI 的 `SoftwareBitmapSource`/`WriteableBitmap`，或让共享层输出平台无关的帧数据。
   - 如果直接复用当前生产代码，WinUI 收到的 `ExternalPreview.Data` 是空串，`PreviewAnimation.Frames` 是 null，必须走 `Native`/`Still` 转换路径；否则 QQ/TG/微信预览和 APNG/WebP 动画预览会显示失败。
   - `PreviewFrames` 本身定义在 `win_frontend/Controls/PreviewFrames.cs`，依赖 WPF `BitmapSource` 和 `ImageSource`，是运行层结果类型与 WPF UI 的耦合点。

4. **可行适配方式（按侵入性从低到高）**：
   - **方式 1（推荐先做）**：保留 `Native`/`Still` 作为 WPF 兼容字段，在 WinUI 增加一个 `WpfImageBridge`（线程池把已冻结的 WPF `BitmapSource` 拷贝为 BGRA 字节，再构造 `SoftwareBitmapSource`/`WriteableBitmap`）。共享运行层基本不改；WinUI 动画播放器按帧转换。需要 WPF 类型编译引用（当前项目已有）。
   - **方式 2**：在 `StickerPreviewMedia.Read`、`ApngDecoder.TryPreview`、`NativeWebp.Preview` 同时填充现有平台中立的 `Data`/`Animation`/`Frames`（base64 PNG 帧）。WPF 现有回退路径已能消费这些字段（见上面的 `ExternalStickerPage.Media`、`GifPlayback` 代码），WinUI 可直接复用，但每帧多一次 PNG 编解码/内存开销，且要改共享运行层。
   - **方式 3**：把 `PreviewFrames` 改成平台无关结构（帧像素、宽高、延迟、plays），WPF 与 WinUI 各写 UI 播放器。这是方案 B 的前置重构，改动最大、收益最彻底。
   - 无论哪种，`LibraryCommands` 记录中的 `[JsonIgnore] Controls.PreviewFrames`/`BitmapSource` 都会让共享编译集必须引用 WPF 图像程序集；若未来要让共享核心完全不依赖 WPF，这是必须移除的边界（见第 6 节 B）。

5. **WPF 兼容性注意**：`GifPreview` 使用 `System.Drawing.Common`；在 .NET 8 本机 `Microsoft.WindowsDesktop.App` 共享框架中可见 `System.Drawing.Common.dll`。审计开始时 WinUI 项目未显式引用该包，当前工作区已加入 `System.Drawing.Common` 8.0.32（`winui_frontend/SuzuEmojy.WinUI.csproj:23`）。**仍需用实际构建/发布确认 DLL 带入输出且与本机共享框架版本兼容**（本审计未编译）。

### 4.6 可编译共享核心的依赖清单（按当前源码）

内部类型闭包（均为 `SuzuEmojy.Windows` 命名空间）：

- **运行目录全量**：`win_frontend/Runtime/**/*.cs`（68 + 21 个文件；含 `Runtime/WeChat`）。它提供命令分发、ZIP、QQ/TG/微信、LAN、维护/翻新、更新服务、图像/身份核心。
- **根目录必需文件**：
  - `win_frontend/LibraryCommands.cs`（命令记录与分派）
  - `win_frontend/LibraryCommandScheduler.cs`
  - `win_frontend/LibrarySnapshot.cs`（已被 WinUI 链接）
  - `win_frontend/LibraryEditPreview.cs`（`LibraryOrder` 被 `LibraryEdits` 依赖）
  - `win_frontend/GifPreview.cs`
  - `win_frontend/MediaThumbnail.cs`
  - `win_frontend/UiLanguage.cs` + `win_frontend/Localization/*.json`（作为嵌入资源，若采用完整本地化）
  - `win_frontend/ImportFormats.cs`（若同时移植收件箱扫描；`InboxMonitor` 用它）
  - `win_frontend/PortableLayout.cs`、`WindowsInstall.cs`、`WindowsInstance.cs`（若接启动维护/更新）
- **WPF 项目链接的 WinUI 也需要的小文件**：`win_frontend/Controls/PreviewFrames.cs`（若采用 WPF 预览 DTO）；`win_updater/PackageLayout.cs`、`UpdateGate.cs`、`UpdateTransaction.cs`（若接检查/更新）。
- **WinUI 审计起点的 5 个共享文件**：`LibrarySnapshot.cs`、`Runtime/LibrarySnapshotReader.cs`、`Runtime/LibraryPalettes.cs`、`Runtime/RuntimePrimitives.cs`、`Runtime/WindowsSqlite.cs`。当前工作区 csproj 已改为显式链接根目录运行文件 + `Runtime/**/*.cs` 通配（`winui_frontend/SuzuEmojy.WinUI.csproj:34-49`），重复 Compile 项问题已处理。
- **WinUI 同名桩的状态**：审计起点存在的 `winui_frontend/Services/SharedNames.cs`（简化版 `ManagedWallpaper` 常量）会在链接 `Runtime/ManagedWallpaper.cs` 时造成重复类型；本报告写作时该文件已从工作区移除。当前工作区由 `Services/UpstreamCompatibility.cs` 提供 `AboutPage.InstalledVersion` 桩（`UpstreamCompatibility.cs:5-12`），并已完整链接 `UiLanguage.cs` 与 Localization 资源；`UiLanguage` 的 XAML MarkupExtension 引用和本地化资源需随构建验证。
- **需要 WinUI 侧补的实现/桩**：
  - `AboutPage.InstalledVersion`（`ExchangeV1Export.cs:253` 使用）；可提供 `SuzuEmojy.Windows.AboutPage` 版本桩，或把版本读取抽成非 UI 的 `AppVersion`。WinUI 程序集版本 2.1.2 与 WPF 相同。
  - 若完整链接 `UiLanguage.cs`，`LocalizedTextExtension` 需要 WPF MarkupExtension 引用，且必须嵌入 `SuzuEmojy.Windows.Localization.{code}.json`（否则非中文初始化抛异常，`UiLanguage.cs:34-36`）；若只用纯 `UiLanguage` shim，则保留 `IsSupported/T/F` 即可，但本地化文案需另行处理。
- **外部程序集/框架引用**：
  - WPF 图像：`PresentationCore`、`PresentationFramework`、`WindowsBase`（`Microsoft.WindowsDesktop.App.WPF`；WinUI 当前已引用，`SuzuEmojy.WinUI.csproj:24`）
  - `System.Drawing.Common`（`GifPreview`；当前工作区 csproj 已显式引用 8.0.32，需确认发布包含）
  - `Microsoft.Win32.Registry`、`System.IO.Compression`、`System.Text.Json` 等 BCL
  - `QRCoder`（仅 LAN 二维码 UI，`win_frontend/LanSyncDialog.cs:9`；运行层 `LanSyncHost` 本身不需要）
  - `Microsoft.WindowsDesktop.App` 下的 COM/Shell 支持与 Win32 P/Invoke（`winsqlite3.dll`、`kernel32`、`ole32`、`shell32`）
- **原生文件（见第 5 节）**：必须按 `AppContext.BaseDirectory` 放置。

---

## 5. 原生依赖、构建与降级影响

### 5.1 五个原生依赖

| 依赖 | 来源/生成方式 | 打包位置 | 代码消费者 | 缺失后的降级/失效 |
|---|---|---|---|---|
| `suzu-webp.dll` | `scripts/build_webp_decoder.ps1` 下载 libwebp 1.6.0 源码，只编译 `src/dec`、`demux`、`dsp`、`utils`，用 `scripts/webp-decoder.def` 只导出解码/解复用符号；需要 MinGW-w64 GCC | `build_windows.ps1:119-123`、`170-172` 放到 `bin/` | `Runtime/NativeWebp.cs`（P/Invoke ABI `0x0210`/`0x0107`，`14-18`、`223-238`） | `NativeWebp.Available=false`。静态 WebP 可能由 WIC 兜底（取决于系统 WebP 编解码器，需确认）；动画 WebP 预览/导入/相似度、WebP→GIF、微信 WebP 预览/转换、QQ 导出/回收验证、壁纸 WebP 等路径会抛异常/跳过/无法使用 |
| `suzu-legacy-palette.dll` | `native/legacy_palette/suzu_quant.c` + `Imaging.h`（适配 Pillow 13.0.0 的 `Quant*.c`，脚本下载并校验）；`scripts/build_legacy_palette.ps1`；保留历史调色板布局，保证 GIF 字节身份可复现 | `build_windows.ps1:119-124`、`173-175` 放到 `bin/` | `Runtime/LegacyAnimatedGif.cs:16-18`、`270-273`（`suzu_quantize`） | `LegacyAnimatedGif.Available=false`。APNG 导入（`LocalImageImport.cs:184-185` 直接 `return null`）失败；TGS→GIF、WebP 动画→GIF、Telegram APNG→GIF、QQ APNG 导出（可回退 PNG）、微信 WXGF 动画 GIF 编码等失效。注意代码并非所有入口都检查该 `Available`（例如 `TelegramStickerOperations.cs:365-367`、`NativeWebp.Gif` 直接调用 `LegacyAnimatedGif.Build`），缺失时可能抛异常而非优雅降级（需按调用链确认） |
| `rlottie.dll` | `build_windows.ps1:127-133` 下载并校验 `rlottie_python-1.3.8-cp37-abi3-win_amd64.whl`，再在 `179-188` 只提取 `rlottie.dll` 与许可证 | `bin/rlottie.dll` | `Runtime/NativeLottie.cs:15-19`、`112-120` | `NativeLottie.Available=false`；TGS 预览、TGS 导入、Telegram TGS→GIF/PNG 失效；TGS 文件无法被 `LocalImageImport` 识别为图片（需确认 WIC 对 gzip TGS 无兜底） |
| `suzu-jbig.dll` | `native/jbig/suzu_jbig.c` + JBIG-KIT 2.1 源码；`scripts/build_jbig_decoder.ps1` 下载并校验 `jbigkit-2.1.tar.gz`，编译 `jbig.c`/`jbig_ar.c`；适配器只暴露 `suzu_jbig_decode` | `build_windows.ps1:119-124`、`176-178` 放到 `bin/` | `Runtime/WeChat/WxgfOpacity.cs:9-29` | `WxgfOpacity.Available=false`；带 JBIG 透明层的 WXGF 解密转换抛 `IOException`。无 alpha 的 WXGF 可能跳过该 DLL（`Decode` 对空字节直接返回全 255），但颜色仍依赖 ffmpeg |
| 精简 `ffmpeg.exe` | `scripts/build_ffmpeg_minimal.sh`：FFmpeg 8.1.3、libvpx 1.17.0、zlib 1.4；只启用 VP9/HEVC 解码、matroska/hevc 解复用、GIF/image2 封装、gif/png 编码和必需滤镜；禁用网络；`build_windows.ps1` 校验配方哈希和缓存 | `bin/ffmpeg/ffmpeg.exe`（`build_windows.ps1:189-190`） | `Runtime/StickerVideoConverter.cs:13-19`、`30-145`；`Runtime/WeChat/WeChatStickerOperations.cs:413-492` | `StickerVideoConverter.Find` 返回 null；`import`/TG 下载的 WebM 转 Gif/PNG、WXGF 颜色 HEVC 解码、微信 WXGF 转码失效；`import` WebM 可能直接清洗失败（`LocalImageImport.cs:179-181` 只有 ffmpeg 存在才走转换）。TGS 不依赖 ffmpeg |

### 5.2 构建、打包与校验证据

- WPF 发布脚本 `build_windows.ps1:119-190` 准备并复制以上 5 个原生依赖；`PackageLayout.Required` 还要求 `bin/suzu-webp.dll`、`bin/suzu-legacy-palette.dll`、`bin/rlottie.dll`、`bin/ffmpeg/ffmpeg.exe`（`win_updater/PackageLayout.cs:17-20`）；`WindowsInstall.ProgramFiles` 同样要求这四个文件（`win_frontend/WindowsInstall.cs:12-13`）。
- WPF 程序 `--verify-install` 启动探测会检查 `NativeWebp.Available && LegacyAnimatedGif.Available && NativeLottie.Available && WxgfOpacity.Available`（`win_frontend/App.xaml.cs:20-29`）。
- `suzu-webp.dll` 的下载/编译细节见 `scripts/build_webp_decoder.ps1:9-42`；`suzu-legacy-palette.dll` 见 `scripts/build_legacy_palette.ps1:10-47`；`suzu-jbig.dll` 见 `scripts/build_jbig_decoder.ps1:7-22`；FFmpeg 配置见 `scripts/build_ffmpeg_minimal.sh:59-82`；相关说明见 `docs/ffmpeg-minimal.md`、`docs/wxgf-decoder.md`。
- WinUI 当前构建脚本 `build_winui.ps1:26-57` 只调用 MSBuild，不复制上述原生依赖；`winui_frontend/SuzuEmojy.WinUI.csproj:20-30` 只有 WindowsAppSDK、BuildTools、WPF FrameworkReference、ico/config/sample-data/Assets 内容项。若现在直接复用运行层，所有依赖原生 DLL/ffmpeg 的功能都会出现“找不到 DLL/ffmpeg”的降级或失败。

### 5.3 系统/平台依赖

- **`winsqlite3.dll`**：`Runtime/WindowsSqlite.cs:16` 固定 P/Invoke Windows 自带的 `winsqlite3.dll`（搜索 System32，`162-218`）。不随包分发；若系统镜像移除了该组件，快照、索引维护、ZIP 等全部数据库读写失败。`docs/windows-packaging.md:15` 也说明这一点。
- **WPF/WIC 图像栈**：PNG/JPEG/GIF/APNG 补丁帧/图标校验、Wallpaper 需要 `PresentationCore`/`WindowsBase`；WinUI 项目已有 `FrameworkReference Microsoft.WindowsDesktop.App.WPF`（`SuzuEmojy.WinUI.csproj:24`）。本审计未构建/运行，WPF 图像类型在 WinUI 进程的运行时行为仍需验证。
- **`System.Drawing.Common`**：`GifPreview` 真实使用。.NET 8 WindowsDesktop 共享框架安装目录中存在该 DLL（本机检查到 `8.0.x` 下有 `System.Drawing.Common.dll`）；当前工作区 WinUI csproj 已显式引用 8.0.32（`SuzuEmojy.WinUI.csproj:23`），但仍需在实际发布时确认其进入输出；若缺失需要包引用或将 GIF 预览解码改为 WIC/WinRT。
- **Shell COM/回收站**：`WindowsRecycleBin` 通过 `ole32`/`shell32` 删除到回收站；失败时 `qq_recycle` 只记录警告，不会删除图库图片（`QqStickerOperations.cs:95-101`）。
- **网络/TLS**：`LanSyncHost` 使用自签名 X509 和 TLS1.2（`LanSyncHost.cs:72-86`、`215-240`）；Telegram 在 .NET 8 使用 `HttpClientHandler` 代理；`WindowsTelegramProxy` 仅在 `NETFRAMEWORK` 编译（`WindowsTelegramProxy.cs:1-8`）。
- **`QRCoder`**：仅在 WPF LAN 对话框生成二维码（`win_frontend/LanSyncDialog.cs:9`、`145-147`），运行层不依赖它。

---

## 6. 三种复用方案比较与推荐

| 维度 | A：链接纯 Runtime 到 WinUI 共享核心 + WPF 图像适配 | B：拆独立共享类库同时供 WPF/WinUI | C：WinUI 通过独立 WPF 服务/命令行桥接 |
|---|---|---|---|
| 改动量 | 小到中：WinUI csproj 增 Compile/Content 项、原生文件复制；少量 shim（版本、ManagedWallpaper、UiLanguage 分流）；WinUI 写 WPF→WinUI 图像桥和预览播放器 | 大：移动/重构 89 个 Runtime 文件与入口，统一命名空间/可见性，类型拆分，WPF 与 WinUI 两端改引用，更新测试和构建脚本 | 中到大：新建服务进程/协议、序列化 DTO（预览、进度、取消、批量行）、会话状态、流式 LAN、安装/更新、进程生命周期和单实例协调 |
| 上游侵入性 | 低到中：可以主要在 WinUI 侧完成；若要把 `Preview` 类型改成平台无关或拆分 `UiLanguage`，需少量 WPF 源码改动 | 高：会改变目录、项目边界和公共内部 API，WPF 和测试都需回归 | 低（若不改 WPF 源码），但新增独立服务和协议，长期维护两个进程 |
| 打包复杂度 | 中：WinUI 发布需把 5 个原生文件/ffmpeg 复制到 `AppContext.BaseDirectory` 及 `ffmpeg/` 子目录；若保留 WPF 引用需带 WPF 程序集（随 WindowsDesktop 共享框架/或自包含）。包体积和许可文件要处理 | 中到高：多一个共享程序集/DLL及原生文件；需改 build_winui/build_windows 两套脚本 | 高：WPF 服务自身也需要完整 .NET/WPF/原生依赖；若用户同时运行 WPF 和 WinUI 会有两个进程/文件锁/数据竞争；需要 IPC 安全、超时和升级一致性 |
| 功能对等程度 | 最高：直接复用已验证的 54 个 action、ZIP/QQ/TG/微信/LAN/维护/更新服务（更新安装仍需按 WinUI 包布局适配） | 高：取决于重构是否彻底，预览/图像适配仍存在；短期可能出现回归 | 中：文本/批量命令可以转发，但预览、微信内存会话、LAN 流、进度/取消、UI 确认（扫描/清缓存/覆盖/配对/安装）需要逐项 RPC 设计，容易只覆盖部分功能 |
| 主要风险 | WPF 图像类型与 WinUI 控件混用需实测（MTA、冻结、内存、性能）；System.Drawing.Common 是否随发布带入；WPF 引用会把 WPF 程序集带进 WinUI 进程 | 长期重构风险与双端回归；WinUI 可能仍无法摆脱 WPF 图像类型，收益可能被高估 | 进程间协议和状态不一致风险；微信 `wx_scan`→`wx_previews`/`wx_import` 会话、`Synchronize` 直接持有 `Stream`、更新器/启动器依赖本地进程和窗口确认，均难透明桥接 |
| 推荐角色 | **主方案，先落地** | 稳定后的长期整理方案 | 仅作为“不引入 WPF 引用”或只补少量非交互后端的备选 |

### 推荐：A

理由：

1. **当前仓库已经有 A 的编译基础**：WinUI 项目已经引用 `Microsoft.WindowsDesktop.App.WPF`（`winui_frontend/SuzuEmojy.WinUI.csproj:24`），当前工作区 csproj 也已开始链接共享 Runtime；没有证据表明 WPF 图像类型不能在 WinUI 进程中使用（仍需实际构建/运行确认）。
2. **能最快达到功能对等**：54 个 action 的调度、序列化、事务、导入身份、ZIP/QQ/TG/微信、LAN、维护/翻新、更新检查等都已实现；A 可以复用原始代码，减少重写导致的语义偏差。
3. **当前 WinUI 的最大缺口是写入和命令能力，而不是 UI 框架不兼容**：把 `LibraryCommands` 和 Runtime 链接进来即可一次性覆盖绝大部分缺口；UI 只需重做页面、拖拽采集、预览/缩略图转换和部分原生拖拽 OLE 桥。
4. **B 的收益可以后置**：A 落地后，把已经证明稳定的运行层再抽共享类库更安全；届时可以顺便把 `PreviewFrames`、`UiLanguage`、版本号等边界清理成平台无关接口。现在直接做 B 会把大量时间花在移动代码和双端回归上，而 WinUI 的功能缺口仍存在。
5. **C 不适合作为首选**：它的协议成本高，尤其是微信扫描/导入的内存会话、LAN 同步的流式传输、更新器/启动器的进程与窗口确认；而且 WinUI 与 WPF 同时写同一图库的数据竞争风险并不会因拆进程而自动消失。

> 结论：**优先 A**。如果项目长期明确要维护 WPF + WinUI 两个前端且要求共享核心不引用 WPF，则在 A 稳定后再迁移到 B；C 只建议用于少量后台维护/一次性任务，不建议承载预览、微信会话、LAN 同步和就地更新。

---

## 7. 最小可行第一步清单

以下步骤不要求先改 WPF 行为；建议先在 WinUI 侧建立可编译的共享核心，再逐步接入 UI。所有路径为仓库相对路径。

### 第一步：建立共享编译集（WinUI csproj）

在 `winui_frontend/SuzuEmojy.WinUI.csproj` 中新增/调整：

1. 通配链接运行层：
   - `..\win_frontend\Runtime\**\*.cs`（链接到 `Shared\Runtime\...`）
   - 保留 `LibrarySnapshot.cs` 的显式项（它不在 Runtime 目录下）；显式去掉当前重复的 4 个 Runtime 文件（`LibrarySnapshotReader.cs`、`LibraryPalettes.cs`、`RuntimePrimitives.cs`、`WindowsSqlite.cs`），或将这 4 个从通配中排除。
2. 加入根目录和共享文件：
   - `..\win_frontend\LibraryCommands.cs`
   - `..\win_frontend\LibraryCommandScheduler.cs`
   - `..\win_frontend\LibraryEditPreview.cs`
   - `..\win_frontend\GifPreview.cs`
   - `..\win_frontend\MediaThumbnail.cs`
   - `..\win_frontend\ImportFormats.cs`（若同时接管收件箱）
   - `..\win_frontend\UiLanguage.cs`（或替换为纯实现）
   - `..\win_frontend\PortableLayout.cs`、`WindowsInstall.cs`、`WindowsInstance.cs`（若接启动维护/更新）
   - `..\win_frontend\Controls\PreviewFrames.cs`（若接受 WPF 预览 DTO）
   - `..\win_updater\PackageLayout.cs`、`UpdateGate.cs`、`UpdateTransaction.cs`（若接更新检查/安装）
3. 移除/合并 `winui_frontend/Services/SharedNames.cs`，避免 `ManagedWallpaper` 重复定义；检查 `UiLanguage` 是否与 WinUI 自建同名类型冲突。当前工作区已完成移除并加入了 `UpstreamCompatibility.cs` 版本桩；最终仍需以构建结果复核。
4. 处理本地化：若链接 `UiLanguage.cs`，将 `..\win_frontend\Localization\*.json` 作为 `EmbeddedResource`，`LogicalName` 为 `SuzuEmojy.Windows.Localization.%(Filename)%(Extension)`；否则在 WinUI 提供具有 `IsSupported/T/F` 等成员的纯 `UiLanguage` 实现。
5. 提供 `AboutPage.InstalledVersion` 的替代：在 WinUI 侧提供 `SuzuEmojy.Windows.AboutPage` 静态版本桩（或从 `ExchangeV1Export` 的小改动改为公共版本接口）；版本取 WinUI 程序集的 `AssemblyInformationalVersionAttribute`，与 WPF 版本 2.1.2 对齐。
6. 确认/补充 `System.Drawing.Common`：如实际编译/发布缺失，为 WinUI 项目添加相应包引用或替换 `GifPreview` 的 GIF 解码实现。

### 第二步：原生文件与路径契约

1. 在 WinUI 输出目录放置（或由构建脚本生成/复制）`suzu-webp.dll`、`suzu-legacy-palette.dll`、`rlottie.dll`、`suzu-jbig.dll` 以及 `ffmpeg/ffmpeg.exe`（连同许可证/THIRD_PARTY 文本）。路径以 `AppContext.BaseDirectory` 为准（`NativeWebp.Available`、`NativeLottie.Available`、`LegacyAnimatedGif.Available`、`WxgfOpacity.Available`、`StickerVideoConverter.Find` 均这样查找）。
2. 构建 WinUI 时传入 `repository = AppContext.BaseDirectory`、`data = LaunchOptions.DataRoot` 构造 `LibraryCommands`；`StickerVideoConverter.Find` 会查找 `<repository>/ffmpeg/ffmpeg.exe` 或 `<repository>/dist/ffmpeg-minimal/ffmpeg.exe`（`StickerVideoConverter.cs:13-19`）。
3. 按 WPF 的 `App.xaml.cs:20-29` 实现启动依赖探测，至少在缺库时向用户给出可见错误，而不是静默失去功能。
4. 在 `build_winui.ps1` 中增加原生依赖的构建/复制步骤；不要在源码未打包时假装可用（目前脚本只编译，`build_winui.ps1:26-57`）。

### 第三步：生命周期/数据保护

在 WinUI 启动、关闭和长时间后台任务中接上：

1. `.suzu-library.lock`：`LibraryRootLease.Acquire(data)`（与 `win_frontend/App.xaml.cs:65` 对齐）；若图库正在被 WPF 独占，WinUI 应明确提示用户并拒绝写入。
2. 启动恢复：`IndexEditRecovery.Recover(data)`、`StartupLibraryRefurbish.Recover(data)`、`LanSyncWindowsLibrary.RecoverPending(data, CancellationToken.None)`。
3. 首次/常规维护：`StartupLibraryRefurbish.RunOnce`（含后台发布）、`NativeLibraryMaintenance.RunOnce`（或 `startup_maintenance` action）、`warm_indexes` / `warm_import_indexes` 的调用时机；参考 `win_frontend/App.xaml.cs:66-80` 和 `Desktop/DesktopSession.cs:233-255`。
4. 把 WinUI 的直接写入逐步替换为 `LibraryCommands`：
   - 标签、分类、加入/移出、删除等改用 `tags`/`add_tags`/`remove_tags`、`create_category`、`rename_category`、`category_icon`、`category_order`、`add`/`remove`/`move`、`remove_category`、`delete`、`order*`、`recent`、`import` 等 action；
   - 保留 `LibraryStore` 只作为 WinUI 自有数据的存储（`winui-panel.json`、`winui-clipboard.json`）或迁移适配层，避免双写同一 JSON/SQLite；
   - WinUI 现有 `ImportClipboardImageAsync`/`ImportLocalImageAsync` 要改为先写临时文件，再调用 `import` 走清洗/身份/事务；否则 WPF 打开时还会补维护，且两份程序的重复判定不同。

### 第四步：预览与图像适配接口

二选一，建议先选 1：

1. **WPF 图像桥（小改动）**：新增 WinUI 侧 `WpfBitmapBridge`：
   - 输入已冻结的 WPF `BitmapSource`（或 `PreviewFrames.Current`）；在后台线程 `CopyPixels` 为 `BGRA`、`width/height`，再创建 WinUI `SoftwareBitmapSource`/`WriteableBitmap`；WinUI 动画播放器复用帧延迟/plays（可参考 WPF `PreviewFrames` 的 `Advance` 语义）。
   - 先处理 `StickerPreviewMedia.Read` 的 `Still`/`Native` 和 `WindowsLibraryRuntime.preview_animation` 的 `Animation.Native`；QQ/TG/微信共用。
2. **填平台中立字段（中长期）**：让 `StickerPreviewMedia.Read` 生成 `Data`/`Animation`、`PreviewAnimation.Frames` 生成 base64 PNG 帧；利用现有 WPF 回退消费路径验证一致性。完成后可逐步删去 WinUI 对 WPF 图像类型的直接引用，也为 B 方案铺路。

补充：`MediaThumbnail.Load` 的 WPF 解码结果同样可以走同一个图像桥；WinUI 现有 `ThumbnailService` 若已用 WinRT 解码，可按需保留，但导入后的图片清洗/转换必须由共享层执行。

### 第五步：UI 入口和平台功能适配

- WinUI 页面按 WPF `ExchangePage`、`ExternalStickerPage`、`SimilarityPage`、`TelegramBatchPage` 的业务动作接入 `LibraryCommands`；Windows 拖拽/剪贴板/托盘/热键/窗口位置由 WinUI 自己的窗口层实现（不要移植 WPF XAML/Dispatcher 代码）。
- 微信私有拖拽：在 WinUI 窗口上实现等价的 Win32 OLE drop 桥（参考 `Desktop/WeChatOleDropBridge.cs` 的 `IDropTarget`/`RegisterDragDrop` 流程）和拖拽源识别；Runtime 的 `wx_drag` 只接收已采集的 `WeChatDragFile[]`。
- LAN 配对/二维码：WinUI 侧需要实现 `LanSyncHost` 握手确认和二维码显示（可复用核心协议，UI 重新写；`QRCoder` 需要加成 WinUI 依赖或改用其他二维码库）。
- 更新：如果就地面向 WinUI 更新，要扩展包布局 marker、`PackageLayout.Required`、启动器/更新器白名单（当前硬编码 `SuzuEmojy.Windows.exe`）或采用新的更新协议；在此之前只复用检查/下载服务不能实现安装。

---

## 8. 需确认事项

1. **WinUI 进程内使用 WPF 图像类型的运行时行为**：虽然项目已有 `FrameworkReference WPF`，但需实际构建/运行确认 WPF `BitmapDecoder`/`BitmapSource` 在 WinUI AppDomain、MTA 工作线程、冻结后跨线程读取的稳定性、内存释放和与 Windows App SDK 的共存。
2. **`System.Drawing.Common` 是否随 WinUI 发布**：当前工作区 `SuzuEmojy.WinUI.csproj` 已显式引用 8.0.32，本机 WindowsDesktop 共享框架中也存在该程序集；实际 WindowsAppSDK 发布输出是否稳定带入、与共享框架版本是否冲突需验证。
3. **静态 WebP 的 WIC 兜底**：`LocalImageImport`/`GifPreview` 在 `NativeWebp.Available=false` 时能否通过 WIC 解码静态 WebP，取决于目标 Windows 10/11 的 WIC WebP 编解码器；代码显式路径会跳过原生解码，实际是否可用需在目标系统测试。
4. **WinUI 的默认数据目录与 WPF 便携包目录不同**：WPF `WindowsInstall` 默认 `<安装根>/data`，WinUI `LaunchOptions` 默认 `<exe 目录>/data`；两者共用时需显式 `--data`，且当前 WinUI 未获取 `.suzu-library.lock`，存在双写风险。
5. **更新器/包布局**：`PackageLayout`/`UpdateTransaction`/`win_launcher`/`win_updater` 对 WPF 版 `SuzuEmojy.Windows.exe` 和 `windows-preview.json` 的硬编码，决定了 WinUI 是否/如何接入就地更新；需产品层面先确定更新策略。
6. **`LibraryCommands` 与原 WPF UI 的一个细节**：`LibraryCommands.Run` 的 `ReportProgress`、`CancelFile` 在当前仓库无消费点；若 WinUI 要以它们作为协议字段，需与上游确认预期语义。
7. **微信拖拽 OLE 桥**：当前 WPF 的 `WeChatOleDropBridge` 依赖 WPF OLE drop target 的私有 `OleDropTargetInterface`；WinUI 3 的拖放实现是否能接管微信无标准格式载荷、以及注册/撤销的时序，需单独验证。
8. **`AboutPage.InstalledVersion` 与 WinUI 版本**：`ExchangeV1Export` 目前用 WPF `AboutPage` 的程序集版本写入 ZIP manifest 的 `app_version`；WinUI 若提供版本桩，需确保实际发布版本号一致（当前两者 csproj 都是 2.1.2）。
9. **更新服务与原生文件**：`WindowsReleaseService` 和 `PackageLayout` 当前对 WPF 包命名/内容做硬编码校验；如果 WinUI 仅复用检查/下载而不改变包布局，无法安装，需确认是否接受此限制。

---

## 附录 A：Runtime 中无直接 WPF 引用的文件（68 个）

以下列表由文件内容检索 `System.Windows.*` 得到（仅用于核对完整性；其中部分经图像模块间接依赖 WPF）。`Runtime` 共 89 个 `.cs`，其中 4.1 所列 21 个直接依赖 WPF，其余 68 个如下：

`Crc32.cs`、`ExchangeV1Import.cs`、`ExchangeV1Split.cs`、`FrameworkCollections.cs`、`FrameworkProcess.cs`、`GifContentMatch.cs`、`GifSyncValidation.cs`、`InboxLibraryImport.cs`、`IndexEditRecovery.cs`、`IsExternalInit.cs`、`LanReconciliation.cs`、`LanSyncHost.cs`、`LanSyncMerge.cs`、`LanSyncWindowsLibrary.cs`、`LanSyncWorkers.cs`、`LegacyAnimatedGif.cs`、`LibraryDatabases.cs`、`LibraryDeletion.cs`、`LibraryEdits.cs`、`LibraryFileExport.cs`、`LibraryImagePaths.cs`、`LibraryIndexWarmup.cs`、`LibraryIngestPlan.cs`、`LibraryPalettes.cs`、`LibraryPreferences.cs`、`LibraryRefurbish.cs`、`LibraryResourceIngest.cs`、`LibraryRootLease.cs`、`LibrarySnapshotReader.cs`、`LinkedImageImport.cs`、`LocalFolderImport.cs`、`NativeLibraryMaintenance.cs`、`QqCacheDiscovery.cs`、`RuntimePrimitives.cs`、`StartupLibraryMigration.cs`、`StartupLibraryRefurbish.cs`、`StickerVideoConverter.cs`、`StoredZipVolume.cs`、`TelegramConnectionDefaults.cs`、`TelegramStickerClient.cs`、`TelegramStickerOperations.cs`、`UniqueStickerFile.cs`、`UpdateInstallation.cs`、`WindowsCommandLine.cs`、`WindowsLibraryRuntime.cs`、`WindowsRecycleBin.cs`、`WindowsReleaseService.cs`、`WindowsSqlite.cs`、`WindowsTelegramProxy.cs`、`WeChat/AccountDiscovery.cs`、`WeChat/AppEmojiXml.cs`、`WeChat/EmoticonCache.cs`、`WeChat/GifContainer.cs`、`WeChat/ImageBytes.cs`、`WeChat/InternalMessageRecord.cs`、`WeChat/InternalResourceResolver.cs`、`WeChat/IWeChatSourceProbe.cs`、`WeChat/NativeDragPlatform.cs`、`WeChat/NativeMessageLayout.cs`、`WeChat/PeImageHeaders.cs`、`WeChat/QtSourceProbe.cs`、`WeChat/WeChatAccountIdentity.cs`、`WeChat/WeChatModuleCache.cs`、`WeChat/WeChatOriginalDownload.cs`、`WeChat/WeChatOriginalMatch.cs`、`WeChat/WeChatProcessAccounts.cs`、`WeChat/WxgfContainer.cs`、`WeChat/WxgfOpacity.cs`。

其中 `LibraryImportIndex.cs` 因 `InspectAndroid` 引用 `BitmapSource`，已计入 4.1 的 21 个，不在本列表。`WeChat/AndroidStaticGifIdentity.cs` 同理已计入 4.1。`LibraryCommands`、`GifPreview`、`MediaThumbnail`、`UiLanguage`、`Controls/PreviewFrames` 不在 Runtime 目录，但已在 4.2 单独列出。

---

## 附录 B：关键证据索引（按主题）

| 主题 | 主要文件与行号/方法 |
|---|---|
| 命令记录/分派 | `win_frontend/LibraryCommands.cs:12-19`、`127-176` |
| 编辑 action 分派 | `win_frontend/Runtime/LibraryEdits.cs:19-25`、`92-217`、`220-248`、`263-290`、`296-341` |
| 原生 action 分派 | `win_frontend/Runtime/WindowsLibraryRuntime.cs:12-77` |
| 调度通道 | `win_frontend/LibraryCommandScheduler.cs:15-22`、`24-33` |
| ZIP v1 | `win_frontend/Runtime/ExchangeV1Archive.cs:24-219`、`ExchangeV1Export.cs:39-303`、`ExchangeV1Import.cs:13-59`、`ExchangeV1Split.cs:22-148`、`StoredZipVolume.cs` |
| QQ | `win_frontend/Runtime/QqCacheDiscovery.cs`、`QqCacheScanner.cs:29-332`、`QqStickerOperations.cs`、`WindowsRecycleBin.cs` |
| Telegram | `win_frontend/Runtime/TelegramStickerClient.cs`、`TelegramStickerOperations.cs`、`TelegramConnectionDefaults.cs` |
| 微信 | `win_frontend/Runtime/WeChat/WeChatStickerOperations.cs`、`EmoticonCache.cs`、`WxgfContainer.cs`、`WxgfOpacity.cs`、`AndroidStaticGifIdentity.cs`、`Desktop/WeChatOleDropBridge.cs`、`Desktop/WeChatDragCapture.cs` |
| 导入清洗/身份 | `win_frontend/Runtime/LocalImageImport.cs:173-284`、`LocalFolderImport.cs`、`LibraryResourceIngest.cs`、`ResourceIdentityV1.cs`、`LibraryImportIndex.cs` |
| 相似度 | `win_frontend/Runtime/LibrarySimilarity.cs`、`GifPreview.cs`、`SimilarityV1Hash.cs` |
| LAN | `win_frontend/Runtime/LanSyncHost.cs`、`LanSyncWindowsLibrary.cs`、`LanReconciliation.cs`、`LanSyncMerge.cs`、`win_frontend/MainWindow.LanSync.cs`、`LanSyncDialog.cs`、`docs/lan-sync.md` |
| 维护/翻新 | `win_frontend/Runtime/NativeLibraryMaintenance.cs`、`StartupLibraryRefurbish.cs`、`LibraryRefurbish.cs`、`LibraryIndexWarmup.cs`、`LibraryDatabases.cs`、`IndexEditRecovery.cs`、`docs/windows-library-refurbish.md`、`docs/windows-import-performance.md` |
| 更新 | `win_frontend/Runtime/WindowsReleaseService.cs`、`UpdateInstallation.cs`、`win_updater/*`、`win_launcher/Program.cs`、`win_frontend/AboutPage.xaml.cs:22-23`、`docs/windows-packaging.md` |
| 原生依赖 | `build_windows.ps1:119-190`、`scripts/build_webp_decoder.ps1`、`scripts/build_legacy_palette.ps1`、`scripts/build_jbig_decoder.ps1`、`scripts/build_ffmpeg_minimal.sh`、`native/jbig/suzu_jbig.c`、`native/legacy_palette/suzu_quant.c`、`docs/ffmpeg-minimal.md`、`docs/wxgf-decoder.md` |
| WinUI 当前共享/写入 | `winui_frontend/SuzuEmojy.WinUI.csproj:20-49`（含并行工作区的新增链接）、`winui_frontend/Services/LibraryStore.cs`、`winui_frontend/Services/PanelPreferences.cs`、`winui_frontend/App.xaml.cs`、`winui_frontend/README.md:123-129` |
| WPF 启动/锁/维护时序 | `win_frontend/App.xaml.cs:16-107`、`win_frontend/Desktop/DesktopSession.cs:221-275` |

— 完 —
