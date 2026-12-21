<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="assets/icon-dark.png">
    <source media="(prefers-color-scheme: light)" srcset="assets/icon.png">
    <img src="assets/icon.png" width="112" alt="LazyScout">
  </picture>
</p>

<div align="center"><h1>LazyScout · 摸鱼播放器</h1></div>

<p align="center">
  <a href="./README.md">English</a> | 简体中文
</p>

<p align="center">
  <img src="https://img.shields.io/badge/macOS-14%2B-000000?logo=apple&logoColor=white" alt="macOS 14+">
  <img src="https://img.shields.io/badge/Windows-10%2F11%20(Beta)-0078D6?logo=windows&logoColor=white" alt="Windows 10/11 (Beta)">
  <img src="https://img.shields.io/badge/Swift%20%2B%20.NET%208-Native-F05138" alt="Swift + .NET 8 Native">
  <img src="https://img.shields.io/badge/Zero-Dependencies-2EA44F" alt="Zero Dependencies">
  <a href="./LICENSE"><img src="https://img.shields.io/badge/License-MIT-3DA639" alt="MIT License"></a>
  <a href="../../releases/tag/v0.5.2"><img src="https://img.shields.io/badge/version-v0.5.2-4C6EF5" alt="v0.5.2"></a>
</p>

<p align="center">
  <em>把球赛直播、视频、网页或本地小说变成<strong>无框线铅笔素描</strong>，直接融进 Excel / 代码 / 文档里——默认鼠标穿透、防投屏隐身、日常 0 系统权限（仅主动开启卡片拟态时按需授权一次）、纯原生 Swift。</em>
</p>

<p align="center">
  <a href="../../releases/tag/v0.5.2"><strong>下载 macOS 版</strong></a> ·
  <a href="../../releases/tag/v0.5.2"><strong>下载 Windows 版（Beta）</strong></a> ·
  <a href="./windows/README_WINDOWS.md">Windows 说明</a> ·
  <a href="#v051-新变化">v0.5.1 新变化</a> ·
  <a href="#为什么是-lazyscout">为什么是 LazyScout</a> ·
  <a href="#场景模式">场景模式</a> ·
  <a href="#快捷键">快捷键</a> ·
  <a href="#源码构建">源码构建</a>
</p>

<p align="center">
  <img src="assets/demo.gif" width="720" alt="LazyScout 在表格上实时播放 NBA 铅笔素描浮窗">
</p>

<p align="center">
  <em>真实录屏：NBA 直播实时转成无框线铅笔素描浮在表格上，鼠标直接穿透打字。</em>
</p>

## v0.5.1 新变化

v0.5.1 带来**背景卡片空间拟态（Background Card Spatial Mimicry · `⌥C`）**：不再只取一个像素，而是一次性抓取窗口正背后整张同尺寸「背景卡片」，炼成随区域深浅变化的拟态场，让线稿按位置自适应融进背景；日常使用依然保持 **0 系统权限**。

- **背景卡片空间拟态（Background Card Spatial Mimicry · `⌥C`）**：主动点击一次「卡片拟态」，通过 macOS **`ScreenCaptureKit`** 自动抓取窗口正背后 **1 帧**同尺寸背景卡片（明确排除播放器自身窗口），抓完即止——**0 后台持续录屏**、不做任何持续轮询。首次使用会弹出一个幽默透明的说明弹窗，讲清楚会抓什么、为什么抓，并提供「不再提醒」。
  - **整张卡片 → 空间拟态场（`160×100` RGBA）**：整张背景卡片被压缩提炼成 `160×100` RGBA 拟态场。同一帧画面跨越左黑右白分屏时，线条会自动分区域深浅变色；在背景文字 / 表格密集处，线稿透明度会自动降低，主动避让文字。
  - **网页与本地视频全 GPU 实现**：网页视频走纯 GPU 的 SVG `<feImage>` + `<feComposite operator="in">` 遮罩（跨域直播 60fps 零卡顿），本地视频走 Core Image `CISourceInCompositing`。
  - **明确的权限边界**：**日常默认依然是 0 系统权限**；只有你主动点「卡片拟态」时，才会请求一次屏幕录制权限。不愿给权限也可以在菜单或弹窗选择**「单点吸管拟态（`NSColorSampler`，0 权限）」**——点一下背景即可取色，无需任何权限。
