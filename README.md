<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="assets/icon-dark.png">
    <source media="(prefers-color-scheme: light)" srcset="assets/icon.png">
    <img src="assets/icon.png" width="112" alt="LazyScout">
  </picture>
</p>

<div align="center"><h1>LazyScout</h1></div>

<p align="center">
  English | <a href="./README_CN.md">简体中文</a>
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
  <em>Turn any live sports game, video, or book into a <strong>borderless pencil-sketch, click-through overlay</strong> that melts right into Excel, VS Code, or docs — invisible to screen sharing, zero system permissions by default (optional card mimicry asks only when you choose it).</em>
</p>

<p align="center">
  <a href="../../releases/tag/v0.5.2"><strong>Download macOS</strong></a> ·
  <a href="../../releases/tag/v0.5.2"><strong>Download Windows (Beta)</strong></a> ·
  <a href="./windows/README_WINDOWS.md">Windows Guide</a> ·
  <a href="#whats-new-in-v051">What's New</a> ·
  <a href="#why-lazyscout">Why LazyScout</a> ·
  <a href="#scene-modes">Scene Modes</a> ·
  <a href="#shortcuts">Shortcuts</a> ·
  <a href="#build-from-source">Build from Source</a>
</p>

<p align="center">
  <img src="assets/demo.gif" width="720" alt="LazyScout live NBA pencil-sketch overlay on spreadsheet">
</p>

<p align="center">
  <em>Real capture: typing straight into spreadsheet cells through a live NBA broadcast rendered as real-time pencil sketch.</em>
</p>

## What's New in v0.5.1

v0.5.1 introduces **Background Card Spatial Mimicry (`⌥C`)**: instead of sampling a single pixel, LazyScout captures the entire window-sized "background card" directly behind the player once and turns it into a spatial camouflage field where line art adapts region by region. Daily use still requires **zero system permissions**.

- **Background Card Spatial Mimicry (`⌥C`)** — Click "Card Mimic" once and LazyScout grabs **1 frame** of the same-size background card directly behind the window through macOS **`ScreenCaptureKit`**, explicitly excluding the player's own windows. There is **zero continuous background screen recording** — capture happens only at that single instant. The first time, a small transparent, tongue-in-cheek explanation popup tells you exactly what is captured and why, with a **"Don't remind me again"** option.
  - **Whole card → spatial mimicry field (`160×100` RGBA)**: the entire background card is distilled into a `160×100` RGBA field. One frame that spans a left-black / right-white split screen automatically shifts line shade per region, and in areas where background text or tables are dense, line-art opacity drops automatically so the sketch steps aside for your words.
  - **GPU-native for web and local video**: web video applies the field with pure-GPU SVG `<feImage>` + `<feComposite operator="in">` (steady 60fps even on cross-origin live streams), while local video uses Core Image `CISourceInCompositing`.
  - **Honest permission boundary**: **daily use still requires zero system permissions.** Only when you actively click "Card Mimic" does LazyScout request Screen Recording permission once. If you'd rather not grant it, choose **Single-Point Eyedropper Mimicry (`NSColorSampler`, zero permissions)** in the menu or the popup — one click on the background, no permission needed.
- **Cross-Frame `<iframe>` Video Smart Focus** — Live pages such as Tencent Sports embed the `<video>` inside an `<iframe>`. Smart Focus detects and focuses that video across frames, keeping Sketch and Grayscale modes aligned 1:1 with no double filtering or shifted canvas.
- **v0.5.0 & v0.4.x Minimal Highlights Kept** — Zero-permission single-point eyedropper mimicry (`NSColorSampler`), cross-frame `<iframe>` Smart Focus, one collapsible edge dot with a second-column saved-marks dock (`★` + `+`), the two-state `⌥T` Interactive ↔ Stealth toggle (with `⌥⇧B` as a compatibility alias), and the two-way audio stability fix all remain in v0.5.1.

## Why LazyScout

A transparent video window is easy. A window that **disappears into your spreadsheet** while you keep typing is hard. LazyScout isn't a see-through player with a nicer skin — it's built around three ideas: **edge-to-alpha sketch rendering**, **lossless Smart Focus**, and **full playback control without ever leaving click-through**.

