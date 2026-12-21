# LazyScout for Windows · v0.5.2

把球赛直播、网页视频或本地小说变成**无框线铅笔素描**，直接融进 Excel / 代码 / 文档里——默认鼠标穿透、防投屏隐身（`WDA_EXCLUDEFROMCAPTURE`）、单文件便携、原生中英双语。

Turn any live sports game, web video, or local novel into a **borderless pencil-sketch, click-through overlay** that melts right into Excel, VS Code, or docs — click-through by default, invisible to screen sharing (`WDA_EXCLUDEFROMCAPTURE`), ships as a single portable executable with native English & Chinese UI.

> Windows 版是 v0.5.2 同步移植版本（.NET 8 + WinForms + WebView2），与 macOS 版共用同一套 `start.html` / `novel.html` 与注入脚本。
> The Windows edition is the v0.5.2 port (.NET 8 + WinForms + WebView2) and shares `start.html`, `novel.html`, and the injected scripts with the macOS edition.

---

## 中文

### 功能对照（与 macOS v0.5.2 对齐）

| 功能 | Windows 实现 | 说明 |
|---|---|---|
| 防投屏隐身 | `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` | 主浮窗、边缘小圆点、HUD 均默认对系统级截屏 / 录屏 / 屏幕共享隐身；需 Windows 10 2004+ 或 Windows 11，可在托盘菜单关闭 |
| 鼠标穿透浮窗 | 分层透明窗口 + `WS_EX_TRANSPARENT` | 摸鱼态默认穿透，照常在底层窗口打字；`Alt+T` 一键切到操作态 |
| 3×3 拉普拉斯素描滤镜 | SVG `feColorMatrix` → `3×3 Laplacian feConvolveMatrix` → `feColorMatrix` Alpha 镂空 | 纯色背景透明，只留铅笔轮廓；5px 羽化遮罩清掉边缘细框；另有灰度隐身 / 原色 |
| 背景卡片空间拟态（`Alt+C`） | 单次 `Graphics.CopyFromScreen` 抓取窗口正背后 1 帧 → `160×100` RGBA 空间拟态场 | 通过 SVG `<feImage>` + `<feComposite operator="in">` 逐区域着色；支持单点吸管取色回退（`GetPixel` + 光标位置）；抓完即止，无后台录屏 |
| 边缘小圆点 + 收藏小点 | 独立 `WS_EX_NOACTIVATE` + `WDA_EXCLUDEFROMCAPTURE` 小圆点窗 | 1 颗极淡圆点 → 展开 7 个动作点 + 底部 `★` 收藏点 → 第二列 `+` 与最多 8 个可见收藏点（最多 12 个收藏）；左键秒切、右键删除、托盘菜单切换左 / 右侧 |
| 四种场景（`Alt+1`–`Alt+4`） | 短视频 / 横屏视频 / 小说 / 新闻 | 每个场景独立记住窗口大小、位置、透明度与显示模式，持久化到 `%LocalAppData%\LazyScout\config.json` |
| 智能聚焦（`Alt+F`） | 注入脚本定位主视频 / 正文并自动贴合 16:9 / 9:16 / 21:9 比例 | 隐藏顶栏、侧栏与广告；进入操作态或登录态时自动暂停，回到摸鱼态恢复 |
| 音频同步修复 | 文档创建时注入静音守卫（含 iframe 与开放式 Shadow DOM） | 默认静音；开声音后若网页强行 `volume = 0` 会自动恢复可听音量；主文档与 iframe 双向同步 |
| 本地视频与 `.txt` 小说 | WebView2 `<video>` 播放本地视频；本地小说阅读器自动识别 UTF-8（含 BOM）/ GB18030 | 本地视频复用同一套素描 / 静音 / 聚焦脚本；`.txt` 自动识别 GB18030 / UTF-8；支持纯净文字 / 终端日志伪装皮肤 |
| 托盘与快捷操作 | `NotifyIcon` 中英双语托盘菜单 | 场景、智能聚焦、声音、自动贴合、防投屏隐身、边缘小点左 / 右侧切换、清除登录态与缓存（Cookies） |
| 老板键与暂停 | `Alt+H` 隐藏窗口并暂停播放 / 自动滚屏 | 全局热键（`RegisterHotKey`），不抢焦点 |

### 安装与运行

