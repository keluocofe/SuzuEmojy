# 🥟 SuzuEmojy · WinUI 3 粉色快捷面板

<p align="center">
  <img src="https://img.shields.io/badge/Platform-Windows%2010%20%7C%2011-0078D4?style=flat-square&logo=windows&logoColor=white" alt="Platform">
  <img src="https://img.shields.io/badge/UI-WinUI%203%20%7C%20Pink%20Theme-E8707F?style=flat-square" alt="UI">
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-GPL--3.0-orange?style=flat-square" alt="License"></a>
  <a href="https://github.com/keluocofe/SuzuEmojy/releases"><img src="https://img.shields.io/github/v/release/keluocofe/SuzuEmojy?include_prereleases&style=flat-square&color=brightgreen" alt="Release"></a>
</p>

<p align="center">
  <a href="#-suzuemojy-winui-3-简体中文"><b>简体中文</b></a> | <a href="#-suzuemojy-winui-3-english"><b>English</b></a>
</p>

<p align="center">
  <img src="docs/winui-panel.png" width="82%" alt="WinUI 3 粉色快捷面板">
</p>

---

<span id="-suzuemojy-winui-3-简体中文"></span>

## 🥟 SuzuEmojy (WinUI 3 · 简体中文)

> **为 Windows 打造的本地表情包管理工具，全新 WinUI 3 粉色快捷面板**  
> 按下快捷键唤出面板，搜索、点选、发送一气呵成；所有数据只保存在本机。

