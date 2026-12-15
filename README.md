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
  <img src="https://img.shields.io/badge/Pure%20Swift-AppKit-F05138?logo=swift&logoColor=white" alt="Pure Swift / AppKit">
  <img src="https://img.shields.io/badge/Zero-Dependencies-2EA44F" alt="Zero Dependencies">
  <a href="./LICENSE"><img src="https://img.shields.io/badge/License-MIT-3DA639" alt="MIT License"></a>
  <a href="../../releases/latest"><img src="https://img.shields.io/badge/version-v0.3.0-4C6EF5" alt="v0.3.0"></a>
</p>

<p align="center">
  <em>Turn any live sports game, video, or book into a <strong>borderless pencil-sketch, click-through overlay</strong> that melts right into Excel, VS Code, or docs — invisible to screen sharing, zero system permissions.</em>
</p>

<p align="center">
  <a href="../../releases/latest"><strong>Download macOS App</strong></a> ·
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

## Why LazyScout

A transparent video window is easy. A window that **disappears into your spreadsheet** while you keep typing is hard. LazyScout isn't a see-through player with a nicer skin — it's built around three ideas: **edge-to-alpha sketch rendering**, **lossless Smart Focus**, and **full playback control without ever leaving click-through**.

|  | Ordinary Transparent PiP | LazyScout |
|---|---|---|
| **On-screen stealth** | A colored gray-fog rectangle that gives itself away at a glance | **Real-time edge detection + alpha cutout + 5px feathering** — solid backgrounds go fully transparent, leaving only pencil outlines |
| **Page clutter** | Whole page: nav, sidebars, comments, and recommendations all fight for space | **`⌥F` Smart Focus** extracts the main video or article losslessly, then snaps to the true **16:9 / 9:16 / 21:9** aspect ratio |
| **Binge control** | Press "next" → leave click-through → grab focus → click → turn click-through back on | In click-through: **`⌥Space`** pause / resume, **`⌥↑ / ↓`** next clip / seek 10s / turn page / scroll |
| **Meeting safety** | Screen share leaks the feed to the whole call | Muted by default + **`sharingType = .none`** hides it from Zoom / Teams / Tencent Meeting + **`⌥⇧B`** login key with `⇧` so you can't fat-finger it |
| **Footprint & permissions** | Electron: hundreds of MB; nags for Screen Recording or Accessibility access | **Pure native Swift, zero dependencies, zero system permissions**, native English & Chinese UI |

## Install in 30 Seconds

### Download (Recommended)

1. Grab **`LazyScout-0.3.0.zip`** from [Latest Release](../../releases/latest).
2. Unzip and drag **`LazyScout.app`** into `/Applications`. (Chinese macOS shows it as **摸鱼播放器**; English macOS shows **LazyScout**.)
3. Clear Gatekeeper once:

   ```bash
   xattr -cr /Applications/LazyScout.app
   ```

That's it — launch it, copy any link and press `⌥L`, and keep working. LazyScout is ad-hoc signed because we didn't pay Apple's $99/year developer fee, so Gatekeeper needs that one command; the full source is public if you'd rather build it yourself.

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
| **Short video** | `⌥1` | Vertical `380×644`, pencil sketch + 25% opacity. `⌥↑ / ↓` skips to the next / previous clip while clicking through. |
| **Landscape video** | `⌥2` | 16:9 `520×293`, grayscale stealth + 35% opacity. `⌥↑ / ↓` rewinds / fast-forwards 10s — web and local video alike. |
| **Novel** | `⌥3` | Web articles or local `.txt` files. Auto-detects UTF-8 / GB18030 / GBK, remembers your reading progress, and `⌥G` swaps clean text for a terminal-log camouflage skin. `⌥↑ / ↓` turns pages; `⌥Space` toggles auto-scroll. |
| **News** | `⌥4` | `460×520` reading window. Text stays crisp while images are desaturated and faded; optional silent refresh every 1 / 3 / 5 minutes. `⌥↑ / ↓` scrolls smoothly. |

## Shortcuts

All shortcuts are global `⌥` combos powered by Carbon hot keys — no Accessibility permission needed, and they work even when LazyScout is behind another app.

| Shortcut | Action |
|---|---|
| `⌥ 1–4` | Switch scene: short video / landscape video / novel / news |
| `⌥ L` | Load a link from the clipboard, or open a local video / `.txt` novel |
| `⌥ F` | Smart Focus: extract the main video or article and snap to true aspect ratio (on by default; login mode restores the full page automatically) |
| `⌥ T` | Toggle click-through (turn it off to click, scroll, and operate the page) |
| `⌥ Space` | Pause / resume while clicking through (novel mode: toggle auto-scroll) |
| `⌥ ↑ / ↓` | Next clip / ±10s / page-turn / scroll — depends on the active scene |
| `⌥ - / =` | Lower / raise opacity (5%–100%) |
| `⌥ M` | Mute / unmute (muted by default) |
| `⌥ G` | Cycle display mode: Sketch / Grayscale / Original (novel mode: clean text / terminal-log skin) |
| `⌥ ⇧ B` | Login mode: original color + clickable + opaque, press again to return (the extra `⇧` keeps you from fat-fingering `⌥H` mid-panic) |
| `⌥ H` | Hide / show the window (auto-pauses playback and scrolling) |