|  | Ordinary Transparent PiP | LazyScout |
|---|---|---|
| **On-screen stealth** | A colored gray-fog rectangle that gives itself away at a glance | **Real-time 3×3 Laplacian edge detection + alpha cutout + 5px feathering** — solid backgrounds go fully transparent, leaving only pencil outlines |
| **Page clutter** | Whole page: nav, sidebars, comments, and recommendations all fight for space | **`⌥F` Smart Focus** extracts the main video or article losslessly, then snaps to the true **16:9 / 9:16 / 21:9** aspect ratio |
| **Binge control** | Press "next" → leave click-through → grab focus → click → turn click-through back on | In Stealth mode: **`⌥Space`** pause / resume, **`⌥↑ / ↓`** next clip / seek 10s / turn page / scroll. Press **`⌥T`** only when you actually need to click |
| **First-day onboarding** | A wall of shortcuts to memorize | **One edge dot + 4 core keys** — zero shortcuts needed to start, and the full list stays folded away |
| **Meeting safety** | Screen share leaks the feed to the whole call | Muted by default + **`sharingType = .none`** hides the player *and* the edge dot from Zoom / Teams / Tencent Meeting + **`⌥H`** hide-and-pause boss key |
| **Footprint & permissions** | Electron: hundreds of MB; nags for Screen Recording or Accessibility access | **Pure native Swift, zero dependencies, zero system permissions by default** — Screen Recording is requested once only if you actively pick Card Mimic, with a zero-permission `NSColorSampler` eyedropper fallback; native English & Chinese UI |

## Install in 30 Seconds

### Download (Recommended)

1. Grab **`LazyScout-0.5.2.zip`** from the [v0.5.2 Release](../../releases/tag/v0.5.2).
2. Unzip and drag **`LazyScout.app`** into `/Applications`. (Chinese macOS shows it as **摸鱼播放器**; English macOS shows **LazyScout**.)
3. Clear Gatekeeper once:

   ```bash
   xattr -cr /Applications/LazyScout.app
   ```

That's it — launch it, drag the faint edge dot wherever you like, copy any link and press `⌥L`, and keep working. LazyScout is ad-hoc signed because we didn't pay Apple's $99/year developer fee, so Gatekeeper needs that one command; the full source is public if you'd rather build it yourself.

### Windows 10/11 (Beta)

1. Grab **`LazyScout-0.5.2-win-x64.zip`** from the [v0.5.2 Release](../../releases/tag/v0.5.2).
2. Unzip and run **`LazyScout.exe`** (self-contained .NET 8 WinForms + WebView2 build; no .NET runtime install needed).
3. On unsigned first launch, click **More info → Run anyway** if SmartScreen prompts. See [windows/README_WINDOWS.md](./windows/README_WINDOWS.md) for shortcuts, WebView2 note, and build instructions (`.\windows\build_win.ps1 -Zip`).

> Note: the Windows port builds cleanly on `windows-latest` CI with **58/58 unit tests** and **`--selftest`** passing; real-desktop feedback (transparent click-through, live stream alignment, Alt hotkey conflicts) is very welcome in Issues.

### Build from Source

Only the Xcode Command Line Tools are required — no full Xcode, no package manager, no dependencies. A clean build takes about 10 seconds:

```bash
git clone https://github.com/MarioBai-0214/lazyscout.git
cd lazyscout
./build_app.sh              # native arch
./build_app.sh --universal  # Apple Silicon + Intel
```

Output: `build/LazyScout.app` (the script compiles, generates the icon, bundles resources, ad-hoc signs, and runs a self-test).

## Scene Modes

**Four scene modes (`⌥1`–`⌥4`)** — each one independently remembers its own window size, position, opacity, and display mode, so switching back snaps to exactly how you left it.

| Mode | Shortcut | What you get |
|---|---|---|
| **Short video** | `⌥1` | Vertical `380×644`, pencil sketch + 25% opacity. In Stealth mode, `⌥↑ / ↓` skips to the next / previous clip while clicking through. |
| **Landscape video** | `⌥2` | 16:9 `520×293`, grayscale stealth + 35% opacity. `⌥↑ / ↓` rewinds / fast-forwards 10s — web and local video alike. |
| **Novel** | `⌥3` | Web articles or local `.txt` files. Auto-detects UTF-8 / GB18030 / GBK, remembers your reading progress, and `⌥G` swaps clean text for a terminal-log camouflage skin. `⌥↑ / ↓` turns pages; `⌥Space` toggles auto-scroll. |
| **News** | `⌥4` | `460×520` reading window. Text stays crisp while images are desaturated and faded; optional silent refresh every 1 / 3 / 5 minutes. `⌥↑ / ↓` scrolls smoothly. |