本仓库是 [IxinorTyan/SuzuEmojy](https://github.com/IxinorTyan/SuzuEmojy) 的 fork（GPL-3.0），在保留原有 WPF 前端的同时新增了完整的 **WinUI 3 前端**（`winui_frontend/`）：按设计参考图复刻的粉色快捷面板、迷你快速面板、表情库管理页，以及支持**键盘监听录入、独立设置**的双全局热键。

### 📸 界面预览

<p align="center">
  <img src="docs/winui-panel.png" width="48%" alt="粉色快捷面板">
  <img src="docs/winui-mini-panel.png" width="23%" alt="迷你快速面板">
</p>
<p align="center">
  <img src="docs/winui-panel-manager.png" width="48%" alt="表情库管理页">
  <img src="docs/winui-panel-hotkeys.png" width="48%" alt="快捷键独立设置与键盘监听录入">
</p>

### ✨ 新版 UI 亮点

- **粉色快捷面板主题复刻**：面板底色 `#FCBDC2`，暗玫红侧栏 `#8F6770`；选中分类带四段阶梯渐变过渡到面板底色；侧栏顶部为圆形吉祥物按钮（进入表情库）；主区 5 列网格（每列 179 × 190），选中项为 8 px 浅奶白 `#FFF2E8` 描边方框；字号随图文比例在 33 / 30 / 38 之间切换，支持 50%–250% 面板 DPI 缩放和 Win11 小圆角开关。
- **双全局热键，独立设置 + 键盘监听**：「唤醒快捷键」（默认 `Ctrl + Shift + E`）与「快速面板快捷键」（默认 `Alt + 2`）各自独立。在 **表情库 → 设置 → 快捷键** 中点击快捷键框即进入键盘监听模式，直接按下组合键即可录入；实时预览修饰键，自动检查组合键冲突与系统占用，支持 `Esc` 取消、`Backspace` 清除停用、单独「恢复默认」，录入后立即写入 `config.json` 并重新注册，无需重启。托盘菜单还可一键暂停/恢复热键。
- **迷你快速面板**：按 `Alt + 2` 或托盘「最近使用」在光标附近弹出，提供「最近 / 常用 / 收藏」三个页签和全库搜索，方向键选择、`Enter` 发送、`Esc` 收起，右上角可展开完整面板。
- **表情库管理页**：点击侧栏顶部吉祥物按钮打开。支持分类夹（置顶、图标/文字侧栏、自定义图标、拖动排序）、收藏、智能分类（最近使用 / 最近添加 / 高频使用 / 未分类 / 无标签 / 动图与自定义规则）、同义词实时搜索与搜索历史/标签补全、悬停大图与动图预览、`Ctrl + 滚轮` 无级缩放、多选与批量操作。
- **管理与创作工具**：查找相似版本并排合并、感知哈希去重、Windows 本地 OCR 识别图中文字、本地 AI 标签推荐（纯本机 k-NN，不上传图片）、回收站与撤销、资源包（ZIP）导入/导出/分卷、本地图片与文件夹自动扫描归类、从剪贴板添加、QQ 聊天表情扫描、微信聊天表情扫描、Telegram 贴纸包下载、局域网同步。
- **现代化设置页**：五个分区——常规 / 外观 / 快捷键 / 导入与发送 / 图库维护与关于；可设置外观模式、系统字体、关闭动画、隐藏与收起行为、预览尺寸与延迟、缩略图大小、开机自启隐藏启动等。
- **完全本地化**：图片、标签、配置与缓存均保存在程序目录的 `data/` 下，与 WPF 2.1.2 共用同一图库格式（同一时间仅由一个前端打开）。

### ⌨️ 快捷键与操作速查

| 操作 / 快捷键 | 功能说明 | 备注 |
| :--- | :--- | :--- |
| `Ctrl + Shift + E` | 唤出 / 隐藏完整快捷面板 | 默认值，可在「设置 → 快捷键」中单独重设 |
| `Alt + 2` | 唤出迷你快速面板（最近 / 常用 / 收藏） | 默认值，可独立重设 |
| `方向键` | 移动选中框 | 搜索词非空时 `←` `→` 留给光标 |
| `Shift + 方向键` | 上一页 / 下一页 | 完整面板内 |
| `1`–`9` | 切换到对应分类页 | 搜索词为空时 |
| `Enter` / 双击贴纸 | 发送当前选中的贴纸 | 发送后按设置决定是否收起 |
| `Ctrl + V` | 从剪贴板添加图片 | 搜索词为空时导入剪贴板图片 |
| `Ctrl + 鼠标滚轮` | 缩放表情缩略图 | 表情库内 40–300 无级缩放 |
| `Esc` | 关闭弹层 / 清空搜索 / 收起面板 | 逐级退出 |

**自定义快捷键**：打开表情库 → 齿轮「设置」→「快捷键」→ 点击「唤醒快捷键」或「快速面板快捷键」输入框进入键盘监听模式（框内显示「请按下快捷键…」，按住修饰键时实时预览 `Ctrl + Shift + …`）→ 按下新的组合键完成录入。组合键需包含 `Ctrl` / `Alt` / `Win` 之一再按非修饰键，或 `Shift` + `F1`–`F24`（`F12` 除外）。监听时 `Esc` 取消、`Backspace` / `Delete` 清除并停用、`Tab` 结束监听；每个热键都有独立的「恢复默认」按钮。

### 📥 下载与安装

1. 前往 [GitHub Releases](https://github.com/keluocofe/SuzuEmojy/releases) 下载最新预发布版：
   - `SuzuEmojy-WinUI-2.1.2-win-x64.zip`
   - `SuzuEmojy-WinUI-2.1.2-win-x64.zip.sha256`（校验文件）
2. 解压到任意目录，双击 `SuzuEmojy.WinUI.exe` 即可运行。首次启动会自动创建 `data\` 目录。
3. 运行环境：Windows 10 1809 及以上 x64，需要安装 **.NET 8 Desktop Runtime（x64）**；Windows App SDK 已自包含部署，无需另外安装。
4. 迁移旧图库：退出所有前端后，把原来的 `data\` 目录复制到 `SuzuEmojy.WinUI.exe` 同级目录即可（WinUI 与 WPF 2.1.2 共用同一数据格式，请勿同时打开两者）。

校验压缩包（PowerShell）：

```powershell
Get-FileHash .\SuzuEmojy-WinUI-2.1.2-win-x64.zip -Algorithm SHA256
# 与 SuzuEmojy-WinUI-2.1.2-win-x64.zip.sha256 中的值比对
```

> 当前发行版为预发布（Pre-release），以免影响上游 WPF 客户端的自动更新检查。

### 💻 开发者指南

**环境要求**：Windows 10 1809+ x64、.NET 8 SDK、Windows App SDK 相关 NuGet 包（首次构建自动还原）、PowerShell 5.1+。

```powershell
# 构建 WinUI 3 前端（Debug / Release）
powershell -ExecutionPolicy Bypass -File .\build_winui.ps1 -Configuration Release

# 生成发行版目录 + ZIP + SHA-256（输出到 dist\winui-packages\）
powershell -ExecutionPolicy Bypass -File .\scripts\package_winui_release.ps1 -Configuration Release

# 构建共享运行层的 WPF 前端
dotnet build .\win_frontend\SuzuEmojy.Windows.csproj -c Release -p:UseSystemWindowsRuntime=true
```

- WinUI 3 面板详细说明：[winui_frontend/README.md](winui_frontend/README.md)
- 本版发行说明：[docs/winui-release-notes.md](docs/winui-release-notes.md)
- 迁移覆盖与剩余项：[docs/winui-migration/README.md](docs/winui-migration/README.md)
- 原 WPF 前端说明：[docs/windows-native-frontend.md](docs/windows-native-frontend.md) ｜ [docs/windows-packaging.md](docs/windows-packaging.md)

### 📁 目录结构

```text
SuzuEmojy/
├── build_winui.ps1        # WinUI 3 前端构建脚本
├── build_windows.bat      # 原 WPF 前端封包（双击）
├── build_windows.ps1      # 原 WPF 封包实现
├── winui_frontend/        # WinUI 3 粉色快捷面板、迷你面板与表情库管理页
├── win_frontend/          # 共享运行层与原 WPF 前端
├── win_frontend_tests/    # 原生回归测试
├── win_launcher/          # 便携启动器
├── win_updater/           # Windows 2.x 更新器
├── scripts/               # 构建工具与 WinUI 发行版打包脚本
├── docs/                  # 文档与 WinUI 截图
└── assets/                # 项目素材
```

### 🖥️ 原 WPF 前端（仍保留）

仓库中的 `win_frontend/` 仍是完整的 Windows 2.x WPF 前端（Fluent Design、Mica 半透明、日/夜主题、全局热键、标签搜索、QQ/TG 工具等），与 WinUI 3 前端共享图库读取、相似图、发送与导入管线。原有构建与发行方式不变，详见上方 WPF 文档链接。上游仓库与上游发行版见 [IxinorTyan/SuzuEmojy](https://github.com/IxinorTyan/SuzuEmojy)。

### 🤝 交流与反馈

- 🐛 **Issue 反馈**：欢迎在本仓库 [GitHub Issues](https://github.com/keluocofe/SuzuEmojy/issues) 反馈 WinUI 3 前端的问题与建议；原 WPF 前端问题可提交至 [上游 Issues](https://github.com/IxinorTyan/SuzuEmojy/issues)。
- 💬 **QQ 交流群**：`834586488`（上游社区群，欢迎交流心得、反馈 Bug、分享表情包）。
- 💡 **PR 贡献**：欢迎提交 Pull Request，一起让 SuzuEmojy 变得更好。

### 🙏 致谢与鸣谢

本项目基于 [IxinorTyan/SuzuEmojy](https://github.com/IxinorTyan/SuzuEmojy)（GPL-3.0）修改，保留原项目全部致谢：

- **[QQFavoriteExtract](https://github.com/VanillaNahida/QQFavoriteExtract)** (by [VanillaNahida](https://github.com/VanillaNahida))：QQNT 本地表情扫描、数据解析与提取导出的实现参考。
- **[tg_sticker_downloader](https://github.com/Kiowx/tg_sticker_downloader)** (by [Kiowx](https://github.com/Kiowx))：Telegram 贴纸包解析、下载与转码处理的技术借鉴。
- **[wechat-emoticon-exporter](https://github.com/stilburn007/wechat-emoticon-exporter)** (by [stilburn007](https://github.com/stilburn007))：Windows 微信 4.x 表情缓存解密与只读会话密钥查找算法参考（MIT）。
- **[sticker-manager](https://github.com/wjiajian/sticker-manager)** (by [wjiajian](https://github.com/wjiajian))：微信拖放验收记录与标准拖放接收实现参考。

#### ⚠️ 合规与正确使用声明

1. **仅供个人学习与备份**：QQ 表情扫描、微信表情扫描与 Telegram 贴纸下载等功能仅用于用户对自己合法拥有或授权的表情数据进行本地备份、整理与学习交流。
2. **遵守相关法规与平台规范**：请在遵守相关法律法规及对应平台服务条款的前提下使用本软件。
3. **尊重原创版权**：表情包与贴纸资源的著作权及知识产权归原作者所有，请勿用于未经授权的商业用途或侵权传播；用户需自行承担因不当或违规使用产生的法律责任。

### 📄 许可证

本项目基于 [GNU General Public License v3.0 (GPL-3.0)](LICENSE) 协议开源。

---

<span id="-suzuemojy-winui-3-english"></span>

## 🥟 SuzuEmojy (WinUI 3 · English)

[Back to Chinese version (返回中文版)](#-suzuemojy-winui-3-简体中文)

> **A local meme and emoji sticker manager for Windows, now with a WinUI 3 pink quick panel**  
> Press a hotkey, search, select, and send — everything stays on your PC.

This repository is a fork of [IxinorTyan/SuzuEmojy](https://github.com/IxinorTyan/SuzuEmojy) (GPL-3.0). It keeps the original WPF frontend and adds a complete **WinUI 3 frontend** (`winui_frontend/`): a pink quick panel based on the design reference, a mini quick panel, a full sticker-library manager, and two independently configurable global hotkeys recorded by listening to the keyboard.

### ✨ UI Highlights

- **Pink quick panel theme**: `#FCBDC2` panel background, dark rose `#8F6770` sidebar with a four-step gradient on the selected category, circular mascot button on top of the sidebar (opens the sticker library), 5-column grid (179 × 190 per cell), 8 px cream `#FFF2E8` selection frame, font size 33 / 30 / 38 following the image/text ratio, 50%–250% panel DPI scaling, and a Win11 small-corner toggle.
- **Two independent global hotkeys with key-capture recording**: the main-panel hotkey (default `Ctrl + Shift + E`) and quick-panel hotkey (default `Alt + 2`) are configured separately in **Sticker Library → Settings → Hotkeys**. Click a hotkey box to enter keyboard-listening mode and press the new combination; modifier keys preview live, conflicts and system occupation are validated, `Esc` cancels, `Backspace` clears, each hotkey has its own Reset Default button, and changes are saved to `config.json` and re-registered immediately. The tray menu can pause/resume both hotkeys.
- **Mini quick panel**: press `Alt + 2` or choose "Recent" from the tray to open a compact panel near the cursor with Recent / Frequent / Favorites tabs and full-library search; arrow keys select, `Enter` sends, `Esc` closes, and the expand button opens the full panel.
- **Sticker library manager**: opened from the mascot button. Categories (pinning, icon/text sidebar, custom icons, drag ordering), favorites, smart filters (recent, newly added, frequent, uncategorized, untagged, animated, plus custom rules), live Chinese tag search with synonyms, search history and tag completion, hover preview with animations, `Ctrl + wheel` zoom, multi-select and batch actions.
- **Tools**: find similar versions and merge side by side, perceptual-hash duplicate detection, Windows local OCR, local AI tag suggestions (on-device k-NN, no uploads), recycle bin with undo, ZIP resource packs (import/export/split), local image and folder import with automatic category assignment, clipboard import, QQ and WeChat chat-sticker scanning, Telegram sticker pack download, and LAN sync.
- **Modern settings page**: five sections — General / Appearance / Hotkeys / Import & Send / Library Maintenance & About — including appearance mode, system font, disable animations, hide behaviors, preview size/delay, thumbnail size, hidden autostart, and more.
- **Fully local**: images, tags, settings and caches live in the `data/` folder beside the executable, sharing the 2.1.2 library format with the WPF frontend (only one frontend may open it at a time).

### ⌨️ Shortcuts

| Action / Shortcut | Description | Notes |
| :--- | :--- | :--- |
| `Ctrl + Shift + E` | Show / hide the full quick panel | Default; customize in Settings → Hotkeys |
| `Alt + 2` | Show the mini quick panel (Recent / Frequent / Favorites) | Default; configured independently |
| `Arrow keys` | Move selection | `←` / `→` move the caret while searching |
| `Shift + Arrow keys` | Previous / next page | In the full panel |
| `1`–`9` | Switch to the corresponding category page | When the search box is empty |
| `Enter` / double-click | Send the selected sticker | Whether the panel hides afterwards follows settings |
| `Ctrl + V` | Import an image from the clipboard | When the search box is empty |
| `Ctrl + Mouse wheel` | Smoothly zoom sticker thumbnails | 40–300 in the library |
| `Esc` | Close popup / clear search / hide panel | Step by step |

**Recording a hotkey**: open Sticker Library → Settings (gear) → Hotkeys, click the "Wake hotkey" or "Quick panel hotkey" box to enter listening mode (the box shows "Press a hotkey…" and previews held modifiers as `Ctrl + Shift + …`), then press the new combination. A combination needs `Ctrl`, `Alt` or `Win` plus a non-modifier key, or `Shift` + `F1`–`F24` (except `F12`). While listening, `Esc` cancels, `Backspace` / `Delete` clears and disables the hotkey, and each hotkey has its own Reset Default button.

### 📥 Download & Getting Started

1. Download the latest pre-release from [GitHub Releases](https://github.com/keluocofe/SuzuEmojy/releases): `SuzuEmojy-WinUI-2.1.2-win-x64.zip` and `SuzuEmojy-WinUI-2.1.2-win-x64.zip.sha256`.
2. Extract it anywhere and run `SuzuEmojy.WinUI.exe`. A `data\` folder is created on first launch.
3. Requirements: Windows 10 1809+ x64 and **.NET 8 Desktop Runtime (x64)**. Windows App SDK is bundled.
4. To migrate an existing library, close all frontends and copy your old `data\` folder next to `SuzuEmojy.WinUI.exe`. The WinUI and WPF 2.1.2 frontends share the same library format — do not open both at the same time.

### 💻 Build from Source

```powershell
# Build the WinUI 3 frontend
powershell -ExecutionPolicy Bypass -File .\build_winui.ps1 -Configuration Release

# Create the release folder, ZIP and SHA-256 (under dist\winui-packages\)
powershell -ExecutionPolicy Bypass -File .\scripts\package_winui_release.ps1 -Configuration Release

# Build the shared WPF frontend
dotnet build .\win_frontend\SuzuEmojy.Windows.csproj -c Release -p:UseSystemWindowsRuntime=true
```

See the [WinUI 3 panel guide](winui_frontend/README.md), [release notes](docs/winui-release-notes.md), [migration notes](docs/winui-migration/README.md), [WPF frontend guide](docs/windows-native-frontend.md) and [packaging guide](docs/windows-packaging.md).

### 🤝 Feedback, Acknowledgments & License

- **Issues**: report WinUI 3 frontend issues in this fork's [GitHub Issues](https://github.com/keluocofe/SuzuEmojy/issues); WPF/upstream issues belong to [upstream Issues](https://github.com/IxinorTyan/SuzuEmojy/issues).
- **Acknowledgments**: this fork builds on [IxinorTyan/SuzuEmojy](https://github.com/IxinorTyan/SuzuEmojy), and keeps the upstream thanks to [QQFavoriteExtract](https://github.com/VanillaNahida/QQFavoriteExtract), [tg_sticker_downloader](https://github.com/Kiowx/tg_sticker_downloader), [wechat-emoticon-exporter](https://github.com/stilburn007/wechat-emoticon-exporter) and [sticker-manager](https://github.com/wjiajian/sticker-manager).
- **Fair use**: scanning and downloading features are only for backing up and organizing your own legitimately owned or authorized sticker data. Respect platform terms and original creators' copyright.
- **License**: [GNU General Public License v3.0 (GPL-3.0)](LICENSE).