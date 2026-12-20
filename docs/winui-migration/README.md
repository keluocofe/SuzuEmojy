# WinUI 3 迁移资料

本目录保存 SuzuEmojy v2.1.2 WPF 功能向 WinUI 3 迁移时的审计、实现差距和进度记录。

## 文档

- [功能对等与迁移计划](feature-parity.md)：逐模块状态矩阵、方案、阶段路线和每轮已验证结果。
- [上游用户可见功能清单](upstream-ui-feature-inventory.md)：WPF 2.1.2 的 UI 行为逐项审计。
- [上游运行层复用审计](upstream-runtime-audit.md)：运行层命令、数据格式、原生依赖和 WPF 耦合分析。

## 当前实现

WinUI 前端入口为 `winui_frontend/SuzuEmojy.WinUI.csproj`，当前已接入的运行层能力包括：

- 本地文件/文件夹导入：自动扫描目录、分类归属、清洗/缩放、去重、进度/取消/汇总。
- ZIP v1 资源包导入、全部/当前分类导出、分卷。
- 标签、分类创建/加入/移出/移动、排序、原始文件导出、批量删除。
- 分类夹管理：重命名、Emoji/图片图标、恢复默认图标、拖动排序（插入线、`category_order`）、导出此分类夹、删除（可选同时彻底删除分类图片）、分类多选批量删除（只删分类关系）；卡片菜单支持添加到/移动到/移出分类夹、设为分类图标、从分类夹移出。
- 主图库多选（Ctrl/Shift、全选、批量选择菜单）、批量关键词、分类、排序、导出、删除；单张删除与分类操作已迁移到上游 `delete`、`rename_category`、`category_icon`、`category_order`、`remove_category`、`remove_categories`、`add`、`move`、`remove`。
- 主图库拖放：内部拖动排序（`order_anchor`、落点插入线、画廊边缘自动滚动、同文件无操作）、卡片拖到分类夹添加、外部文件/目录/链接/位图拖入（当前分类作用域）、拖出文件（`StorageItems`，受限路径回退 `LocalAppData` 缓存）。
- 独立「导入导出」页：资源包导入、导出全部、指定分类夹合并/按分类分别导出、分卷、本地导入、QQ 扫描入口。
- 局域网同步弹层（按上游 `LanSyncDialog` 直接移植）：二维码/配对码/地址、主动同步或收发资源包、确认/拒绝与流式同步适配；真实手机联调待复验。
- QQ 缓存发现/扫描/静态预览/双击大图动图预览/导入/导出/清理。
- 下载 TG 贴纸页（按上游 Telegram 分支移植）：链接/包名解析、Token/代理/格式/ZIP、预览与多选、下载/入库、导出资源包、测试连通性和批量打包弹层。
- 扫描微信聊天表情页（按上游微信分支移植）：目录/账号/分组、格式与目标分类夹、预览、导入导出所选/全部，只读不改缓存。
- 关于页（按上游 `AboutPage` 移植）：版本/作者/特性/致谢/许可/外链/群号复制、检查更新与下载校验更新 ZIP。
- 感知哈希相似图片扫描、分组、勾选删除、大图检查器（方向键/Delete/Esc）、阈值修改与筛选变化 180ms 自动重匹配。
- 查找相似版本（右键贴纸 / 剪贴板图片）与并排对比合并：共享 `LibrarySimilarity` 支持外部参考图匹配。
- 托盘图标与菜单（打开面板、打开表情库、最近使用、导入表情、暂停/恢复热键、退出）；双全局热键独立键盘监听录入与重注册。
- 迷你快速面板：最近 / 常用 / 收藏、全库搜索、光标处弹出、宽高可配置、方向键 + Enter 操作、展开完整面板。
- 表情库浏览增强：300ms 搜索防抖、同义/近义词搜索、搜索历史、标签补全、智能分类（内置范围 + 自定义规则）、分类夹置顶、图标/文字侧栏、悬停大图/动图预览、`Ctrl+滚轮` 缩放、虚拟化卡片网格与 LRU 缩略图缓存。
- 回收站与撤销（`data/winui-recovery/`）：删除/批量删除/分类夹连图删除统一移至回收站，可恢复、清理与设置保留期限；`winui-browsing.json` 保存使用次数、搜索历史、智能规则、置顶与回收站保留期限。
- 识别图中文字（Windows 本地 OCR 生成标签建议）与本地 AI 标签（本机 k-NN 推荐已有标签，人工确认后追加）。
- 分区设置页（常规 / 外观 / 快捷键 / 导入与发送 / 图库维护）：置顶、开机自启（`--autostart` + `StartupApproved` 校验、有唤回途径时隐藏启动）、语言选项、外观模式（跟随系统/浅色/深色）、系统字体、关闭动画、侧栏提示、预览大小/延迟、快速面板宽高、最近上限、缩略图大小、静态图转单帧 GIF、旧图库维护、索引预热与关于入口。
- 发送与剪贴板：静态图转单帧 GIF、共享 `AutoPaste`/`WindowsInput`/`FileClipboard` 自动粘贴交接（目标或剪贴板变化时取消并提示）、剪贴板位图/文件经临时文件走上游 `import` 管线。
- 图库独占锁、启动时索引恢复/翻新恢复/LAN 恢复入口。
- WPF 位图到 WinUI 图片的 QQ 预览桥接；上游原生 WebP/Lottie/JBIG/FFmpeg 组件随输出分发。