- **跨帧 `<iframe>` 视频智能聚焦（Cross-Frame `<iframe>` Video Smart Focus）**：支持腾讯体育等把 `<video>` 嵌在 `<iframe>` 里的直播页面自动跨帧聚焦，线稿模式与灰度模式 1:1 严丝合缝，不重复套滤镜、不错位。
- **保留 v0.5.0 与 v0.4.x 极简亮点**：`NSColorSampler` 零权限单点吸管拟态、跨帧 `<iframe>` 智能聚焦、1 颗可收起边缘小圆点 + 第二列收藏小点（`★` + `+`）、`⌥T` 二态合并（保留 `⌥⇧B` 兼容别名）与双向音频稳态修复全部保留。

## 为什么是 LazyScout

做一个半透明视频窗不难；做一个**融进表格里、你还能照常敲字**的窗口才难。LazyScout 不是给普通画中画换层皮，而是围绕三件事重做：**边缘转 Alpha 的铅笔素描**、**无损 Smart Focus**、**不离开穿透态也能操控播放**。名字里的 Scout，是侦察兵贴着地形伪装、干净撤离，也是体育圈「工位球探」的双关——没有间谍软件那味儿。

|  | 普通半透明画中画 | LazyScout |
|---|---|---|
| **画面隐蔽度** | 彩色灰雾色块，一眼穿帮 | **实时 3×3 拉普拉斯边缘检测（Laplacian edge detection）+ Alpha 通道镂空 + 5px 羽化**——纯色背景彻底透明，只留铅笔轮廓 |
| **页面杂项** | 整页导航、侧栏、评论、推荐位全挤进小窗 | **`⌥F` Smart Focus** 无损提取主视频 / 正文，自动贴合 **16:9 / 9:16 / 21:9** 真实比例 |
| **刷片交互** | 每次切下一条都要关穿透、抢焦点、点完再开回来 | 摸鱼态直接 **`⌥Space`** 暂停、**`⌥↑ / ↓`** 切条 / 快进 10 秒 / 翻页 / 滚屏；真要点击时按 **`⌥T`** 进操作态 |
| **上手成本** | 先背一整墙快捷键 | **1 颗边缘小圆点 + 4 个核心键**，零快捷键也能直接用，其余快捷键收进折叠区 |
| **开会防社死** | 共享屏幕直接泄露 | 默认静音 + **`sharingType = .none`** 让播放器和边缘小圆点一起防 Zoom / Teams / 腾讯会议投屏 + **`⌥H`** 老板键一键隐藏并暂停 |
| **资源与权限** | Electron 几百 MB；还要录屏或辅助功能权限 | **纯原生 Swift、零依赖、日常 0 系统权限**——只有主动点「卡片拟态」才请求一次屏幕录制权限，并随时可改用 0 权限的 `NSColorSampler` 单点吸管拟态；原生中英双语 |

## 30 秒装上用起来

### 下载（推荐）

1. 到 [v0.5.2 Release](../../releases/tag/v0.5.2) 下载 **`LazyScout-0.5.2.zip`**。
2. 解压后把 **`LazyScout.app`** 拖进 `/Applications`。（中文 macOS 自动本地化显示为「摸鱼播放器」，英文 macOS 显示 `LazyScout`。）
3. 首次打开前执行一行，解除 Gatekeeper 隔离：

   ```bash
   xattr -cr /Applications/LazyScout.app
   ```

就这一步。启动后把边缘小圆点拖到顺手的位置，复制链接按 `⌥L` 直接加载，接着干活。开源版使用 ad-hoc 签名、没交苹果开发者年费，所以需要手动放行一次；源码完全公开，想自己编译也随时可以。

### Windows 10/11（Beta）

