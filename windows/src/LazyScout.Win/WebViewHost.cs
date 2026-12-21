using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using LazyScout.Core;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace LazyScout.Win;

internal sealed class WebViewHost : IDisposable
{
    private const string SharedHostName = "lazyscout.local";
    private const string MediaHostName = "lazyscout-media.local";
    private const string StartPageUrl = "https://lazyscout.local/start.html";
    private const string NovelPageUrl = "https://lazyscout.local/novel.html";
    private const string MediaPlayerUrl = "https://lazyscout-media.local/__lazyscout_player.html";
    private const string WebView2DownloadUrl = "https://go.microsoft.com/fwlink/p/?LinkId=2124703";

    // Bridges window.webkit.messageHandlers.<name>.postMessage(payload) from
    // start.html, novel.html and the injected scripts to WebView2's web message channel.
    private const string WebKitBridgeScript = """
        (function () {
          try {
            var send = function (name, payload) {
              try {
                if (window.chrome && window.chrome.webview &&
                    typeof window.chrome.webview.postMessage === 'function') {
                  window.chrome.webview.postMessage(JSON.stringify({ handler: name, body: payload }));
                }
              } catch (e) {}
            };
            var makeHandler = function (name) {
              return {
                postMessage: function (payload) {
                  send(name, payload);
                }
              };
            };
            var handlerMap = {};
            var names = [
              'stealthFocus', 'stealthGhost', 'stealthNovel', 'stealthStart',
              'smartFocus', 'ghostFrame', 'novelProgress'
            ];
            for (var i = 0; i < names.length; i++) {
              handlerMap[names[i]] = makeHandler(names[i]);
            }
            var handlers = handlerMap;
            if (typeof Proxy === 'function') {
              try {
                handlers = new Proxy(handlerMap, {
                  get: function (target, prop) {
                    if (typeof prop !== 'string') {
                      return target[prop];
                    }
                    if (!Object.prototype.hasOwnProperty.call(target, prop)) {
                      target[prop] = makeHandler(prop);
                    }
                    return target[prop];
                  }
                });
              } catch (e) {}
            }
            var bridge = { messageHandlers: handlers };
            var applied = false;
            try {
              Object.defineProperty(window, 'webkit', {
                value: bridge,
                configurable: true,
                enumerable: false,
                writable: true
              });
              applied = window.webkit === bridge;
            } catch (e) {}
            if (!applied) {
              try {
                if (window.webkit && typeof window.webkit === 'object') {
                  window.webkit.messageHandlers = handlers;
                  applied = window.webkit.messageHandlers === handlers;
                }
              } catch (e) {}
            }
            if (!applied) {
              try {
                window.webkit = bridge;
              } catch (e) {}
            }
          } catch (e) {}
        })();
        """;

    private readonly Panel _root;
    private readonly WebView2 _webView;
    private readonly Panel _fallback;
    private Label? _fallbackDetail;

    private CoreWebView2? _core;
    private CoreWebView2Environment? _environment;
    private bool _disposed;

    private string _pendingNovelTitle = "";
    private string? _pendingNovelContent;
    private string _pendingVideoUrl = "";
    private string _pendingVideoTitle = "";
    private string _mediaFilePath = "";
    private string _mediaFileName = "";
    private string _mediaContentType = "application/octet-stream";

    private bool _muted = true;
    private bool _ghostConfigured;
    private DisplayMode _ghostMode = DisplayMode.Original;
    private RgbColor _ghostRgb;
    private SceneMode _ghostScene = SceneMode.ShortVideo;
    private string _ghostFieldDataUrl = "";
    private bool _focusConfigured;
    private bool _focusEnabled;
    private SceneMode _focusScene = SceneMode.ShortVideo;
    private bool _novelStyleConfigured;
    private bool _novelIsDark;
    private bool _novelLogStyle;
    private string _language = "";

