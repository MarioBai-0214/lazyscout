# LazyScout Windows v0.5.2 — Shared Integration Contract

Target: `.NET 8`, `Microsoft.Web.WebView2` (latest stable `1.0.2903.40` or compatible `1.0.*`), WinForms (`net8.0-windows` for `LazyScout.Win`, `net8.0` for `LazyScout.Core` & `LazyScout.Core.Tests`).

**Strict rules for all workers:**
1. Follow EVERY namespace, class name, property name, and method signature below EXACTLY.
2. Zero personal paths, usernames, emails, or tokens in any file.
3. Sketch rendering wording: ALWAYS `3x3 Laplacian feConvolveMatrix` (never Sobel).
4. Shared web assets: `start.html` and `novel.html` live at repo root (`../../..` during dev, copied next to `LazyScout.exe` on publish). Never duplicate or modify `start.html` / `novel.html` / `main.swift`.
5. Keep `windows/` clean, minimal, idiomatic C# with `<Nullable>enable</Nullable>` and `<ImplicitUsings>enable</ImplicitUsings>`.

---

## 1. Namespace `LazyScout.Core` (`windows/src/LazyScout.Core/`)

### `Models.cs`
- `public enum SceneMode { ShortVideo = 1, Video = 2, Novel = 3, News = 4 }`
- `public enum DisplayMode { Original = 0, Gray = 1, Sketch = 2, Mimic = 3 }`
- `public readonly record struct RectD(double X, double Y, double Width, double Height);`
- `public readonly record struct RgbColor(double R, double G, double B);` (0..1 range)
- `public sealed class SavedMark`:
  - `public string Target { get; set; } = "";`
  - `public string Title { get; set; } = "";`
  - `public string Badge { get; set; } = "";`
  - `public string SourceKind { get; set; } = "web";` (`"web"`, `"video"`, `"novel"`)
  - `public int SceneMode { get; set; } = 1;`
- `public sealed class SceneSnapshot`:
  - `public RectD? Frame { get; set; }`
  - `public double? Opacity { get; set; }`
  - `public int? DisplayMode { get; set; }`
- `public sealed class AppConstants`:
  - `public const string Version = "0.5.2";`
  - `public const int MaxSavedMarks = 12;`
  - `public const int EdgeDockMaxVisibleMarks = 8;`
  - `public const double DefaultOpacity = 0.82;`
  - `public const double MinOpacity = 0.15;`
  - `public const double MaxOpacity = 1.0;`
  - `public const double DefaultWidth = 380;`
  - `public const double DefaultHeight = 644;`
  - `public static RectD DefaultFrame(SceneMode mode, double workWidth, double workHeight)`
- `public sealed class AppState`:
  - `public int SceneModeRaw { get; set; } = 1;`
  - `public int DisplayModeRaw { get; set; } = 2;` (default Sketch = 2)
  - `public double Opacity { get; set; } = 0.82;`
  - `public bool ClickThrough { get; set; } = true;`
  - `public bool LoginMode { get; set; } = false;`
  - `public bool Muted { get; set; } = true;`
  - `public bool SmartFocus { get; set; } = true;`
  - `public bool AutoFitAspect { get; set; } = true;`
  - `public bool ScreenShareHidden { get; set; } = true;`
  - `public string EdgeDockSide { get; set; } = "right";` (`"left"` or `"right"`)
  - `public bool NovelLogStyle { get; set; } = false;`
  - `public bool MimicHasSample { get; set; } = false;`
  - `public string MimicBgHex { get; set; } = "";`
  - `public double MimicLineR { get; set; } = 0.18;`
  - `public double MimicLineG { get; set; } = 0.18;`
  - `public double MimicLineB { get; set; } = 0.18;`
  - `public string MimicCardFieldB64 { get; set; } = "";` (full `data:image/png;base64,...`)
  - `public bool SuppressMimicCaptureNotice { get; set; } = false;`
  - `public string Language { get; set; } = "zh";` (`"zh"` or `"en"`)
  - `public string LastSource { get; set; } = "";`
  - `public string LastSourceKind { get; set; } = "start";`
  - `public Dictionary<int, SceneSnapshot> Scenes { get; set; } = new();`
  - `public List<SavedMark> SavedMarks { get; set; } = new();`
  - Helpers:
    - `public SceneMode Scene { get; set; }`
    - `public DisplayMode Display { get; set; }`
    - `public bool IsEnglish => Language == "en";`
    - `public IReadOnlyList<SavedMark> VisibleMarks()`
    - `public (SavedMark Mark, bool Updated) UpsertMark(string target, string title, string sourceKind, int sceneRaw)`
    - `public bool RemoveMarkAt(int index)`
    - `public static string MakeMarkBadge(string raw)`
    - `public void PersistSceneSnapshot(SceneMode mode, RectD frame)`
    - `public SceneSnapshot? GetSceneSnapshot(SceneMode mode)`
    - `public static AppState LoadFromFile(string path)`
    - `public void SaveToFile(string path)`
    - `public static string DefaultConfigPath()` (`%LocalAppData%\LazyScout\config.json`)