1. 到 [v0.5.2 Release](../../releases/tag/v0.5.2) 下载 **`LazyScout-0.5.2-win-x64.zip`**。
2. 解压后直接双击 **`LazyScout.exe`**（自包含 .NET 8 WinForms + WebView2 构建，无需另装 .NET 运行时）。
3. 首次打开若 SmartScreen 弹窗，点 **更多信息 → 仍要运行**。完整说明、快捷键对照与本地构建脚本（`.\windows\build_win.ps1 -Zip`）见 [windows/README_WINDOWS.md](./windows/README_WINDOWS.md)。

> 说明：Windows 版已在 `windows-latest` CI 完成 **0 错误编译、58/58 单测与 `--selftest` 冒烟验证**，欢迎在 Issue 反馈真实 Windows 桌面下的穿透、直播线稿对齐和 `Alt+` 热键体验。

### 源码构建

只需要 Xcode Command Line Tools（`xcode-select --install`），不用完整版 Xcode，没有任何第三方依赖，10 秒出包：

```bash
git clone https://github.com/MarioBai-0214/lazyscout.git
cd lazyscout
./build_app.sh              # 当前架构
./build_app.sh --universal  # Apple Silicon + Intel 通用二进制
```

产物在 `build/LazyScout.app`（构建脚本会自动编译、生成图标、拷贝资源、ad-hoc 签名并跑一遍自检）。

## 场景模式

**四种场景（`⌥1`–`⌥4`）**——每个场景独立记住自己的窗口大小、位置、透明度和显示模式，切回来就是上次离开时的样子。

| 模式 | 快捷键 | 能做什么 |
|---|---|---|
| **短视频** | `⌥1` | 竖屏 `380×644`，默认线稿 + 25% 透明；摸鱼态下 `⌥↑ / ↓` 切上一条 / 下一条 |
| **横屏视频** | `⌥2` | 16:9 `520×293`，默认灰度隐身 + 35% 透明；`⌥↑ / ↓` 快退 / 快进 10 秒，网页与本地视频通用 |
| **小说** | `⌥3` | 网页正文或本地 `.txt`：自动识别 UTF-8 / GB18030 / GBK、自动记住阅读进度，`⌥G` 切换纯净文字 / 终端日志伪装皮肤；`⌥↑ / ↓` 翻页，`⌥Space` 自动滚屏 |
| **新闻** | `⌥4` | `460×520` 阅读窗；文字保持锐利，配图自动灰度淡化，可选 1 / 3 / 5 分钟定时静默刷新；`⌥↑ / ↓` 平滑滚屏 |

## 快捷键

全部是 `⌥` 全局组合键（Carbon 热键），播放器不在前台也能触发，且不需要辅助功能权限。绝大多数时候，只需要记住这 4 个：

### 30 秒上手的 4 个核心键

| 快捷键 | 功能 |
|---|---|
| `⌥ H` | **老板键**——隐藏窗口并暂停播放 / 自动滚屏 |
| `⌥ T` | **操作网页 ↔ 回归摸鱼**——进入操作态点击页面、登录或搜索；再按一次回到穿透摸鱼态 |
| `⌥ G` | **切换伪装**——线稿 / 灰度 / 原色（小说模式切换纯净文字 / 终端日志皮肤） |
| `⌥ Space` · `⌥ ↑ / ↓` | **暂停 / 切条 / 翻页**——穿透态下暂停继续、切下一条、快进 10 秒、翻页或滚屏 |

<details>
<summary><b>进阶快捷键</b></summary>

| 快捷键 | 功能 |
|---|---|
| `⌥ 1–4` | 切场景：短视频 / 横屏视频 / 小说 / 新闻 |
| `⌥ L` | 读取剪贴板链接，或打开本地视频 / `.txt` 小说 |
| `⌥ F` | 智能聚焦：提取主视频 / 正文并自动贴合真实比例（操作态自动暂停，回到摸鱼态恢复） |
| `⌥ C` | **背景卡片空间拟态（Background Card Spatial Mimicry）**——点一次抓取窗口正背后 1 帧同尺寸背景卡片（`ScreenCaptureKit`，排除播放器自身），炼成 `160×100` RGBA 空间拟态场；不愿给录屏权限可在菜单或首次弹窗改用**单点吸管拟态（`NSColorSampler`，0 权限）** |
| `⌥ M` | 静音 / 开声音（默认静音） |
| `⌥ - / =` | 调透明度（5%–100%） |
| `⌥ ⇧ B` | `⌥ T` 的兼容别名——老登录键仍然可以一键切换操作态 / 摸鱼态 |