    public WebViewHost()
    {
        _root = new Panel
        {
            Dock = DockStyle.Fill,
            Margin = Padding.Empty
        };
        try
        {
            _root.BackColor = Color.Transparent;
        }
        catch
        {
            // Keep the default panel background if transparency is unavailable.
        }

        _webView = new WebView2
        {
            Dock = DockStyle.Fill
        };
        // Use an opaque theme-matched background inside a WS_EX_LAYERED WinForms parent.
        // Setting Color.Transparent here triggers blank DirectComposition surfaces on many
        // Windows 10/11 drivers when combined with WS_EX_LAYERED / WDA_EXCLUDEFROMCAPTURE.
        try
        {
            _webView.DefaultBackgroundColor = Color.FromArgb(255, 14, 16, 21);
        }
        catch
        {
            // Keep runtime default if unsupported.
        }

        _fallback = BuildFallbackPanel();

        _root.Controls.Add(_webView);
        _root.Controls.Add(_fallback);
        _webView.Visible = true;
        _fallback.Visible = false;
    }

    public Control Control => _root;

    public bool IsReady { get; private set; }

    public string CurrentUrl { get; private set; } = "";

    public string CurrentTitle { get; private set; } = "";

    public event Action<string>? MessageReceived;

    public event Action<string, string>? NavigationCompleted;

    public event Action<string>? NavigationFailed;

