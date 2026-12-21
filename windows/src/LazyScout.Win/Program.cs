using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using LazyScout.Core;

namespace LazyScout.Win;

internal static class Program
{
    private const string SingleInstanceMutexName = @"Local\LazyScout.Windows.SingleInstance";
    private const int AttachParentProcess = -1;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(int dwProcessId);

    [STAThread]
    private static int Main(string[] args)
    {
        bool selfTest = args != null && args.Any(a => string.Equals(a, "--selftest", StringComparison.OrdinalIgnoreCase));

        try
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        }
        catch
        {
            // Older runtimes: ignore and continue with the default DPI mode.
        }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        if (selfTest)
        {
            return RunSelfTest();
        }

        using Mutex mutex = new Mutex(true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            return 0;
        }

        MainController? controller = null;
        try
        {
            // Ensure awaits inside MainController/WebViewHost resume on the WinForms UI thread
            // even before Application.Run installs its own synchronization context.
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            controller = new MainController();
            controller.Start();
            Application.Run();
            return 0;
        }
        catch (Exception ex)
        {
            try
            {
                MessageBox.Show(
                    "LazyScout failed to start:\r\n" + ex.Message,
                    "LazyScout",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
            catch
            {
                // Nothing else we can do.
            }
            return 1;
        }
        finally
        {
            try
            {
                controller?.Dispose();
            }
            catch
            {
                // Ignore shutdown races.
            }
            GC.KeepAlive(mutex);
        }
    }

    // ---------------------------------------------------------------- --selftest

    private static int RunSelfTest()
    {
        AttachParentConsoleIfNeeded();

        int passed = 0;
        int failed = 0;

        void Check(string name, Func<bool> test)
        {
            try
            {
                bool ok = test();
                if (ok)
                {
                    passed++;
                    Console.WriteLine($"PASS  {name}");
                }
                else
                {
                    failed++;
                    Console.WriteLine($"FAIL  {name}");
                }
            }
            catch (Exception ex)
            {
                failed++;
                Console.WriteLine($"FAIL  {name}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        Check("appstate.defaults", () =>
        {
            var state = new AppState();
            if (state.SceneModeRaw != 1 || state.DisplayModeRaw != 2) return false;
            if (Math.Abs(state.Opacity - AppConstants.DefaultOpacity) > 1e-9) return false;
            if (!state.ClickThrough || state.LoginMode) return false;
            if (!state.Muted || !state.SmartFocus || !state.AutoFitAspect || !state.ScreenShareHidden) return false;
            if (state.EdgeDockSide != "right" || state.Language != "zh" || state.IsEnglish) return false;
            if (state.Scene != SceneMode.ShortVideo || state.Display != DisplayMode.Sketch) return false;
            if (state.SavedMarks == null || state.Scenes == null) return false;
            state.Language = "en";
            if (!state.IsEnglish) return false;
            state.Scene = SceneMode.Video;
            if (state.Scene != SceneMode.Video) return false;
            state.Display = DisplayMode.Mimic;
            if (state.Display != DisplayMode.Mimic) return false;
            return true;
        });

        Check("savedmark.model", () =>
        {
            var mark = new SavedMark();
            if (mark.Target != "" || mark.Title != "" || mark.Badge != "") return false;
            if (mark.SourceKind != "web" || mark.SceneMode != 1) return false;
            var custom = new SavedMark
            {
                Target = "https://example.com/a",
                Title = "Example",
                Badge = "E",
                SourceKind = "video",
                SceneMode = 2
            };
            if (custom.Target != "https://example.com/a" || custom.SourceKind != "video" || custom.SceneMode != 2) return false;
            string badge = AppState.MakeMarkBadge("www.example.com");
            if (string.IsNullOrWhiteSpace(badge)) return false;
            return true;
        });

        Check("appstate.marks", () =>
        {
            var state = new AppState();
            state.SavedMarks.Clear();
            var first = state.UpsertMark("https://example.com/a", "Example A", "web", 1);
            if (first.Updated) return false;
            if (first.Mark == null || first.Mark.Target != "https://example.com/a") return false;
            if (string.IsNullOrWhiteSpace(first.Mark.Badge)) return false;
            var second = state.UpsertMark("https://example.com/a", "Example A2", "web", 2);
            if (!second.Updated || state.SavedMarks.Count != 1) return false;
            state.UpsertMark("https://example.com/b", "Example B", "web", 1);
            if (state.SavedMarks.Count != 2 || state.VisibleMarks().Count != 2) return false;
            if (!state.RemoveMarkAt(0)) return false;
            if (state.SavedMarks.Count != 1) return false;
            if (state.RemoveMarkAt(99)) return false;
            return true;
        });

        Check("appstate.scene_snapshot", () =>
        {
            var state = new AppState();
            state.PersistSceneSnapshot(SceneMode.Video, new RectD(10, 20, 400, 300));
            SceneSnapshot? snap = state.GetSceneSnapshot(SceneMode.Video);
            if (snap == null || snap.Frame == null) return false;
            RectD frame = snap.Frame.Value;
            if (Math.Abs(frame.X - 10) > 1e-6 || Math.Abs(frame.Y - 20) > 1e-6) return false;
            if (Math.Abs(frame.Width - 400) > 1e-6 || Math.Abs(frame.Height - 300) > 1e-6) return false;
            snap.Opacity = 0.45;
            snap.DisplayMode = 1;
            SceneSnapshot? again = state.GetSceneSnapshot(SceneMode.Video);
            if (again == null || again.Opacity == null || Math.Abs(again.Opacity.Value - 0.45) > 1e-6) return false;
            if (again.DisplayMode != 1) return false;
            if (state.GetSceneSnapshot(SceneMode.News) != null) return false;
            return true;
        });

        Check("appstate.save_load", () =>
        {
            string tempPath = Path.Combine(
                Path.GetTempPath(),
                "lazyscout_selftest_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                var state = new AppState
                {
                    Language = "en",
                    Opacity = 0.55,
                    EdgeDockSide = "left",
                    ClickThrough = false,
                    Muted = false,
                    SmartFocus = false,
                    AutoFitAspect = false,
                    ScreenShareHidden = false,
                    MimicHasSample = true,
                    MimicBgHex = "#112233",
                    MimicLineR = 0.2,
                    MimicLineG = 0.3,
                    MimicLineB = 0.4,
                    SuppressMimicCaptureNotice = true,
                    LastSource = "https://example.com/z",
                    LastSourceKind = "web"
                };
                state.Scene = SceneMode.Novel;
                state.Display = DisplayMode.Gray;
                state.PersistSceneSnapshot(SceneMode.Novel, new RectD(5, 6, 420, 260));
                state.UpsertMark("https://example.com/x", "Example X", "web", 3);
                state.SaveToFile(tempPath);
                if (!File.Exists(tempPath)) return false;

                AppState loaded = AppState.LoadFromFile(tempPath);
                if (loaded == null) return false;
                if (loaded.Language != "en" || loaded.IsEnglish != true) return false;
                if (Math.Abs(loaded.Opacity - 0.55) > 1e-6) return false;
                if (loaded.EdgeDockSide != "left" || loaded.ClickThrough || loaded.Muted) return false;
                if (loaded.SmartFocus || loaded.AutoFitAspect || loaded.ScreenShareHidden) return false;
                if (loaded.Scene != SceneMode.Novel || loaded.Display != DisplayMode.Gray) return false;
                if (!loaded.MimicHasSample || loaded.MimicBgHex != "#112233") return false;
                if (Math.Abs(loaded.MimicLineR - 0.2) > 1e-6 || Math.Abs(loaded.MimicLineB - 0.4) > 1e-6) return false;
                if (!loaded.SuppressMimicCaptureNotice) return false;
                if (loaded.LastSourceKind != "web" || loaded.LastSource != "https://example.com/z") return false;
                if (loaded.SavedMarks.Count != 1 || loaded.SavedMarks[0].Target != "https://example.com/x") return false;
                SceneSnapshot? snap = loaded.GetSceneSnapshot(SceneMode.Novel);
                if (snap == null || snap.Frame == null) return false;
                if (Math.Abs(snap.Frame.Value.Width - 420) > 1e-6) return false;

                // A missing config file must fall back to defaults instead of throwing.
                string missingPath = Path.Combine(
                    Path.GetTempPath(),
                    "lazyscout_selftest_missing_" + Guid.NewGuid().ToString("N") + ".json");
                AppState fallback = AppState.LoadFromFile(missingPath);
                if (fallback == null) return false;
                if (fallback.SavedMarks == null || fallback.Scenes == null) return false;
                return true;
            }
            finally
            {
                try
                {
                    if (File.Exists(tempPath)) File.Delete(tempPath);
                }
                catch
                {
                    // Best-effort cleanup.
                }
            }
        });

        Check("mimic.sample_rgb", () =>
        {
            MimicSampleResult light = MimicColor.ComputeMimicLineRgb(240, 240, 240);
            if (light.IsDarkBg) return false;
            if (light.R < 0 || light.R > 1 || light.G < 0 || light.G > 1 || light.B < 0 || light.B > 1) return false;
            if (!light.BgHex.StartsWith("#", StringComparison.Ordinal) || light.BgHex.Length != 7) return false;
            if (!light.LineHex.StartsWith("#", StringComparison.Ordinal) || light.LineHex.Length != 7) return false;
            double lightLum = 0.2126 * light.R + 0.7152 * light.G + 0.0722 * light.B;
            if (lightLum >= 0.5) return false;

            MimicSampleResult dark = MimicColor.ComputeMimicLineRgb(12, 12, 12);
            if (!dark.IsDarkBg) return false;
            double darkLum = 0.2126 * dark.R + 0.7152 * dark.G + 0.0722 * dark.B;
            if (darkLum <= 0.5) return false;

            MimicSampleResult color = MimicColor.ComputeMimicLineRgb(30, 90, 200);
            if (!color.IsDarkBg || color.B < 0 || color.B > 1) return false;
            return true;
        });

        Check("mimic.field_png", () =>
        {
            const int width = 32;
            const int height = 20;
            var pixels = new byte[width * height * 4];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int o = (y * width + x) * 4;
                    bool left = x < width / 2;
                    pixels[o] = left ? (byte)20 : (byte)235;
                    pixels[o + 1] = left ? (byte)22 : (byte)238;
                    pixels[o + 2] = left ? (byte)26 : (byte)242;
                    pixels[o + 3] = 255;
                }
            }
            var image = new RgbaImage(width, height, pixels);
            if (image.Width != width || image.Height != height || image.Pixels.Length != pixels.Length) return false;

            MimicFieldResult? field = MimicColor.BuildMimicField(image);
            if (field == null) return false;
            if (field.Width != MimicColor.FieldWidth || field.Height != MimicColor.FieldHeight) return false;
            if (string.IsNullOrEmpty(field.PngDataUrl)) return false;
            const string prefix = "data:image/png;base64,";
            if (!field.PngDataUrl.StartsWith(prefix, StringComparison.Ordinal)) return false;
            if (field.MeanLineRgb.R < 0 || field.MeanLineRgb.R > 1) return false;
            if (!field.SummaryHex.StartsWith("#", StringComparison.Ordinal)) return false;
            byte[] png = Convert.FromBase64String(field.PngDataUrl.Substring(prefix.Length));
            if (png.Length < 8 || png[0] != 0x89 || png[1] != 0x50 || png[2] != 0x4E || png[3] != 0x47) return false;

            byte[] encoded = MimicColor.EncodePngRgba(
                2,
                2,
                new byte[]
                {
                    255, 0, 0, 255,
                    0, 255, 0, 255,
                    0, 0, 255, 255,
                    255, 255, 255, 255
                });
            if (encoded == null || encoded.Length < 8) return false;
            if (encoded[0] != 0x89 || encoded[1] != 0x50 || encoded[2] != 0x4E || encoded[3] != 0x47) return false;
            return true;
        });

        Check("aspect_fit", () =>
        {
            var visible = new RectD(0, 0, 1920, 1040);
            RectD landscape = AspectFit.ComputeFittedFrame(new RectD(200, 150, 380, 644), 16.0 / 9.0, visible);
            if (!IsFiniteRect(landscape)) return false;
            if (landscape.Width < 220 - 1e-6 || landscape.Height < 180 - 1e-6) return false;
            if (landscape.X < -1e-6 || landscape.Y < -1e-6) return false;
            if (landscape.X + landscape.Width > 1920 + 1e-6 || landscape.Y + landscape.Height > 1040 + 1e-6) return false;
            double landscapeRatio = landscape.Width / landscape.Height;
            if (Math.Abs(landscapeRatio - 16.0 / 9.0) > 0.15) return false;

            RectD portrait = AspectFit.ComputeFittedFrame(new RectD(100, 100, 380, 644), 9.0 / 16.0, visible);
            if (!IsFiniteRect(portrait)) return false;
            if (portrait.Width < 220 - 1e-6 || portrait.Height < 180 - 1e-6) return false;
            if (portrait.X < -1e-6 || portrait.Y < -1e-6) return false;
            if (portrait.X + portrait.Width > 1920 + 1e-6 || portrait.Y + portrait.Height > 1040 + 1e-6) return false;
            double portraitRatio = portrait.Width / portrait.Height;
            if (Math.Abs(portraitRatio - 9.0 / 16.0) > 0.15) return false;
            return true;
        });

        Check("web_scripts", () =>
        {
            if (string.IsNullOrWhiteSpace(WebScripts.MuteScript)) return false;
            if (string.IsNullOrWhiteSpace(WebScripts.GhostScript)) return false;
            if (string.IsNullOrWhiteSpace(WebScripts.FocusScript)) return false;
            if (string.IsNullOrWhiteSpace(WebScripts.PlayPauseJs)) return false;
            if (!WebScripts.MuteScript.Contains("__stealthMuted", StringComparison.Ordinal)) return false;
            if (!WebScripts.GhostScript.Contains("__stealthGhost", StringComparison.Ordinal)) return false;
            if (!WebScripts.GhostScript.Contains("feConvolveMatrix", StringComparison.Ordinal)) return false;
            if (!WebScripts.FocusScript.Contains("__stealthFocus", StringComparison.Ordinal)) return false;

            string ghostJs = WebScripts.GhostApplyJs(1, 0.2, 0.3, 0.4, 2);
            if (!ghostJs.Contains("__stealthGhost", StringComparison.Ordinal)) return false;
            string focusJs = WebScripts.FocusApplyJs(true, 2);
            if (!focusJs.Contains("__stealthFocus", StringComparison.Ordinal)) return false;
            string novelStyleJs = WebScripts.NovelStyleJs(true, true);
            if (!novelStyleJs.Contains("__stealthNovelStyle", StringComparison.Ordinal)) return false;
            string novelInjectJs = WebScripts.NovelInjectJs("Title", "Body");
            if (!novelInjectJs.Contains("__stealthNovelLoad", StringComparison.Ordinal)) return false;
            string mutedJs = WebScripts.MutedSyncJs(true);
            if (!mutedJs.Contains("__stealthMuted", StringComparison.Ordinal)) return false;
            string langJs = WebScripts.SetLangJs("en");
            if (!langJs.Contains("__stealthSetLang", StringComparison.Ordinal)) return false;
            string stepJs = WebScripts.StepMediaJs(true, 1);
            if (string.IsNullOrWhiteSpace(stepJs)) return false;
            string scrollJs = WebScripts.ScrollJs(0.5);
            if (!scrollJs.Contains("scroll", StringComparison.OrdinalIgnoreCase)) return false;
            string videoHtml = WebScripts.BuildLocalVideoHtml("file:///C:/video/sample.mp4", "Sample");
            if (!videoHtml.Contains("<video", StringComparison.OrdinalIgnoreCase)) return false;
            string literal = WebScripts.JsonLiteral("a\"b\\c");
            if (string.IsNullOrEmpty(literal) || !literal.Contains("\\\"", StringComparison.Ordinal)) return false;
            return true;
        });

        Check("novel_encoding", () =>
        {
            byte[] utf8 = Encoding.UTF8.GetBytes("你好 abc");
            if (NovelEncoding.DecodeTextFile(utf8) != "你好 abc") return false;
            byte[] bom = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(utf8).ToArray();
            if (NovelEncoding.DecodeTextFile(bom) != "你好 abc") return false;
            byte[] gb18030 = new byte[] { 0xD6, 0xD0, 0xCE, 0xC4 };
            if (NovelEncoding.DecodeTextFile(gb18030) != "中文") return false;
            return true;
        });

        Check("forms.overlay", () =>
        {
            using var overlay = new OverlayForm();
            if (overlay.FormBorderStyle != FormBorderStyle.None) return false;
            if (overlay.ShowInTaskbar || !overlay.TopMost) return false;
            overlay.ApplyProtection(true);
            overlay.ApplyProtection(false);
            overlay.ApplyClickThrough(true, false);
            if (overlay.IsInteractive) return false;
            overlay.ApplyClickThrough(false, false);
            if (!overlay.IsInteractive) return false;
            overlay.ApplyClickThrough(false, true);
            if (!overlay.LoginMode) return false;
            overlay.ApplyOpacityLevel(AppConstants.DefaultOpacity);
            if (Math.Abs(overlay.OpacityLevel - AppConstants.DefaultOpacity) > 1e-6) return false;
            using var host = new Panel();
            overlay.AttachContent(host);
            if (host.Dock != DockStyle.Fill) return false;
            return true;
        });

        Check("forms.edge_dock", () =>
        {
            using var dock = new EdgeDockForm();
            if (dock.FormBorderStyle != FormBorderStyle.None) return false;
            if (dock.ShowInTaskbar || !dock.TopMost) return false;
            if (dock.BackColor != dock.TransparencyKey) return false;
            dock.ApplyProtection(true);
            dock.UpdateAnchor(new Rectangle(400, 100, 380, 644), "right");
            dock.UpdateAnchor(new Rectangle(400, 100, 380, 644), "left");
            dock.SetState(new DockState { Side = "right", IsEnglish = true, Marks = Array.Empty<SavedMark>() });
            dock.CollapseAll();
            return true;
        });

        Check("forms.hud", () =>
        {
            using var hud = new HudForm();
            if (hud.FormBorderStyle != FormBorderStyle.None) return false;
            if (hud.ShowInTaskbar || !hud.TopMost) return false;
            hud.ApplyProtection(true);
            hud.HideHud();
            return true;
        });

        Console.WriteLine($"SELFTEST {(failed == 0 ? "PASS" : "FAIL")}: {passed} passed, {failed} failed");
        try
        {
            Console.Out.Flush();
        }
        catch
        {
            // Ignore.
        }
        return failed == 0 ? 0 : 1;
    }

    private static bool IsFiniteRect(RectD rect)
    {
        return double.IsFinite(rect.X) && double.IsFinite(rect.Y)
            && double.IsFinite(rect.Width) && double.IsFinite(rect.Height);
    }

    private static void AttachParentConsoleIfNeeded()
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            AttachConsole(AttachParentProcess);
        }
        catch
        {
            // No parent console (for example when launched from Explorer): stdout still works when redirected.
        }
    }
}