</details>

> 侧边小圆点栏切左侧 / 右侧在状态栏菜单里设置，不占用全局热键；场景、智能聚焦、声音、自动贴合、防投屏隐身与「清除登录态与缓存（Cookies）」也都在状态栏菜单。

> 因为是全局 `⌥` 组合键，会占用其它 App 里对应的特殊字符输入（例如 `⌥G` 的 `©`）；如与你常用软件冲突请留意。

<details>
<summary><b>How It Works · 技术原理</b></summary>

- **三级 SVG 滤镜**：页面内容（以及单独画到 `<body>` 外 2D canvas 上的视频帧）依次经过 `feColorMatrix` 亮度灰度 → 3×3 **拉普拉斯边缘检测（Laplacian edge detection）** `feConvolveMatrix`（`-1 -1 -1 / -1 8 -1 / -1 -1 -1`）提边缘 → 第二个 `feColorMatrix` 把边缘强度映射进 Alpha 通道。背景直接变全透明，只留下线条颜色；四周再套 5px 渐变羽化遮罩，消掉卷积在画布边缘产生的 1px 细框线。不使用 Sobel 算子，边缘提取就是这套 3×3 拉普拉斯卷积。
- **不锁帧的视频重绘**：真正的 `<video>` 设为 `opacity: 0.002`——肉眼不可见，但 WebKit 仍认为它「可见」，不会节流解码；素描画布通过 `requestAnimationFrame` + `requestVideoFrameCallback` 跟随播放逐帧重绘，不靠 600ms 轮询，也不卡成 PPT。
- **本地视频 30fps**：`AVPlayerItemVideoOutput` 逐帧取画面，交给 Metal 加速的 `CIContext` 跑 Core Image `CILineOverlay`（灰度则用 `CIColorControls`），再由 `CIColorMatrix` 按当前线色 / 拟态伪装色着色，30fps 绘制到覆盖层。
- **无损 Smart Focus（`⌥F`）**：先按站点规则（抖音、B 站、YouTube、小红书、微博等）定位主播放器，再用通用评分（面积、可见性、播放状态、中心度）兜底选出主 `<video>`；同时探测同源与跨域 iframe 帧（如腾讯体育内嵌的 live-player 页面），把嵌在 `<iframe>` 里的 `<video>` 也跨帧聚焦，线稿与灰度模式保持 1:1 对齐。采用**祖先链白名单 + 兄弟隐藏**，不删除、不搬动节点，所以播放、弹幕和登录态都完好。随后读取 `videoWidth × videoHeight`，把窗口自动贴合到精确的 16:9 / 9:16 / 21:9 / 4:3。小说 / 新闻页面用语义选择器 + 文本密度打分提取正文，隐藏顶栏、侧栏与广告。进入操作态（`⌥T`）时自动撤掉聚焦还原完整网页，回到摸鱼态后自动恢复。
- **侧边可收起微圆点栏 + 第二列收藏圆点**：默认界面只有 1 颗可拖动的极淡小圆点，放在独立、不抢焦点也不激活 App 的 `NSPanel` 中（`canBecomeKey = false`），同样设置 `sharingType = .none`，和主播放器一起防录屏、防投屏。单击展开主列共 7 颗小圆点（含卡片拟态小点与最底部 `★`）；最底部 `★` 小点向侧面展开第二列收藏圆点，顶部 `+` 收藏当前网站 / 本地视频 / 小说并记住场景，点击圆点秒切，右键删除；点最顶部主点一次性全收起。左 / 右侧在状态栏菜单切换。
- **背景卡片空间拟态（`⌥C`）**：只有主动触发「卡片拟态」时，才通过 macOS `ScreenCaptureKit` 抓取窗口正背后同尺寸区域 **1 帧**背景卡片（明确排除 LazyScout 自身窗口），抓完立即停止，**0 后台持续录屏、0 持续轮询**。这一帧被压缩成 `160×100` RGBA 空间拟态场：同一帧左黑右白分屏会自动分区域深浅变色，背景文字 / 表格密集处自动降低线稿透明度避让文字。网页视频以纯 GPU SVG `<feImage>` + `<feComposite operator="in">` 消费该拟态场（跨域直播 60fps 零卡顿）；本地视频在 Core Image 中用 `CISourceInCompositing` 混合。
- **零权限单点吸管兜底（`NSColorSampler`）**：首次使用卡片拟态时，会弹出幽默透明的说明弹窗，并提供「不再提醒」。如果不想授予屏幕录制权限，可在菜单或弹窗中选择**单点吸管拟态**：调用 macOS 原生 `NSColorSampler` 放大镜吸管，**0 权限、0 后台轮询耗电**；采样结果按感知亮度与原色相转成同色系柔和 RGB 伪装色，同步应用到 SVG 线稿滤镜、本地视频 `CIColorMatrix` 着色、灰度模式与小说文字。
- **二态交互**：无边框透明 `NSWindow`（`isOpaque = false`、`.floating`、`canJoinAllSpaces + fullScreenAuxiliary`）跨桌面并盖住全屏 App；`sharingType = .none` 让主窗口从系统级录屏、截图和屏幕共享（Zoom / Teams / 腾讯会议）中隐身。`ignoresMouseEvents` 提供摸鱼态鼠标穿透；`⌥T` 在「摸鱼态」（穿透 + 伪装 + 智能聚焦）与「操作态」（可点击 + 原色 + 完整页面，暂停聚焦）之间一键切换。
- **双向音频稳态**：音频状态脚本以 `atDocumentStart` 注入主文档与所有 iframe，穿透 Shadow DOM 找到嵌套的 `video` / `audio` 节点，并用统一静音守卫持续保持静音状态、防止漏音；有声态下若网页强行把 `volume = 0`，会自动解除并恢复可听音量，双向修复“有时候有声音有时候没有”。本地播放使用 `AVPlayer.isMuted` 共享同一份静音状态。
- **零权限原生内核**：Carbon `RegisterEventHotKey` 注册全局热键（无需辅助功能权限），`WKWebView` 渲染网页，纯 Swift 本地 `.txt` 阅读器自动识别 UTF-8 / GB18030 / GBK，`UserDefaults` 持久化各场景状态。`swiftc` 直接编译，零第三方依赖。