### `MimicColor.cs`
- `public sealed class RgbaImage`:
  - `public int Width { get; }`
  - `public int Height { get; }`
  - `public byte[] Pixels { get; }` (RGBA8, length = `Width * Height * 4`, top-left origin)
  - `public RgbaImage(int width, int height, byte[] pixels)`
- `public sealed record MimicSampleResult(double R, double G, double B, string BgHex, string LineHex, bool IsDarkBg);`
- `public sealed record MimicFieldResult(string PngDataUrl, RgbColor MeanLineRgb, string SummaryHex, int Width, int Height);`
- `public static class MimicColor`:
  - `public const int FieldWidth = 160;`
  - `public const int FieldHeight = 100;`
  - `public static MimicSampleResult ComputeMimicLineRgb(byte r, byte g, byte b)`
  - `public static (double R, double G, double B, bool IsDarkBg) MimicLineColorSrgb(double r, double g, double b)`
  - `public static string ToHex(double r, double g, double b)`
  - `public static MimicFieldResult? BuildMimicField(RgbaImage bgImage)`
  - `public static byte[] EncodePngRgba(int width, int height, byte[] rgba)` (pure C# zlib/CRC32 PNG encoder, zero System.Drawing dependency)

### `AspectFit.cs`
- `public static class AspectFit`:
  - `public static RectD ComputeFittedFrame(RectD current, double rawAspect, RectD visibleScreen, double minWidth = 220, double minHeight = 180)`

### `HotKeyDefs.cs`
- `public enum HotKeyId : int { ToggleVisibility = 1, ToggleClickThrough = 2, ToggleLoginMode = 3, CycleDisplay = 4, PlayPause = 5, PrevOrBack = 6, NextOrForward = 7, OpacityDown = 8, OpacityUp = 9, OpenClipboard = 10, ToggleMute = 11, Scene1 = 12, Scene2 = 13, Scene3 = 14, Scene4 = 15, ToggleSmartFocus = 16, MimicSample = 17 }`
- `public sealed record HotKeyBinding(HotKeyId Id, uint Modifiers, uint VirtualKey, string Label);`
  - Win32 modifiers: `MOD_ALT = 0x0001`, `MOD_SHIFT = 0x0004`, `MOD_NOREPEAT = 0x4000`
- `public static class HotKeyDefs`:
  - `public static IReadOnlyList<HotKeyBinding> All { get; }`

### `Localization.cs`
- `public static class L10n`:
  - `public static string Pick(bool isEnglish, string zh, string en)`
  - `public static string SceneTitle(SceneMode mode, bool isEnglish)`
  - `public static string DisplayModeTitle(DisplayMode mode, bool isEnglish)`

### `WebScripts.cs`
- `public static class WebScripts`:
  - `public static string MuteScript { get; }` (extracted verbatim from `main.swift`, `atDocumentStart`, recursive open Shadow DOM + mute guard + auto-lift `volume = 0 -> 1.0`)
  - `public static string GhostScript { get; }` (extracted verbatim from `main.swift`, 3-stage SVG `feColorMatrix` + 3×3 Laplacian `feConvolveMatrix` + `feImage`/`feComposite` spatial card mimicry + `window.__stealthGhost` + `window.__stealthGhostSync`)
  - `public static string FocusScript { get; }` (extracted verbatim from `main.swift`, Smart Focus with iframe support + ancestor-chain containing-block cleanup + `window.__stealthFocus` + `window.__stealthFocusSubframe`)
  - `public static string MutedSyncJs(bool muted)`
  - `public static string GhostApplyJs(int mode, double r, double g, double b, int scene, string fieldDataUrl = "")`
  - `public static string FocusApplyJs(bool enabled, int scene)`
  - `public static string NovelStyleJs(bool isDark, bool logStyle)`
  - `public static string NovelInjectJs(string title, string text)`
  - `public static string SetLangJs(string lang)`
  - `public static string PlayPauseJs { get; }`
  - `public static string StepMediaJs(bool forward, int scene)`
  - `public static string ScrollJs(double fraction)`
  - `public static string BuildLocalVideoHtml(string videoUrl, string title)` (plays local mp4/mov/mkv/webm with `<video autoplay loop playsinline controls>` so `GhostScript` + `MuteScript` + `FocusScript` work identically to web video!)
  - `public static string JsonLiteral(string value)`

### `NovelEncoding.cs`
- `public static class NovelEncoding`:
  - `public static string DecodeTextFile(byte[] bytes)` (UTF-8 BOM / valid UTF-8 / fallback GB18030 via `CodePagesEncodingProvider.Instance`, register encoding provider safely)

---

## 2. Namespace `LazyScout.Win` (`windows/src/LazyScout.Win/`)

### Shell classes (owned by `win-shell`):
- `internal static class NativeMethods` — all Win32 P/Invoke (`WDA_EXCLUDEFROMCAPTURE = 0x00000011`, `WS_EX_LAYERED`, `WS_EX_TRANSPARENT`, `WS_EX_TOPMOST`, `WS_EX_TOOLWINDOW`, `WS_EX_NOACTIVATE`, `WM_HOTKEY = 0x0312`, `WM_NCHITTEST = 0x0084`, `SetWindowDisplayAffinity`, `GetWindowLong`/`SetWindowLong`, `SetWindowPos`, `RegisterHotKey`/`UnregisterHotKey`, `GetCursorPos`, `GetDC`/`ReleaseDC`/`GetPixel`, `ReleaseCapture`/`SendMessage`, `DwmSetWindowAttribute`)
- `internal sealed class HotKeyManager : IDisposable`:
  - `public event Action<HotKeyId>? HotKeyPressed;`
  - `public int RegisterAll(IntPtr hwnd)` (returns count registered; never throws on conflict)
  - `public IReadOnlyList<HotKeyBinding> FailedBindings { get; }`
  - `public void HandleWndProc(ref Message m)`
  - `public void UnregisterAll()`
- `internal static class ScreenCaptureHelper`:
  - `public static RgbaImage? CaptureBehindRect(Rectangle screenBounds)` (uses `Graphics.CopyFromScreen`, returns RGBA8 byte array)
  - `public static (byte R, byte G, byte B)? SamplePixelAtCursor()`
- `internal sealed class WebViewHost : IDisposable`:
  - `public Control Control { get; }` (dock-filled `WebView2` or fallback message panel)
  - `public bool IsReady { get; }`
  - `public string CurrentUrl { get; }`
  - `public string CurrentTitle { get; }`
  - `public event Action<string>? MessageReceived;` (JSON string payload from `window.chrome.webview.postMessage` — plus bridges `window.webkit.messageHandlers.*`!)
  - `public event Action<string, string>? NavigationCompleted;` (`url, title`)
  - `public event Action<string>? NavigationFailed;` (`errorMessage`)
  - `public Task<bool> InitializeAsync(string sharedAssetsDir)`
  - `public void NavigateStartPage(string lang)`
  - `public void NavigateUrl(string url)`
  - `public void NavigateLocalVideo(string filePath)`
  - `public void NavigateLocalNovel(string filePath, string title, string content)`
  - `public Task ExecuteScriptAsync(string js)`
  - `public void ApplyMuted(bool muted)`
  - `public void ApplyGhost(DisplayMode mode, RgbColor rgb, SceneMode scene, string fieldDataUrl)`
  - `public void ApplySmartFocus(bool enabled, SceneMode scene)`
  - `public void ApplyNovelStyle(bool isDark, bool logStyle)`
  - `public void SetLanguage(string lang)`
  - `public void TogglePlayPause()`
  - `public void StepMedia(bool forward, SceneMode scene)`
  - `public void Scroll(double fraction)`
  - `public Task ClearCookiesAndCacheAsync()`
  - `public void Dispose()`

**IMPORTANT WebKit → WebView2 bridge inside `WebViewHost`**:
`start.html`, `novel.html`, and `main.swift`'s JS scripts post messages via `window.webkit?.messageHandlers?.<name>?.postMessage(payload)`.
In `WebViewHost`, inject a tiny `AddScriptToExecuteOnDocumentCreatedAsync` shim that defines `window.webkit = { messageHandlers: { stealthFocus: { postMessage: ... }, stealthGhost: { postMessage: ... }, stealthNovel: { postMessage: ... }, stealthStart: { postMessage: ... } } }` forwarding to `window.chrome.webview.postMessage(JSON.stringify({ handler: name, body: payload }))`!
And when `WebViewHost` receives a `WebMessageReceived`, fire `MessageReceived?.Invoke(e.WebMessageAsJson)`!
(If `e.WebMessageAsJson` is a JSON-encoded string, unwrap if needed — or pass the raw JSON envelope `{ "handler": ..., "body": ... }`.)

### UI & Orchestrator classes (owned by `win-ui`):
- `internal sealed class OverlayForm : Form` (borderless topmost `WDA_EXCLUDEFROMCAPTURE`, dynamic click-through & login-mode styling, `WM_HOTKEY` hook, resize/move debounce)
- `internal sealed class EdgeDockForm : Form` (separate topmost `WDA_EXCLUDEFROMCAPTURE`, `WS_EX_NOACTIVATE` dot dock: 1 faint dot → expands 7 action dots + bottom `★` mark dot → second column `+` + 8 mark badges, drag-to-move overlay, right-click delete mark, smart left/right edge flip)
- `internal sealed class HudForm : Form` (tiny topmost `WDA_EXCLUDEFROMCAPTURE`, click-through auto-fade toast)
- `internal sealed class TrayMenuController : IDisposable` (`NotifyIcon` with `AppIcon.ico` + complete bilingual menu)
- `internal sealed class MainController : IDisposable` (orchestrates state, forms, hotkeys, tray, WebView2, Card Mimicry humorous bilingual dialog with Don't Show Again + Eyedropper fallback, local video/novel open dialogs, clipboard open, URL prompt, Clear Cookies & Cache)
- `internal static class Program` (`[STAThread]`, DPI PerMonitorV2, `--selftest` smoke verification returning exit code 0/1, single-instance mutex, `Application.Run`)

---

## 3. Shared Asset Resolution Helper
`sharedAssetsDir` resolution in `MainController`:
1. `AppContext.BaseDirectory` if `start.html` exists there (published zip layout).
2. Walk upward up to 6 parent directories looking for `start.html` + `novel.html` (dev repo layout).