> Because these are global `⌥` combos, they shadow Option-key special characters in other apps (e.g. `⌥G` types `©`). Keep that in mind if one collides with your editor.

<details>
<summary><b>How It Works (the geeky bits)</b></summary>

- **Three-stage SVG sketch filter**: the page (and each video frame, drawn to a 2D canvas outside `<body>`) runs through `feColorMatrix` luminance grayscale → a 3×3 Laplacian `feConvolveMatrix` (`-1 -1 -1 / -1 8 -1 / -1 -1 -1`) for edges → a second `feColorMatrix` that maps edge intensity into the alpha channel. Background pixels become fully transparent; only the line color remains. A 5px gradient mask feathers all four sides so no 1px canvas frame ever shows.
- **No throttled video redraw**: the real `<video>` is set to `opacity: 0.002` — invisible to you, but still "visible" to WebKit so decoding never throttles — while the sketch canvas is redrawn every frame via `requestAnimationFrame` + `requestVideoFrameCallback`. Frames track the display refresh rate; no 600ms polling stutter, no slideshow.
- **Local video at 30fps**: `AVPlayerItemVideoOutput` feeds frames into Core Image `CILineOverlay` (or `CIColorControls` for grayscale) through a Metal-backed `CIContext`, rendered onto the overlay layer at 30fps.
- **Lossless Smart Focus (`⌥F`)**: site rules (Douyin, Bilibili, YouTube, Xiaohongshu, Weibo, …) plus a generic scoring fallback (area, visibility, playback state, centrality) pick the primary `<video>`. An ancestor-chain whitelist keeps the video's path to `body` intact while hiding only off-path siblings — nodes are never deleted or moved, so playback, danmaku, and login state survive. It reads `videoWidth × videoHeight` and snaps the window to the true 16:9 / 9:16 / 21:9 / 4:3 ratio. Articles use semantic selectors + text-density scoring. Login mode (`⌥⇧B`) suspends focus and restores the full page, then re-applies it on exit.
- **Invisible to screen sharing**: borderless transparent `NSWindow` (`isOpaque = false`, `.floating`, `canJoinAllSpaces + fullScreenAuxiliary`) with `sharingType = .none` — excluded from system capture, screen recording, screenshots, and screen sharing (Zoom / Teams / Tencent Meeting). `ignoresMouseEvents` provides click-through; two tiny helper `NSPanel`s (`canBecomeKey = false`, never activates the app) host the top-corner drag handles so you can move the window in any state.
- **Zero-permission native core**: Carbon `RegisterEventHotKey` for global hotkeys (no Accessibility permission), `WKWebView` for web pages, a pure Swift `.txt` reader with UTF-8 / GB18030 / GBK detection, and per-scene `UserDefaults` persistence. Single `swiftc` build, zero third-party packages.

</details>

<details>
<summary><b>Known Limitations &amp; FAQ</b></summary>

- **macOS 14+ only.** Built and tested for macOS 14 Sonoma and later; macOS only. `./build_app.sh` builds for your current arch — add `--universal` for Apple Silicon + Intel.
- **Does native WeChat work?** No — WeChat has no web version, so it can't be embedded. Web messengers **WhatsApp, Telegram, Discord, and Slack** all work: load them with `⌥L`, and turn off click-through with `⌥T` whenever you want to reply directly.
- **Menu bar icon disappeared?** When the menu bar runs out of room, macOS tucks the icon into the `<<` overflow area. Double-click LazyScout again to bring the hidden window back.
- **"App is damaged" / blocked by Gatekeeper?** LazyScout is ad-hoc signed and not notarized (no $99/year Apple Developer fee). Run `xattr -cr /Applications/LazyScout.app` once, or choose **System Settings → Privacy & Security → Open Anyway**. The source is fully public; build it yourself anytime.
- **Can I click inside the window?** Not while click-through is on — that's the point. Press `⌥T` to interact with the page or video; `⌥Space` and `⌥↑ / ↓` still work while clicking through.
- **Does it really stay hidden on Zoom / Teams / Tencent Meeting?** From system-level capture, yes: `sharingType = .none` removes LazyScout windows from recording, screenshots, and screen sharing. It can't stop a phone camera pointed at your monitor.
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