</details>

<details>
<summary><b>Known Limitations &amp; FAQ · 已知限制与常见问题</b></summary>

- **仅支持 macOS 14+。** 只提供 macOS 版；`./build_app.sh` 默认构建当前架构，需要 Apple Silicon + Intel 通用二进制请加 `--universal`。
- **控制入口在哪？** 默认只有窗口边缘 1 颗极淡小圆点：拖动移窗，单击展开主列 7 颗小圆点（含卡片拟态）；最底部 ★ 小点向侧面展开第二列收藏圆点（顶部 + 一键收藏当前网站 / 本地视频 / 小说并记住场景，点击圆点秒切，右键删除），点最顶部主点一次性全收起。左 / 右侧切换、场景、智能聚焦、声音、防投屏开关与「清除登录态与缓存（Cookies）」都在状态栏菜单。
- **怎么让浮窗融进背景？** 按 `⌥C`（或点侧边 / 菜单里的「卡片拟态」），一次性抓取窗口正背后 1 帧同尺寸背景卡片，炼成 `160×100` RGBA 空间拟态场。首次使用会有透明弹窗说明抓取范围并提供「不再提醒」；只有这次主动操作才会请求一次屏幕录制权限，日常使用仍是 0 权限、无后台录屏。不愿给权限可在菜单或弹窗改用**单点吸管拟态（`NSColorSampler`，0 权限）**。
- **权限与隐私边界是什么？** 日常默认 **0 系统权限**：全局热键用 Carbon `RegisterEventHotKey`（无需辅助功能权限），网页跑在 `WKWebView`，`sharingType = .none` 让窗口默认防录屏防投屏。只有你主动点「卡片拟态」时才请求一次屏幕录制权限，仅抓取窗口背后 1 帧、绝不做后台持续录屏；0 权限的 `NSColorSampler` 单点吸管拟态始终作为可选替代。
- **`⌥⇧B` 登录模式去哪了？** 已合并进 `⌥T` 二态切换：操作态可点击、原色并还原完整网页，摸鱼态回到穿透线稿。`⌥⇧B` 仍保留为 `⌥T` 的兼容别名。
- **原生微信能用吗？** 暂不支持——微信没有网页版，嵌不进来。**WhatsApp、Telegram、Discord、Slack 网页版**完全支持：`⌥L` 加载后，需要回复时按 `⌥T` 进操作态直接打字。
- **菜单栏图标不见了？** 菜单栏空间不足时，macOS 会把图标收进 `<<` 溢出区；再次双击 App 即可把隐藏的窗口叫回来。
- **提示「应用已损坏」或被 Gatekeeper 拦截？** 应用是 ad-hoc 签名、未交苹果开发者年费做公证，执行一次 `xattr -cr /Applications/LazyScout.app` 即可；也可以到「系统设置 → 隐私与安全性」点「仍要打开」。源码完全公开，随时可自行构建。
- **穿透状态下点不了页面？** 这是有意设计。按 `⌥T` 进操作态（可点击 + 原色 + 完整页面）即可点击、滚动和操作，再按一次回到摸鱼态；摸鱼态仍保留 `⌥Space` 与 `⌥↑ / ↓` 快捷控制。
- **没有声音？** 默认静音，按 `⌥M` 或用侧边小点栏的「声音」按钮开声音；若网页强行把 `volume = 0`，音频同步层会在有声态自动解除并恢复可听音量，Shadow DOM 内的播放器也覆盖。
- **开会共享屏幕真的看不到？** 系统级录屏、截图和屏幕共享看不到：`sharingType = .none` 同时作用于主窗口和边缘小圆点。手机拍屏或外接相机当然拦不住。
- **个别站点线稿显示异常？** 滤镜依赖内联 SVG 与样式注入，极少数严格站点可能退化；按 `⌥G` 切回原色，或按 `⌥F` 关掉智能聚焦。
- **耗电和性能？** 线稿与灰度实时计算，开销取决于内容和硬件；网页视频按屏幕刷新率重绘，本地视频 30fps。不需要时切回原色或按 `⌥H` 隐藏。
- **格式支持：** 本地视频仅 mp4 / mov / m4v，本地小说仅纯文本 `.txt`，新闻定时刷新仅 1 / 3 / 5 分钟。
- **还没有播放列表、独立进度条 UI、画中画和开机自启**；按 `⌥H` 隐藏窗口时会自动暂停播放与滚屏。
- **全局 `⌥` 热键会占用其它 App 的对应特殊字符输入**（例如 `⌥G` 的 `©`），有冲突请留意。
- **这是间谍软件吗？** 不是。「Scout」取的是侦察兵贴地形伪装、干净撤离，也是体育圈「工位球探」的梗——零遥测、零账号、零后台服务，只处理你自己加载进窗口的内容。

</details>

## Roadmap

- [ ] Homebrew Cask 一键安装（`brew install --cask lazyscout`）
- [ ] 自定义快捷键
- [ ] 更多站点 Smart Focus 规则
- [ ] Windows 版调研

如果 LazyScout 让你的工作日好过了一点，**点个 Star** 或转给同事——欢迎 PR！→ [github.com/MarioBai-0214/lazyscout](https://github.com/MarioBai-0214/lazyscout)

## 许可证

[MIT License](./LICENSE) · Copyright (c) 2026 LazyScout Contributors