    public async Task<bool> InitializeAsync(string sharedAssetsDir)
    {
        if (_disposed)
        {
            return false;
        }
        if (IsReady && _core != null)
        {
            return true;
        }

        if (_root.IsHandleCreated && _root.InvokeRequired)
        {
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                _root.BeginInvoke(new Action(async () =>
                {
                    try
                    {
                        bool result = await InitializeAsync(sharedAssetsDir).ConfigureAwait(false);
                        tcs.TrySetResult(result);
                    }
                    catch (Exception ex)
                    {
                        tcs.TrySetException(ex);
                    }
                }));
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
            return await tcs.Task.ConfigureAwait(false);
        }

        try
        {
            if (string.IsNullOrWhiteSpace(sharedAssetsDir) || !Directory.Exists(sharedAssetsDir))
            {
                ShowFallback(
                    "Shared web assets folder not found. 未找到 start.html / novel.html 所在目录。\n" +
                    (sharedAssetsDir ?? ""));
                return false;
            }

            string userDataFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "LazyScout",
                "WebView2");
            Directory.CreateDirectory(userDataFolder);

            CoreWebView2Environment environment = await CoreWebView2Environment.CreateAsync(null, userDataFolder);
            _environment = environment;
            DiagLog.Info($"WebView2 env ready browser={environment.BrowserVersionString} assets={sharedAssetsDir}");

            await _webView.EnsureCoreWebView2Async(environment);

            CoreWebView2? core = _webView.CoreWebView2;
            if (core == null)
            {
                DiagLog.Error("WebView2 EnsureCoreWebView2Async returned null CoreWebView2");
                ShowFallback("WebView2 initialization did not return a CoreWebView2 instance.");
                return false;
            }
            _core = core;

            try
            {
                _webView.DefaultBackgroundColor = Color.FromArgb(255, 14, 16, 21);
            }
            catch
            {
                // Keep default background if unsupported.
            }

            try
            {
                core.Settings.AreDefaultContextMenusEnabled = false;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.IsStatusBarEnabled = false;
                core.Settings.IsZoomControlEnabled = false;
                core.Settings.IsWebMessageEnabled = true;
            }
            catch
            {
                // Settings are best-effort hardening; never block startup.
            }

            core.SetVirtualHostNameToFolderMapping(
                SharedHostName,
                sharedAssetsDir,
                CoreWebView2HostResourceAccessKind.Allow);

            // WebView2 does not raise WebResourceRequested for URLs mapped with
            // SetVirtualHostNameToFolderMapping, so the local-media virtual host is
            // served entirely through WebResourceRequested below. That keeps the
            // player HTML and the <video> file on one origin (untainted canvas for
            // GhostScript) without touching the user's folder.
            core.AddWebResourceRequestedFilter(
                "https://" + MediaHostName + "/*",
                CoreWebView2WebResourceContext.All);

            core.WebMessageReceived += OnWebMessageReceived;
            core.NavigationStarting += OnNavigationStarting;
            core.NavigationCompleted += OnNavigationCompleted;
            core.DocumentTitleChanged += OnDocumentTitleChanged;
            core.NewWindowRequested += OnNewWindowRequested;
            core.WebResourceRequested += OnWebResourceRequested;

            await InjectScriptAsync(core, WebKitBridgeScript);
            await InjectScriptAsync(core, WebScripts.MuteScript);
            await InjectScriptAsync(core, WebScripts.GhostScript);
            await InjectScriptAsync(core, WebScripts.FocusScript);

            _fallback.Visible = false;
            _webView.Visible = true;
            _webView.Bounds = _root.ClientRectangle;
            _root.PerformLayout();
            IsReady = true;
            DiagLog.Info($"WebView2 initialized bounds={_webView.Bounds} root={_root.ClientRectangle}");
            return true;
        }
        catch (WebView2RuntimeNotFoundException ex)
        {
            DiagLog.Error("WebView2RuntimeNotFoundException", ex);
            ShowFallback(BuildRuntimeMissingMessage(ex.Message));
            return false;
        }
        catch (Exception ex)
        {
            DiagLog.Error("WebView2 initialization failed", ex);
            ShowFallback(BuildRuntimeMissingMessage(ex.Message));
            return false;
        }
    }

    public void NavigateStartPage(string lang)
    {
        SetLanguage(lang);
        if (_disposed || !IsReady || _core == null)
        {
            return;
        }

        ClearPendingSource();
        try
        {
            CurrentUrl = StartPageUrl;
            _core.Navigate(StartPageUrl);
        }
        catch (Exception ex)
        {
            RaiseNavigationFailed(ex.Message);
        }
    }

    public void NavigateUrl(string url)
    {
        if (_disposed || !IsReady || _core == null || string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        string candidate = url.Trim();
        if (!candidate.Contains("://", StringComparison.Ordinal))
        {
            candidate = "https://" + candidate;
        }

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out Uri? uri))
        {
            RaiseNavigationFailed("Invalid URL: " + url);
            return;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            RaiseNavigationFailed("Unsupported URL scheme: " + uri.Scheme);
            return;
        }

        ClearPendingSource();
        try
        {
            CurrentUrl = uri.AbsoluteUri;
            _core.Navigate(uri.AbsoluteUri);
        }
        catch (Exception ex)
        {
            RaiseNavigationFailed(ex.Message);
        }
    }

    public void NavigateLocalVideo(string filePath)
    {
        if (_disposed || !IsReady || _core == null)
        {
            return;
        }

        try
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                RaiseNavigationFailed("Video file path is empty.");
                return;
            }

            string fullPath = Path.GetFullPath(filePath);
            if (!File.Exists(fullPath))
            {
                RaiseNavigationFailed("Video file not found: " + fullPath);
                return;
            }

            string? folder = Path.GetDirectoryName(fullPath);
            if (string.IsNullOrEmpty(folder))
            {
                RaiseNavigationFailed("Invalid video folder path.");
                return;
            }

            string fileName = Path.GetFileName(fullPath);
            string title = Path.GetFileNameWithoutExtension(fullPath);

            // Serve the player HTML and the video bytes from one dedicated virtual host
            // via WebResourceRequested so GhostScript canvas sampling stays untainted.
            ClearPendingSource();
            _mediaFilePath = fullPath;
            _mediaFileName = fileName;
            _mediaContentType = ContentTypeForFile(fileName);
            _pendingVideoTitle = title;
            _pendingVideoUrl = "https://" + MediaHostName + "/" + Uri.EscapeDataString(fileName);

            CurrentTitle = title;
            CurrentUrl = MediaPlayerUrl;
            _core.Navigate(MediaPlayerUrl);
        }
        catch (Exception ex)
        {
            RaiseNavigationFailed(ex.Message);
        }
    }

    public void NavigateLocalNovel(string filePath, string title, string content)
    {
        if (_disposed || !IsReady || _core == null)
        {
            return;
        }

        try
        {
            string resolvedTitle = !string.IsNullOrWhiteSpace(title)
                ? title
                : (string.IsNullOrWhiteSpace(filePath) ? "" : Path.GetFileNameWithoutExtension(filePath));

            ClearPendingSource();
            _pendingNovelTitle = resolvedTitle;
            _pendingNovelContent = content ?? "";

            CurrentTitle = resolvedTitle;
            CurrentUrl = NovelPageUrl;
            _core.Navigate(NovelPageUrl);
        }
        catch (Exception ex)
        {
            RaiseNavigationFailed(ex.Message);
        }
    }

    public async Task ExecuteScriptAsync(string js)
    {
        if (_disposed || string.IsNullOrWhiteSpace(js))
        {
            return;
        }

        CoreWebView2? core = _core;
        if (core == null || !IsReady)
        {
            return;
        }

        try
        {
            if (_root.IsHandleCreated && _root.InvokeRequired)
            {
                var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _root.BeginInvoke(new Action(async () =>
                {
                    try
                    {
                        await ExecuteScriptAsync(js).ConfigureAwait(false);
                        tcs.TrySetResult(true);
                    }
                    catch
                    {
                        tcs.TrySetResult(false);
                    }
                }));
                await tcs.Task.ConfigureAwait(false);
                return;
            }

            await core.ExecuteScriptAsync(js);
        }
        catch
        {
            // Script execution is best effort; a navigating page can invalidate the context.
        }
    }

    public void ApplyMuted(bool muted)
    {
        _muted = muted;
        if (!_disposed && IsReady && _core != null)
        {
            _ = ExecuteScriptAsync(WebScripts.MutedSyncJs(muted));
        }
    }

    public void ApplyGhost(DisplayMode mode, RgbColor rgb, SceneMode scene, string fieldDataUrl)
    {
        _ghostConfigured = true;
        _ghostMode = mode;
        _ghostRgb = rgb;
        _ghostScene = scene;
        _ghostFieldDataUrl = fieldDataUrl ?? "";

        if (!_disposed && IsReady && _core != null)
        {
            _ = ExecuteScriptAsync(WebScripts.GhostApplyJs(
                ToJsGhostMode(mode),
                rgb.R,
                rgb.G,
                rgb.B,
                (int)scene,
                _ghostFieldDataUrl));
        }
    }

    public void ApplySmartFocus(bool enabled, SceneMode scene)
    {
        _focusConfigured = true;
        _focusEnabled = enabled;
        _focusScene = scene;

        if (!_disposed && IsReady && _core != null)
        {
            _ = ExecuteScriptAsync(WebScripts.FocusApplyJs(enabled, (int)scene));
        }
    }

    public void ApplyNovelStyle(bool isDark, bool logStyle)
    {
        _novelStyleConfigured = true;
        _novelIsDark = isDark;
        _novelLogStyle = logStyle;

        if (!_disposed && IsReady && _core != null)
        {
            _ = ExecuteScriptAsync(WebScripts.NovelStyleJs(isDark, logStyle));
        }
    }

    public void SetLanguage(string lang)
    {
        _language = string.IsNullOrWhiteSpace(lang) ? "" : lang.Trim();
        if (_language.Length == 0)
        {
            return;
        }
        if (!_disposed && IsReady && _core != null)
        {
            _ = ExecuteScriptAsync(WebScripts.SetLangJs(_language));
        }
    }

    public void TogglePlayPause()
    {
        if (!_disposed && IsReady && _core != null)
        {
            _ = ExecuteScriptAsync(WebScripts.PlayPauseJs);
        }
    }

    public void StepMedia(bool forward, SceneMode scene)
    {
        if (!_disposed && IsReady && _core != null)
        {
            _ = ExecuteScriptAsync(WebScripts.StepMediaJs(forward, (int)scene));
        }
    }

    public void Scroll(double fraction)
    {
        if (!_disposed && IsReady && _core != null)
        {
            _ = ExecuteScriptAsync(WebScripts.ScrollJs(fraction));
        }
    }

    public async Task ClearCookiesAndCacheAsync()
    {
        if (_disposed)
        {
            return;
        }

        CoreWebView2? core = _core;
        if (core == null || !IsReady)
        {
            return;
        }

        try
        {
            if (_root.IsHandleCreated && _root.InvokeRequired)
            {
                var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _root.BeginInvoke(new Action(async () =>
                {
                    try
                    {
                        await ClearCookiesAndCacheAsync().ConfigureAwait(false);
                        tcs.TrySetResult(true);
                    }
                    catch
                    {
                        tcs.TrySetResult(false);
                    }
                }));
                await tcs.Task.ConfigureAwait(false);
                return;
            }

            await core.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.AllProfile);
        }
        catch
        {
            // Clearing browsing data is best effort.
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        IsReady = false;

        try
        {
            CoreWebView2? core = _core;
            if (core != null)
            {
                core.WebMessageReceived -= OnWebMessageReceived;
                core.NavigationStarting -= OnNavigationStarting;
                core.NavigationCompleted -= OnNavigationCompleted;
                core.DocumentTitleChanged -= OnDocumentTitleChanged;
                core.NewWindowRequested -= OnNewWindowRequested;
                core.WebResourceRequested -= OnWebResourceRequested;
            }
        }
        catch
        {
            // Ignore races while disposing.
        }

        _core = null;
        _environment = null;
        try
        {
            _webView.Dispose();
        }
        catch
        {
            // Ignore disposal races.
        }
        try
        {
            _root.Dispose();
        }
        catch
        {
            // Ignore disposal races.
        }
        GC.SuppressFinalize(this);
    }

    // Maps the public DisplayMode enum order (Original=0, Gray=1, Sketch=2, Mimic=3)
    // to the injected JS __stealthGhost convention (0=Original, 1=Sketch/line-art, 2=Gray).
    private static int ToJsGhostMode(DisplayMode mode) => mode switch
    {
        DisplayMode.Sketch => 1,
        DisplayMode.Gray => 2,
        DisplayMode.Mimic => 1,
        _ => 0
    };

    private static bool IsNovelPage(string? url)
    {
        return !string.IsNullOrEmpty(url) &&
               url!.StartsWith(NovelPageUrl, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task InjectScriptAsync(CoreWebView2 core, string? script)
    {
        if (string.IsNullOrWhiteSpace(script))
        {
            return;
        }
        try
        {
            await core.AddScriptToExecuteOnDocumentCreatedAsync(script);
        }
        catch
        {
            // One failing injected script should not abort WebView2 initialization.
        }
    }

    private void ClearPendingSource()
    {
        _pendingNovelTitle = "";
        _pendingNovelContent = null;
        _pendingVideoUrl = "";
        _pendingVideoTitle = "";
        _mediaFilePath = "";
        _mediaFileName = "";
        _mediaContentType = "application/octet-stream";
    }

    private void RaiseNavigationFailed(string message)
    {
        try
        {
            NavigationFailed?.Invoke(message);
        }
        catch
        {
            // Never let a subscriber exception escape WebViewHost.
        }
    }

    private async void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            CoreWebView2? core = _core;
            if (core == null)
            {
                return;
            }

            try
            {
                string source = core.Source;
                if (!string.IsNullOrEmpty(source))
                {
                    CurrentUrl = source;
                }
                string docTitle = core.DocumentTitle;
                if (!string.IsNullOrEmpty(docTitle))
                {
                    CurrentTitle = docTitle;
                }
            }
            catch
            {
                // Keep last known URL / title if the core is tearing down.
            }

            if (!e.IsSuccess)
            {
                DiagLog.Warn($"NavigationCompleted failed url={CurrentUrl} status={e.WebErrorStatus}");
                if (e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled)
                {
                    return;
                }
                RaiseNavigationFailed("Navigation failed: " + e.WebErrorStatus);
                return;
            }
            DiagLog.Info($"NavigationCompleted ok url={CurrentUrl} title={CurrentTitle}");

            string url = CurrentUrl;

            string? pendingNovel = _pendingNovelContent;
            if (IsNovelPage(url) && pendingNovel != null)
            {
                await ExecuteScriptAsync(WebScripts.NovelInjectJs(_pendingNovelTitle, pendingNovel));
            }

            if (IsNovelPage(url) && (_novelStyleConfigured || _pendingNovelContent != null))
            {
                await ExecuteScriptAsync(WebScripts.NovelStyleJs(_novelIsDark, _novelLogStyle));
            }

            await ExecuteScriptAsync(WebScripts.MutedSyncJs(_muted));

            if (_ghostConfigured)
            {
                await ExecuteScriptAsync(WebScripts.GhostApplyJs(
                    ToJsGhostMode(_ghostMode),
                    _ghostRgb.R,
                    _ghostRgb.G,
                    _ghostRgb.B,
                    (int)_ghostScene,
                    _ghostFieldDataUrl));
            }

            if (_focusConfigured)
            {
                await ExecuteScriptAsync(WebScripts.FocusApplyJs(_focusEnabled, (int)_focusScene));
            }

            if (_language.Length > 0)
            {
                await ExecuteScriptAsync(WebScripts.SetLangJs(_language));
            }

            string title = CurrentTitle;
            if (string.IsNullOrEmpty(title) && IsNovelPage(url))
            {
                title = _pendingNovelTitle;
            }
            try
            {
                NavigationCompleted?.Invoke(url, title);
            }
            catch
            {
                // Never let a subscriber exception escape the WebView2 event pump.
            }
        }
        catch
        {
            // Navigation completion handling is best effort.
        }
    }

    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (_disposed)
        {
            return;
        }
        try
        {
            string uri = e.Uri;
            if (!string.IsNullOrEmpty(uri))
            {
                CurrentUrl = uri;
                DiagLog.Info($"NavigationStarting url={uri}");
            }
        }
        catch
        {
            // Ignore transient navigation args failures.
        }
    }

    private void OnDocumentTitleChanged(object? sender, object e)
    {
        if (_disposed)
        {
            return;
        }
        try
        {
            string title = _core?.DocumentTitle ?? "";
            if (title.Length > 0)
            {
                CurrentTitle = title;
            }
        }
        catch
        {
            // Ignore transient title read failures.
        }
    }

    private void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }
        try
        {
            string uri = e.Uri ?? "";
            if (Uri.TryCreate(uri, UriKind.Absolute, out Uri? parsed) &&
                (string.Equals(parsed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
            {
                e.Handled = true;
                NavigateUrl(parsed.AbsoluteUri);
            }
            else
            {
                // Match the macOS port: block unsupported popups instead of spawning new windows.
                e.Handled = true;
            }
        }
        catch
        {
            // Ignore new-window handling failures.
        }
    }

    private void OnWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }
        try
        {
            string uri = e.Request.Uri ?? "";
            if (!Uri.TryCreate(uri, UriKind.Absolute, out Uri? requestUri) ||
                !string.Equals(requestUri.Host, MediaHostName, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            CoreWebView2Environment? environment = _environment;
            if (environment == null)
            {
                return;
            }

            string path = Uri.UnescapeDataString(requestUri.AbsolutePath.TrimStart('/'));

            if (string.Equals(path, "__lazyscout_player.html", StringComparison.OrdinalIgnoreCase))
            {
                string html = WebScripts.BuildLocalVideoHtml(_pendingVideoUrl, _pendingVideoTitle);
                byte[] bytes = Encoding.UTF8.GetBytes(html);
                var htmlStream = new MemoryStream(bytes, writable: false);
                e.Response = environment.CreateWebResourceResponse(
                    htmlStream,
                    200,
                    "OK",
                    "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store");
                return;
            }

            if (_mediaFileName.Length == 0 ||
                _mediaFilePath.Length == 0 ||
                !string.Equals(path, _mediaFileName, StringComparison.OrdinalIgnoreCase) ||
                !File.Exists(_mediaFilePath))
            {
                e.Response = environment.CreateWebResourceResponse(
                    new MemoryStream(Array.Empty<byte>()),
                    404,
                    "Not Found",
                    "Content-Type: text/plain; charset=utf-8");
                return;
            }

            ServeMediaFile(e, environment, _mediaFilePath, _mediaContentType);
        }
        catch
        {
            // Fall back to the default response on failure.
        }
    }

    private static void ServeMediaFile(
        CoreWebView2WebResourceRequestedEventArgs e,
        CoreWebView2Environment environment,
        string filePath,
        string contentType)
    {
        long total = new FileInfo(filePath).Length;
        long start = 0;
        long end = total > 0 ? total - 1 : 0;
        bool partial = false;

        string rangeHeader = "";
        try
        {
            rangeHeader = e.Request.Headers.GetHeader("Range") ?? "";
        }
        catch
        {
            rangeHeader = "";
        }
        rangeHeader = rangeHeader.Trim();

        if (total > 0 && rangeHeader.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
        {
            string spec = rangeHeader.Substring(6).Split(',')[0].Trim();
            int dash = spec.IndexOf('-');
            if (dash >= 0)
            {
                string startText = spec.Substring(0, dash).Trim();
                string endText = spec.Substring(dash + 1).Trim();
                bool parsed = false;

                if (startText.Length == 0)
                {
                    if (long.TryParse(endText, NumberStyles.None, CultureInfo.InvariantCulture, out long suffix) &&
                        suffix > 0)
                    {
                        start = Math.Max(0, total - suffix);
                        end = total - 1;
                        partial = true;
                        parsed = true;
                    }
                }
                else if (long.TryParse(startText, NumberStyles.None, CultureInfo.InvariantCulture, out long requestedStart) &&
                         requestedStart >= 0 && requestedStart < total)
                {
                    start = requestedStart;
                    end = total - 1;
                    if (endText.Length > 0 &&
                        long.TryParse(endText, NumberStyles.None, CultureInfo.InvariantCulture, out long requestedEnd) &&
                        requestedEnd >= start && requestedEnd < end)
                    {
                        end = requestedEnd;
                    }
                    partial = true;
                    parsed = true;
                }

                if (!parsed)
                {
                    e.Response = environment.CreateWebResourceResponse(
                        new MemoryStream(Array.Empty<byte>()),
                        416,
                        "Range Not Satisfiable",
                        "Content-Range: bytes */" + total.ToString(CultureInfo.InvariantCulture) +
                        "\r\nAccept-Ranges: bytes");
                    return;
                }
            }
        }

        long length = partial ? end - start + 1 : total;
        var fileStream = new FileStream(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        var responseStream = new ResponseStream(fileStream, start, length);

        var headers = new StringBuilder();
        headers.Append("Content-Type: ").Append(contentType);
        headers.Append("\r\nAccept-Ranges: bytes");
        headers.Append("\r\nContent-Length: ").Append(length.ToString(CultureInfo.InvariantCulture));
        if (partial)
        {
            headers.Append("\r\nContent-Range: bytes ")
                .Append(start.ToString(CultureInfo.InvariantCulture))
                .Append('-')
                .Append(end.ToString(CultureInfo.InvariantCulture))
                .Append('/')
                .Append(total.ToString(CultureInfo.InvariantCulture));
            e.Response = environment.CreateWebResourceResponse(
                responseStream,
                206,
                "Partial Content",
                headers.ToString());
        }
        else
        {
            e.Response = environment.CreateWebResourceResponse(
                responseStream,
                200,
                "OK",
                headers.ToString());
        }
    }

    private static string ContentTypeForFile(string fileName)
    {
        string ext = (Path.GetExtension(fileName) ?? "").ToLowerInvariant();
        return ext switch
        {
            ".mp4" or ".m4v" => "video/mp4",
            ".webm" => "video/webm",
            ".mov" => "video/quicktime",
            ".mkv" => "video/x-matroska",
            ".avi" => "video/x-msvideo",
            ".ogv" or ".ogg" => "video/ogg",
            ".mp3" => "audio/mpeg",
            ".m4a" => "audio/mp4",
            ".wav" => "audio/wav",
            _ => "application/octet-stream"
        };
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        string payload;
        try
        {
            payload = e.WebMessageAsJson;
        }
        catch
        {
            return;
        }
        if (string.IsNullOrEmpty(payload))
        {
            return;
        }

        // window.chrome.webview.postMessage(JSON.stringify(...)) arrives as a JSON-encoded
        // string; unwrap it so subscribers receive the raw JSON envelope { handler, body }.
        string text = payload;
        try
        {
            if (payload.Length >= 2 && payload[0] == '"' && payload[payload.Length - 1] == '"')
            {
                string? unwrapped = JsonSerializer.Deserialize<string>(payload);
                if (unwrapped != null)
                {
                    text = unwrapped;
                }
            }
        }
        catch
        {
            text = payload;
        }

        try
        {
            MessageReceived?.Invoke(text);
        }
        catch
        {
            // Never let a subscriber exception escape the WebView2 event pump.
        }
    }

    private Panel BuildFallbackPanel()
    {
        var panel = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(22, 25, 32),
            Visible = false
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(24),
            BackColor = Color.FromArgb(22, 25, 32)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var title = new Label
        {
            Text = "需要 Microsoft Edge WebView2 运行时 · WebView2 Runtime Required",
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
            AutoSize = true,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, 10)
        };

        _fallbackDetail = new Label
        {
            Text = "",
            ForeColor = Color.FromArgb(214, 220, 230),
            Font = new Font("Segoe UI", 9.5f),
            AutoSize = false,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, 12)
        };

        var link = new LinkLabel
        {
            Text = "Download Microsoft Edge WebView2 Runtime",
            LinkColor = Color.FromArgb(244, 197, 106),
            ActiveLinkColor = Color.White,
            VisitedLinkColor = Color.FromArgb(244, 197, 106),
            Font = new Font("Segoe UI", 9.5f, FontStyle.Underline),
            AutoSize = true,
            Dock = DockStyle.Left,
            Margin = new Padding(0)
        };
        link.LinkClicked += (_, _) => OpenWebView2Download();

        layout.Controls.Add(title, 0, 0);
        layout.Controls.Add(_fallbackDetail, 0, 1);
        layout.Controls.Add(link, 0, 2);
        panel.Controls.Add(layout);
        return panel;
    }

    private static string BuildRuntimeMissingMessage(string? detail)
    {
        var sb = new StringBuilder();
        sb.AppendLine("LazyScout 需要 Microsoft Edge WebView2 运行时来显示网页与小说。");
        sb.AppendLine("LazyScout requires the Microsoft Edge WebView2 Runtime to render web pages and novels.");
        sb.AppendLine();
        sb.AppendLine("请安装 Evergreen WebView2 Runtime 后重新启动 LazyScout。");
        sb.AppendLine("Install the Evergreen WebView2 Runtime, then restart LazyScout.");
        if (!string.IsNullOrWhiteSpace(detail))
        {
            sb.AppendLine();
            sb.Append("Details: ").Append(detail);
        }
        return sb.ToString().TrimEnd();
    }

    private static void OpenWebView2Download()
    {
        try
        {
            Process.Start(new ProcessStartInfo(WebView2DownloadUrl)
            {
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore shell-open failures.
        }
    }

    private void ShowFallback(string detail)
    {
        DiagLog.Warn($"Showing WebView2 fallback panel: {detail}");
        IsReady = false;
        void Apply()
        {
            try
            {
                if (_fallbackDetail != null)
                {
                    _fallbackDetail.Text = detail;
                }
                _webView.Visible = false;
                _fallback.Visible = true;
                _fallback.BringToFront();
            }
            catch
            {
                // Fallback UI is best effort.
            }
        }

        try
        {
            if (_root.IsHandleCreated && _root.InvokeRequired)
            {
                _root.BeginInvoke(new Action(Apply));
            }
            else
            {
                Apply();
            }
        }
        catch
        {
            // Ignore UI marshaling failures during shutdown.
        }
    }

    /// <summary>
    /// Bounded, read-only view over a file slice for HTTP 206 responses. WebView2 reads
    /// response streams asynchronously and does not dispose them, so the underlying
    /// file is closed as soon as the stream reaches EOF.
    /// </summary>
    private sealed class ResponseStream : Stream
    {
        private readonly Stream _inner;
        private readonly long _length;
        private long _position;
        private bool _closed;
        private bool _disposed;

        public ResponseStream(Stream inner, long start, long length)
        {
            _inner = inner;
            _length = length < 0 ? 0 : length;
            _position = 0;
            if (inner.CanSeek)
            {
                inner.Seek(start, SeekOrigin.Begin);
            }
        }

        public override bool CanRead => !_disposed;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length => _length;

        public override long Position
        {
            get => _position;
            set => Seek(value, SeekOrigin.Begin);
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_disposed || _closed || count <= 0)
            {
                return 0;
            }

            long remaining = _length - _position;
            if (remaining <= 0)
            {
                CloseInner();
                return 0;
            }
            if (count > remaining)
            {
                count = (int)remaining;
            }

            int read = _inner.Read(buffer, offset, count);
            _position += read;
            if (read <= 0)
            {
                CloseInner();
            }
            return read;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            long target;
            switch (origin)
            {
                case SeekOrigin.Begin:
                    target = offset;
                    break;
                case SeekOrigin.Current:
                    target = _position + offset;
                    break;
                case SeekOrigin.End:
                    target = _length + offset;
                    break;
                default:
                    target = 0;
                    break;
            }
            if (target < 0)
            {
                target = 0;
            }
            if (target > _length)
            {
                target = _length;
            }
            _position = target;
            if (!_closed && _inner.CanSeek)
            {
                _inner.Seek(target, SeekOrigin.Begin);
            }
            return _position;
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }

        protected override void Dispose(bool disposing)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            if (disposing)
            {
                CloseInner();
            }
            base.Dispose(disposing);
        }

        private void CloseInner()
        {
            if (_closed)
            {
                return;
            }
            _closed = true;
            try
            {
                _inner.Dispose();
            }
            catch
            {
                // Ignore underlying stream disposal failures.
            }
        }
    }
}