## Shortcuts

All shortcuts are global `⌥` combos powered by Carbon hot keys — no Accessibility permission needed, and they work even when LazyScout is behind another app. You rarely need more than these four:

### The 4 Core Keys (30-Second Setup)

| Shortcut | Action |
|---|---|
| `⌥ H` | **Boss key** — hide the window and pause playback / auto-scroll |
| `⌥ T` | **Interactive ↔ Stealth** — click the page, log in, or search; press again to return to click-through stealth |
| `⌥ G` | **Cycle disguise** — Sketch line art / Grayscale stealth / Original color (novel mode: clean text / terminal-log skin) |
| `⌥ Space` · `⌥ ↑ / ↓` | **Pause · Next / Prev** — pause / resume, next clip, seek 10s, turn page, or scroll — all while clicking through |

<details>
<summary><b>Advanced Shortcuts</b></summary>

| Shortcut | Action |
|---|---|
| `⌥ 1–4` | Switch scene: short video / landscape video / novel / news |
| `⌥ L` | Load a link from the clipboard, or open a local video / `.txt` novel |
| `⌥ F` | Smart Focus: extract the main video or article and snap to true aspect ratio (automatically suspended in Interactive mode and restored in Stealth) |
| `⌥ C` | **Background Card Spatial Mimicry** — click once to capture one frame of the same-size background card behind the window (`ScreenCaptureKit`, excluding the player itself) and turn it into a `160×100` RGBA spatial mimicry field; if you prefer not to grant Screen Recording, pick **Single-Point Eyedropper Mimicry (`NSColorSampler`, zero permissions)** in the menu or first-run popup |
| `⌥ M` | Mute / unmute (muted by default) |
| `⌥ - / =` | Lower / raise opacity (5%–100%) |
| `⌥ ⇧ B` | Compatibility alias for `⌥ T` — the old login shortcut still toggles Interactive / Stealth |

</details>

> The edge dock can be moved between the left and right edges from the menu bar (no extra hotkey). Scenes, Smart Focus, audio, auto-fit, anti-capture stealth, and **Clear Login State & Cache (Cookies)** are all in the menu bar too.

> Because these are global `⌥` combos, they shadow Option-key special characters in other apps (e.g. `⌥G` types `©`). Keep that in mind if one collides with your editor.

<details>
<summary><b>How It Works (the geeky bits)</b></summary>