1. 下载 **`LazyScout-0.5.2-win-x64.zip`**（GitHub Releases；也可用下文命令自行构建）。
2. 解压后进入 `LazyScout-win-x64\`，直接运行 **`LazyScout.exe`**。默认是单文件自包含发布，无需安装 .NET 运行库；配置保存在 `%LocalAppData%\LazyScout\config.json`。
3. **WebView2 Runtime**：Windows 11 通常已自带；Windows 10 如未安装，请从微软官方页面安装 **Evergreen Runtime**：<https://developer.microsoft.com/microsoft-edge/webview2/>（Evergreen Bootstrapper 或 Standalone Installer 均可）。
4. **SmartScreen 提示**：本版本未做代码签名，首次运行可能弹出「Windows 已保护你的电脑」。点击 **「更多信息」→「仍要运行」** 即可（英文系统为 **More info → Run anyway**）。源码完全公开，可自行编译核对。
5. 校验下载包（可选）：`certutil -hashfile LazyScout-0.5.2-win-x64.zip SHA256`，与随包的 `.sha256` 对比（小写十六进制，标准 `sha256sum` 格式）。

### 从源码构建

前置：Windows 10 2004+ / Windows 11 x64、.NET 8 SDK、PowerShell 5.1 或 7+。

```powershell
git clone https://github.com/MarioBai-0214/lazyscout.git
cd lazyscout
.\windows\build_win.ps1 -Zip
```

脚本会运行 Core 单元测试（除非 `-SkipTests`）、发布 `win-x64` 单文件到 `windows\dist\LazyScout-win-x64\`、把 `start.html` / `novel.html` / `AppIcon.ico` / `LICENSE` / `README_WINDOWS.md` 复制到 `LazyScout.exe` 旁边，并在 `-Zip` 时生成：

- `windows\dist\LazyScout-0.5.2-win-x64.zip`
- `windows\dist\LazyScout-0.5.2-win-x64.zip.sha256`

| 参数 | 默认值 | 作用 |
|---|---|---|
| `-SelfContained` | `$true` | 自包含发布（目标机器无需预装 .NET 8 运行时）；传 `-SelfContained:$false` 生成体积更小的框架依赖版本（需安装 .NET 8 Desktop Runtime） |
| `-Zip` | `$false` | 额外生成 zip 与 `.sha256` 校验文件 |
| `-SkipTests` | `$false` | 跳过 `dotnet test`（例如 CI 已单独跑过测试） |

只构建不打包：

```powershell
.\windows\build_win.ps1 -SkipTests
```

CI：`.github/workflows/windows-build.yml` 在 `windows-latest` 上执行 restore → `dotnet test` → build → `build_win.ps1 -SelfContained -Zip -SkipTests` → 运行 `LazyScout.exe --selftest` 冒烟自检 → 上传 zip / sha256 产物；推送 `v*` 标签时自动附加到 GitHub Release。

### 快捷键

全部为全局 `Alt` 组合键（`RegisterHotKey`），播放器不在前台也能触发：

| 快捷键 | 功能 |
|---|---|
| `Alt+H` | **老板键**——隐藏窗口并暂停播放 / 自动滚屏 |
| `Alt+T` | **操作网页 ↔ 回归摸鱼**——切换鼠标穿透 / 可点击操作态 |
| `Alt+Shift+B` | **登录模式**——切换完整原色登录态（配合 `Alt+T` 使用） |
| `Alt+G` | **切换伪装**——在线稿 / 灰度 / 原色等显示模式间循环；小说模式切换纯净文字 / 终端日志皮肤 |
| `Alt+Space` | **暂停 / 继续**——穿透态下直接暂停或恢复播放 / 自动滚屏 |
| `Alt+Up / Down` | **切条 / 快进 10 秒 / 翻页 / 滚屏**——上一条 / 下一条、快退 / 快进、上一页 / 下一页、向上 / 向下滚屏 |
| `Alt+- / =` | **调透明度**——降低 / 提高浮窗不透明度（最低 15%，最高 100%） |
| `Alt+L` | 读取剪贴板链接，或打开本地视频 / `.txt` 小说 |
| `Alt+M` | 静音 / 开声音（默认静音） |
| `Alt+1` – `Alt+4` | 切换场景：短视频 / 横屏视频 / 小说 / 新闻 |
| `Alt+F` | **智能聚焦**——提取主视频 / 正文并自动贴合真实比例 |
| `Alt+C` | **背景卡片空间拟态**——抓取窗口正背后 1 帧背景卡片生成 `160×100` 拟态场（可改用单点吸管取色） |

> 因为占用全局 `Alt` 组合键，可能与部分编辑器 / 输入法 / 系统快捷键冲突；如冲突请在托盘菜单或系统设置中留意。

### 已知限制（诚实说明）

- **DRM 流媒体无法素描**：Netflix 等 DRM 保护视频由受保护路径 / 黑帧渲染，无法被 canvas 采样或套用 SVG 滤镜，只会得到黑屏或原样画面；请改用普通网页视频或本地视频。
- **防投屏隐身不是万能的**：`WDA_EXCLUDEFROMCAPTURE` 只让本窗口从系统级截屏 / 录屏 / 屏幕共享中消失；**挡不住手机摄像头对着屏幕拍**，早于 Windows 10 2004 的系统或个别特殊采集方式也可能仍能拍到。
- **全局 `Alt` 热键可能冲突**：`RegisterHotKey` 被其它应用占用时该热键会注册失败，可在托盘菜单 / 日志中查看失败项。
- **未签名二进制触发 SmartScreen**：首次运行需「更多信息 → 仍要运行」。
- **跨域 iframe 限制**：受 Chromium / WebView2 同源策略影响，个别把播放器嵌在跨域 `<iframe>` 里的站点可能无法聚焦或注入脚本。
- **本地视频格式**：依赖 WebView2（Chromium）内置解码能力，常见 mp4 / webm / mov / mkv 可播，HEVC 等编码可能需要系统扩展；本地小说仅支持纯文本 `.txt`。
- **还没有播放列表、独立进度条 UI、画中画和开机自启**；`Alt+H` 隐藏窗口时会自动暂停播放与滚屏。
- **这不是间谍软件**：零遥测、零账号、零后台服务，只处理你自己加载进窗口的内容。

---

## English

### Feature Parity (aligned with macOS v0.5.2)

| Feature | Windows implementation | Notes |
|---|---|---|
| Screen-share invisible | `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` | Overlay, edge dock, and HUD all stay out of system capture, recording, and screen sharing by default; requires Windows 10 2004+ or Windows 11; toggle in the tray menu |
| Click-through overlay | Layered transparent window + `WS_EX_TRANSPARENT` | Stealth mode is click-through by default so you keep typing underneath; `Alt+T` switches to Interactive mode |
| 3×3 Laplacian sketch filter | SVG `feColorMatrix` → `3×3 Laplacian feConvolveMatrix` → `feColorMatrix` alpha cutout | Solid backgrounds go transparent, leaving only pencil outlines; 5px feather mask removes edge frames; plus grayscale stealth / original color |
| Background Card Spatial Mimicry (`Alt+C`) | One-shot `Graphics.CopyFromScreen` of the area directly behind the window → `160×100` RGBA spatial field | Applies the field region-by-region via SVG `<feImage>` + `<feComposite operator="in">`; single-point eyedropper fallback (`GetPixel` at cursor) included; capture stops immediately — no background recording |
| Edge Dot Dock + Mark Dots | Separate `WS_EX_NOACTIVATE` + `WDA_EXCLUDEFROMCAPTURE` dot window | 1 faint dot → 7 action dots + bottom `★` mark dot → side column `+` plus up to 8 visible mark dots (12 saved marks max); click to switch, right-click to delete, left/right edge toggle in tray menu |
| 4 scene modes (`Alt+1`–`Alt+4`) | Short video / landscape video / novel / news | Each scene remembers its own window size, position, opacity, and display mode in `%LocalAppData%\LazyScout\config.json` |
| Smart Focus (`Alt+F`) | Injected script finds the main video / article and snaps to the true 16:9 / 9:16 / 21:9 ratio | Hides nav, sidebars, and ads; auto-suspended in Interactive / Login mode and restored in Stealth |
| Audio sync fix | Mute guard injected at document start across main document and iframes (including open Shadow DOM) | Muted by default; when sound is on and a page forces `volume = 0`, audible volume is restored in both directions |
| Local video & `.txt` novel | Local video via WebView2 `<video>`; local novel reader auto-detects UTF-8 (with BOM) / GB18030 | Local video reuses the same sketch / mute / focus scripts; `.txt` supports GB18030 / UTF-8 and clean-text / terminal-log skins |
| Tray & quick actions | `NotifyIcon` with complete bilingual tray menu | Scenes, Smart Focus, sound, auto-fit, anti-capture stealth, edge dock side, and Clear Login State & Cache (Cookies) |
| Boss key & pause | `Alt+H` hides the window and pauses playback / auto-scroll | Global hotkeys via `RegisterHotKey` without stealing focus |

### Install & Run

1. Download **`LazyScout-0.5.2-win-x64.zip`** from GitHub Releases (or build it yourself below).
2. Extract and run **`LazyScout.exe`** inside `LazyScout-win-x64\`. It is a self-contained single-file build, so no .NET runtime install is required; config lives in `%LocalAppData%\LazyScout\config.json`.
3. **WebView2 Runtime**: Windows 11 usually ships it; on Windows 10, install the official **Evergreen Runtime** from Microsoft if missing: <https://developer.microsoft.com/microsoft-edge/webview2/> (Evergreen Bootstrapper or Standalone Installer).
4. **SmartScreen warning**: this build is unsigned, so the first launch may show "Windows protected your PC". Click **More info → Run anyway** (「更多信息」→「仍要运行」). The source is fully public if you prefer to build it yourself.
5. Verify the download (optional): `certutil -hashfile LazyScout-0.5.2-win-x64.zip SHA256` and compare with the bundled `.sha256` file (lowercase hex, standard `sha256sum` format).

### Build from Source

Prerequisites: Windows 10 2004+ / Windows 11 x64, .NET 8 SDK, PowerShell 5.1 or 7+.

```powershell
git clone https://github.com/MarioBai-0214/lazyscout.git
cd lazyscout
.\windows\build_win.ps1 -Zip
```

The script runs the Core unit tests (unless `-SkipTests`), publishes a `win-x64` single-file build into `windows\dist\LazyScout-win-x64\`, copies `start.html`, `novel.html`, `AppIcon.ico`, `LICENSE`, and `README_WINDOWS.md` next to `LazyScout.exe`, and with `-Zip` produces:

- `windows\dist\LazyScout-0.5.2-win-x64.zip`
- `windows\dist\LazyScout-0.5.2-win-x64.zip.sha256`

| Parameter | Default | Purpose |
|---|---|---|
| `-SelfContained` | `$true` | Self-contained publish (no .NET 8 runtime needed on target); pass `-SelfContained:$false` for a smaller framework-dependent build (requires .NET 8 Desktop Runtime) |
| `-Zip` | `$false` | Also create the zip archive and its `.sha256` checksum |
| `-SkipTests` | `$false` | Skip `dotnet test` (e.g. when CI already ran the tests) |

Build only, no packaging:

```powershell
.\windows\build_win.ps1 -SkipTests
```

CI: `.github/workflows/windows-build.yml` runs on `windows-latest`: restore → `dotnet test` → build → `build_win.ps1 -SelfContained -Zip -SkipTests` → smoke-run `LazyScout.exe --selftest` → upload the zip / sha256 artifacts; pushes of `v*` tags also attach them to the GitHub Release.

### Shortcuts

All shortcuts are global `Alt` combos (`RegisterHotKey`) and work even when LazyScout isn't focused:

| Shortcut | Action |
|---|---|
| `Alt+H` | **Boss key** — hide the window and pause playback / auto-scroll |
| `Alt+T` | **Interactive ↔ Stealth** — toggle click-through / clickable operation mode |
| `Alt+Shift+B` | **Login mode** — full-color interactive login state (works alongside `Alt+T`) |
| `Alt+G` | **Cycle disguise** — cycle Sketch / Grayscale / Original and related display modes; in novel mode, swaps clean text / terminal-log skin |
| `Alt+Space` | **Pause / resume** — pause or resume playback / auto-scroll while click-through |
| `Alt+Up / Down` | **Next / prev / seek 10s / turn page / scroll** — previous / next clip, rewind / fast-forward, page up / down, scroll |
| `Alt+- / =` | **Opacity** — lower / raise overlay opacity (15% minimum, 100% maximum) |
| `Alt+L` | Load a link from the clipboard, or open a local video / `.txt` novel |
| `Alt+M` | Mute / unmute (muted by default) |
| `Alt+1` – `Alt+4` | Switch scene: short video / landscape video / novel / news |
| `Alt+F` | **Smart Focus** — extract the main video / article and snap to the true aspect ratio |
| `Alt+C` | **Background Card Spatial Mimicry** — capture one frame of the background card behind the window into a `160×100` spatial field (single-point eyedropper fallback available) |

> These are global `Alt` combos, so they may collide with some editors, IMEs, or system shortcuts. Keep that in mind if one conflicts with your workflow.

### Honest Limitations

- **DRM streams can't be sketched**: DRM-protected players such as Netflix render through protected paths / black frames, so canvas sampling and SVG filters can't see the picture. Use ordinary web video or local video instead.
- **Anti-capture stealth has limits**: `WDA_EXCLUDEFROMCAPTURE` hides the window from system screenshots, recording, and screen sharing, but it **cannot stop a phone camera pointed at your monitor**, and older builds before Windows 10 2004 or unusual capture methods may still see it.
- **Global `Alt` hotkeys may conflict**: if another app already owns a combo, `RegisterHotKey` fails for that binding and the hotkey won't fire (failed bindings are surfaced in the tray menu / logs).
- **Unsigned binary triggers SmartScreen**: choose **More info → Run anyway** on first launch.
- **Cross-origin iframe limits**: Chromium / WebView2 same-origin policy may prevent Smart Focus or script injection on some sites that embed their player in a cross-origin `<iframe>`.
- **Local video formats**: playback relies on WebView2's (Chromium) built-in codecs — common mp4 / webm / mov / mkv work, HEVC and other codecs may require a system extension; local novels are plain `.txt` only.
- **No playlist, standalone scrubber UI, PiP, or launch-at-login yet.** Hiding the window (`Alt+H`) auto-pauses playback and auto-scroll.
- **Is it spyware?** No. Zero telemetry, zero accounts, zero background services; it only touches what you load into the window.

## License

[MIT License](../LICENSE) · Copyright (c) 2026 LazyScout Contributors