当前已验证的构建入口：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File build_winui.ps1 -Configuration Release
```

发行版打包（生成 `dist\winui-packages\SuzuEmojy-WinUI-2.1.2-win-x64\`、同名 ZIP 与 `.sha256`）：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts\package_winui_release.ps1 -Configuration Release
```

输出要求 .NET 8 Desktop Runtime（共享运行层使用 WPF 图像栈），详见 `winui_frontend/README.md` 与 [WinUI 发行说明](../winui-release-notes.md)。

## 界面截图

- [快速面板](../winui-panel.png)
- [迷你快速面板](../winui-mini-panel.png)
- [表情库管理页](../winui-panel-manager.png)
- [设置页：常规](../winui-panel-settings.png)
- [设置页：外观](../winui-panel-style.png)
- [设置页：快捷键](../winui-panel-hotkeys.png)
- [QQ 聊天表情扫描](../winui-qq-scan.png)
- [相似图片去重](../winui-similarity.png)
- [多选与批量操作](../winui-batch.png)

## 尚未迁移的主要模块

- 微信主图库拖入/私有 OLE 拖拽/原图匹配联调；Telegram 真实 Token 联调、详情动画、日志/帮助和保存路径记忆。
- 设置页剩余可视化项：主题色、背景图/模糊/亮度/遮罩、动画时长、侧栏图标尺寸等（置顶/自启/语言与外观模式/系统字体/关闭动画/侧栏提示/预览/快速面板尺寸/最近上限/缩略图大小/静态转 GIF/热键录入/维护/关于与回收站均已对接；语言界面文案尚未接入 `UiLanguage`）。
- 分类夹拖动边缘自动滚动；相似图片结果虚拟化与动图悬停播放；QQ 悬停/固定详情、操作日志和使用帮助；Telegram 批量逐行实时进度。
- 收件箱监视、导入队列与 URL 直接输入框；拖出文件到资源管理器的端到端落盘验证。
- 局域网同步真实手机配对/同步联调（本机测试环境证书存储受限）。
- 上游 `WindowsRecycleBin` 在真实桌面环境中的回收站语义复验（本机测试环境限制标准 Shell 删除行为）。
- 就地安装/重启更新方案（关于页当前仍为下载校验后手动解压安装）。

维护方式：每完成一批功能，先在 `feature-parity.md` 的矩阵和“迁移进展日志”中记录，并更新 `winui_frontend/README.md` 中对应的用户说明与截图。