- **Three-stage SVG sketch filter**: the page (and each video frame, drawn to a 2D canvas outside `<body>`) runs through `feColorMatrix` luminance grayscale → a 3×3 **Laplacian edge detection** `feConvolveMatrix` (`-1 -1 -1 / -1 8 -1 / -1 -1 -1`) → a second `feColorMatrix` that maps edge intensity into the alpha channel. Background pixels become fully transparent; only the line color remains. A 5px gradient mask feathers all four sides so no 1px canvas frame ever shows. No Sobel operator is used — the edge pass is the 3×3 Laplacian.
- **No throttled video redraw**: the real `<video>` is set to `opacity: 0.002` — invisible to you, but still "visible" to WebKit so decoding never throttles — while the sketch canvas is redrawn every frame via `requestAnimationFrame` + `requestVideoFrameCallback`. Frames track the display refresh rate; no 600ms polling stutter, no slideshow.
- **Local video at 30fps**: `AVPlayerItemVideoOutput` feeds frames into Core Image `CILineOverlay` (or `CIColorControls` for grayscale) through a Metal-backed `CIContext`, and `CIColorMatrix` tints the line output to the active line / camouflage color, rendered onto the overlay layer at 30fps.
- **Lossless Smart Focus (`⌥F`)**: site rules (Douyin, Bilibili, YouTube, Xiaohongshu, Weibo, …) plus a generic scoring fallback (area, visibility, playback state, centrality) pick the primary `<video>`. Smart Focus also probes same-origin and cross-origin iframe frames (such as Tencent Sports' embedded player), so a `<video>` inside an `<iframe>` is detected and focused across frames. An ancestor-chain whitelist keeps the video's path to `body` intact while hiding only off-path siblings — nodes are never deleted or moved, so playback, danmaku, and login state survive. It reads `videoWidth × videoHeight` and snaps the window to the true 16:9 / 9:16 / 21:9 / 4:3 ratio. Articles use semantic selectors + text-density scoring. Interactive mode (`⌥T`) suspends focus and restores the full page, then re-applies it on exit.
- **Collapsible Edge Dot Dock + Saved Marks**: the default UI is one faint, draggable dot hosted in its own non-activating `NSPanel` (`canBecomeKey = false`) with `sharingType = .none`, so it hides from screen capture and screen sharing alongside the player. Clicking expands the main column to 7 dots (including the Card Mimic dot and bottom `★`); the bottom `★` dot opens a second column of saved marks to the side, where `+` saves the current website / local video / novel together with its scene, clicking a mark dot switches instantly, and right-click deletes a mark. Clicking the top main dot collapses everything at once. The dock's left/right edge is a menu bar setting, not another hotkey.
- **Background Card Spatial Mimicry (`⌥C`)**: when you actively trigger Card Mimic, macOS `ScreenCaptureKit` captures exactly **1 frame** of the same-size rectangle directly behind the player window (and explicitly excludes LazyScout's own windows), then stops — there is no background screen recording and no continuous polling. The frame is reduced to a `160×100` RGBA mimicry field: a frame that is black on the left and white on the right changes line shade in each region, and dense background text / table cells automatically lower line-art opacity so the sketch avoids covering them. Web video consumes the field through a pure-GPU SVG `<feImage>` + `<feComposite operator="in">` mask (60fps with no stutter on cross-origin live streams); local video blends frames in Core Image via `CISourceInCompositing`.
- **Zero-permission single-point fallback (`NSColorSampler`)**: the first time Card Mimic is used, a humorous, transparent popup explains what will be captured and offers **"Don't remind me again"**. If you don't want to grant Screen Recording, choose **Single-Point Eyedropper Mimicry** in the menu or popup: macOS `NSColorSampler` shows the system magnifier eyedropper with zero permissions, and the sampled hue and perceived brightness become a soft RGB camouflage color applied across the SVG sketch filter, local `CIColorMatrix` tint, grayscale mode, and novel text.
- **2-state interaction**: the main borderless transparent `NSWindow` (`isOpaque = false`, `.floating`, `canJoinAllSpaces + fullScreenAuxiliary`) uses `sharingType = .none` to stay out of recording, screenshots, and screen sharing; `ignoresMouseEvents` provides Stealth click-through. `⌥T` is a single toggle between Stealth (click-through + disguise + Smart Focus) and Interactive (clickable + original color + full page, Smart Focus paused).
- **Two-way audio sync**: audio state scripts are injected at `atDocumentStart` for every frame, walk into Shadow DOM to reach nested `video` / `audio` elements, and keep a central mute guard that re-applies muted state so nothing leaks while muted. In sound-on state, pages that force `volume = 0` are automatically lifted back to audible — fixing the "sometimes sound, sometimes not" issue in both directions. Local playback uses `AVPlayer.isMuted` on the same mute state.
- **Zero-permission native core**: Carbon `RegisterEventHotKey` for global hotkeys (no Accessibility permission), `WKWebView` for web pages, a pure Swift `.txt` reader with UTF-8 / GB18030 / GBK detection, and per-scene `UserDefaults` persistence. Single `swiftc` build, zero third-party packages.

</details>

<details>
<summary><b>Known Limitations &amp; FAQ</b></summary>

- **macOS 14+ only.** Built and tested for macOS 14 Sonoma and later; macOS only. `./build_app.sh` builds for your current arch — add `--universal` for Apple Silicon + Intel.
- **Where are the controls?** Out of the box there is only one faint dot on the window edge. Drag it to move the window, click it to expand a main column of 7 dots (including Card Mimic), and click the bottom `★` dot to open the second column of saved marks (`+` saves the current website / local video / novel with its scene; click a mark dot to switch instantly, right-click to delete). Click the top main dot to collapse everything. Switch the dock between the left and right edge in the menu bar, and find scenes, Smart Focus, audio, anti-capture stealth, and **Clear Login State & Cache (Cookies)** there too.
- **How do I blend into my background?** Press `⌥C` (or click Card Mimic in the edge dock / menu) to grab **one frame** of the same-size background card behind the window and turn it into a spatial mimicry field (`160×100` RGBA). The first time, a transparent popup explains the capture and offers **"Don't remind me again"**. Only this active action requests Screen Recording permission once; normal use stays at zero permissions and there is no background recording. If you'd rather not grant permission, choose **Single-Point Eyedropper Mimicry (`NSColorSampler`, zero permissions)** in the menu or popup.
- **What about permissions and privacy?** By default LazyScout asks for **zero system permissions**: global hotkeys are Carbon `RegisterEventHotKey` (no Accessibility), pages run in `WKWebView`, and `sharingType = .none` keeps the player out of capture. Screen Recording is requested **only** when you actively click Card Mimic, captures exactly one frame behind the window, and is never used for continuous background recording; the zero-permission `NSColorSampler` fallback is always available.
- **Where did `⌥⇧B` login mode go?** It was folded into the two-state `⌥T` toggle: Interactive mode is clickable, original color, and restores the full page; Stealth mode returns to click-through sketch. `⌥⇧B` still works as a compatibility alias for `⌥T`.
- **Does native WeChat work?** No — WeChat has no web version, so it can't be embedded. Web messengers **WhatsApp, Telegram, Discord, and Slack** all work: load them with `⌥L`, and press `⌥T` to switch to Interactive whenever you want to reply directly.
- **Menu bar icon disappeared?** When the menu bar runs out of room, macOS tucks the icon into the `<<` overflow area. Double-click LazyScout again to bring the hidden window back.
- **"App is damaged" / blocked by Gatekeeper?** LazyScout is ad-hoc signed and not notarized (no $99/year Apple Developer fee). Run `xattr -cr /Applications/LazyScout.app` once, or choose **System Settings → Privacy & Security → Open Anyway**. The source is fully public; build it yourself anytime.
- **Can I click inside the window?** Stealth mode is click-through by design — that's the point. Press `⌥T` to switch to Interactive mode (clickable + original color + full page), then press `⌥T` again to return to Stealth. `⌥Space` and `⌥↑ / ↓` still work while clicking through.
- **No sound?** Sound is muted by default — press `⌥M` or use the Sound button in the edge dock. On pages that try to force `volume = 0`, the audio sync layer automatically restores audible volume while sound is on, including inside Shadow DOM players.
- **Does it really stay hidden on Zoom / Teams / Tencent Meeting?** From system-level capture, yes: `sharingType = .none` removes LazyScout windows (player and edge dot) from recording, screenshots, and screen sharing. It can't stop a phone camera pointed at your monitor.
- **Some site looks broken in sketch mode?** Filtering relies on inline SVG filters and injected CSS; a few strict sites may degrade. Press `⌥G` to switch back to original color, or `⌥F` to toggle Smart Focus.
- **Battery / performance?** Sketch and grayscale are computed live; cost scales with content and GPU. Web video redraws at display refresh rate, local video at 30fps. Switch to Original or hide the window (`⌥H`) when you don't need it.
- **Format support.** Local video: mp4 / mov / m4v. Local novels: plain `.txt` only. News silent refresh: 1 / 3 / 5 minutes.
- **No playlist, standalone scrubber, PiP, or launch-at-login yet.** Hiding the window (`⌥H`) auto-pauses playback and auto-scroll.
- **Global `⌥` hotkeys shadow Option characters** in other apps (e.g. `⌥G` = `©`). Check for conflicts if you rely on those.
- **Is it spyware?** No. "Scout" means blending into the terrain and slipping out clean — and it's a nod to the sports-desk "desk scout" pun. Zero telemetry, zero accounts, zero background services; it only touches what you load into the window.

</details>

## Roadmap

- [ ] Homebrew Cask (`brew install --cask lazyscout`)
- [ ] Customizable global shortcuts
- [ ] More site-specific Smart Focus rules
- [ ] Windows port research

If LazyScout makes your workday better, **star the repo** and share it with a teammate — PRs are welcome! → [github.com/MarioBai-0214/lazyscout](https://github.com/MarioBai-0214/lazyscout)

## License

[MIT License](./LICENSE) · Copyright (c) 2026 LazyScout Contributors
