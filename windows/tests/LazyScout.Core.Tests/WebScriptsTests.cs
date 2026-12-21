using System.Text.Json;
using Xunit;

namespace LazyScout.Core.Tests;

public class WebScriptsTests
{
    [Fact]
    public void CoreScripts_ArePresentAndNonEmpty()
    {
        Assert.False(string.IsNullOrWhiteSpace(WebScripts.MuteScript));
        Assert.False(string.IsNullOrWhiteSpace(WebScripts.GhostScript));
        Assert.False(string.IsNullOrWhiteSpace(WebScripts.FocusScript));
        Assert.False(string.IsNullOrWhiteSpace(WebScripts.PlayPauseJs));
        Assert.True(WebScripts.MuteScript.Length > 2000);
        Assert.True(WebScripts.GhostScript.Length > 5000);
        Assert.True(WebScripts.FocusScript.Length > 5000);
    }

    [Fact]
    public void MuteScript_ScansShadowDomGuardsEventsAndAutoLiftsVolume()
    {
        string script = WebScripts.MuteScript;
        Assert.Contains("window.__stealthMuted", script);
        Assert.Contains("__stealthApplyMute", script);
        Assert.Contains("__stealthCollectMedia", script);
        Assert.Contains("shadowRoot", script);
        Assert.Contains("querySelectorAll('video,audio')", script);
        Assert.Contains("MutationObserver", script);
        Assert.Contains("__stealthMuteHandled", script);
        Assert.Contains("var applying = 0;", script);
        Assert.Contains("if (!(el.volume > 0))", script);
        Assert.Contains("el.volume = 1.0;", script);
        Assert.Contains("el.muted = false;", script);
        Assert.Contains("addEventListener('play', onMuteEvent, true)", script);
        Assert.Contains("addEventListener('volumechange', onMuteEvent, true)", script);
        Assert.DoesNotContain("sobel", script.ToLowerInvariant());
    }

    [Fact]
    public void GhostScript_UsesThreeStageLaplacianFilterAndSpatialMimicry()
    {
        string script = WebScripts.GhostScript;
        Assert.Contains("<feColorMatrix", script);
        Assert.Contains("0.2126 0.7152 0.0722 0 0", script);
        Assert.Contains("<feConvolveMatrix", script);
        Assert.Contains("order=\"3\"", script);
        Assert.Contains("kernelMatrix=\"-1 -1 -1 -1 8 -1 -1 -1 -1\"", script);
        Assert.Contains("preserveAlpha=\"true\"", script);
        Assert.Contains("result=\"gray\"", script);
        Assert.Contains("result=\"edges\"", script);
        Assert.Contains("result=\"edgeMask\"", script);
        Assert.Contains("2.4 2.4 2.4 0 0", script);
        Assert.Contains("feImage", script);
        Assert.Contains("feComposite", script);
        Assert.Contains("x=\"0%\"", script);
        Assert.Contains("y=\"0%\"", script);
        Assert.Contains("width=\"100%\"", script);
        Assert.Contains("height=\"100%\"", script);
        Assert.Contains("operator=\"in\"", script);
        Assert.Contains("data:image/", script);
        Assert.Contains("window.__stealthGhost", script);
        Assert.Contains("window.__stealthGhostSync", script);
        Assert.DoesNotContain("sobel", script.ToLowerInvariant());
        int colorMatrixIndex = script.IndexOf("feColorMatrix", StringComparison.Ordinal);
        int convolveIndex = script.IndexOf("feConvolveMatrix", StringComparison.Ordinal);
        Assert.True(colorMatrixIndex >= 0 && convolveIndex > colorMatrixIndex);
    }

    [Fact]
    public void FocusScript_SupportsIframesAncestorCleanupAndGhostSync()
    {
        string script = WebScripts.FocusScript;
        Assert.Contains("window.__stealthFocus", script);
        Assert.Contains("window.__stealthFocus.__installed = true", script);
        Assert.Contains("window.__stealthFocusSubframe", script);
        Assert.Contains("window.__stealthFocusState", script);
        Assert.Contains("window.__stealthGhostSync", script);
        Assert.Contains("document.querySelectorAll('iframe')", script);
        Assert.Contains("data-stealth-focus-target", script);
        Assert.Contains("data-stealth-focus-keep", script);
        Assert.Contains("transform: none !important", script);
        Assert.Contains("filter: none !important", script);
        Assert.Contains("perspective: none !important", script);
        Assert.Contains("contain: none !important", script);
        Assert.Contains("stealth-focus-video", script);
        Assert.Contains("stealth-focus-article", script);
        Assert.DoesNotContain("sobel", script.ToLowerInvariant());
    }

    [Fact]
    public void NoBuilderOrScriptMentionsSobel()
    {
        string combined = string.Join("\n",
            WebScripts.MuteScript,
            WebScripts.GhostScript,
            WebScripts.FocusScript,
            WebScripts.PlayPauseJs,
            WebScripts.MutedSyncJs(true),
            WebScripts.GhostApplyJs(1, 0.1, 0.1, 0.1, 1),
            WebScripts.FocusApplyJs(true, 1),
            WebScripts.NovelStyleJs(false, false),
            WebScripts.NovelInjectJs("t", "x"),
            WebScripts.SetLangJs("zh"),
            WebScripts.StepMediaJs(true, 2),
            WebScripts.ScrollJs(0.8),
            WebScripts.BuildLocalVideoHtml("a", "b"));
        Assert.DoesNotContain("sobel", combined.ToLowerInvariant());
    }

    [Fact]
    public void MutedSyncJs_EmitsFlags()
    {
        string muted = WebScripts.MutedSyncJs(true);
        Assert.Contains("window.__stealthMuted = true;", muted);
        Assert.Contains("window.__stealthApplyMute(true);", muted);
        Assert.Contains("list[i].muted = true;", muted);
        Assert.Contains("return false;", muted);

        string unmuted = WebScripts.MutedSyncJs(false);
        Assert.Contains("window.__stealthMuted = false;", unmuted);
        Assert.Contains("window.__stealthApplyMute(false);", unmuted);
        Assert.Contains("list[i].muted = false;", unmuted);
        Assert.Contains("return true;", unmuted);
    }

    [Fact]
    public void GhostApplyJs_PreservesArgumentOrderAndFormatsChannels()
    {
        string js = WebScripts.GhostApplyJs(1, 0.18, 0.09, 0.3, 3, "data:image/png;base64,AAAA");
        Assert.Contains("window.__stealthGhost(1, 0.180, 3, 0.090, 0.300, \"data:image/png;base64,AAAA\")", js);
        Assert.StartsWith("(function(){", js);
        Assert.EndsWith("})()", js);

        string noField = WebScripts.GhostApplyJs(2, 0.05, 0.05, 0.05, 1);
        Assert.Contains("window.__stealthGhost(2, 0.050, 1, 0.050, 0.050, \"\")", noField);

        string escaped = WebScripts.GhostApplyJs(1, 0.1, 0.1, 0.1, 1, "data:image/png;base64,\"bad\"\\");
        Assert.Contains("\"data:image/png;base64,\\\"bad\\\"\\\\\"", escaped);
        Assert.DoesNotContain("base64,\"bad\"", escaped);
    }

    [Fact]
    public void FocusApplyJs_EmitsBooleanAndScene()
    {
        Assert.Contains("window.__stealthFocus(true, 2)", WebScripts.FocusApplyJs(true, 2));
        Assert.Contains("window.__stealthFocus(false, 4)", WebScripts.FocusApplyJs(false, 4));
        Assert.StartsWith("(function(){", WebScripts.FocusApplyJs(true, 1));
        Assert.EndsWith("})()", WebScripts.FocusApplyJs(true, 1));
    }

    [Fact]
    public void NovelStyleAndInjectJs_EmitExpectedCalls()
    {
        Assert.Equal("window.__stealthNovelStyle && window.__stealthNovelStyle(true, false)", WebScripts.NovelStyleJs(true, false));
        Assert.Equal("window.__stealthNovelStyle && window.__stealthNovelStyle(false, true)", WebScripts.NovelStyleJs(false, true));

        string inject = WebScripts.NovelInjectJs("标题\"一", "第一行\n第二行");
        Assert.Contains("window.__stealthNovelLoad(", inject);
        Assert.Contains("\"标题\\\"一\"", inject);
        Assert.Contains("\"第一行\\n第二行\"", inject);
        Assert.Contains(", 0.000000, false, false);", inject);
        Assert.Contains("typeof window.__stealthNovelLoad !== 'function'", inject);
    }

    [Fact]
    public void SetLangJs_EscapesAndCallsGlobal()
    {
        Assert.Equal("window.__stealthSetLang && window.__stealthSetLang('zh')", WebScripts.SetLangJs("zh"));
        Assert.Contains("'en\\'x'", WebScripts.SetLangJs("en'x"));
        Assert.Contains("'a\\\\b'", WebScripts.SetLangJs("a\\b"));
    }

    [Fact]
    public void PlayPauseJs_HandlesNovelAutoScrollAndVideos()
    {
        string js = WebScripts.PlayPauseJs;
        Assert.Contains("__stealthNovelToggleAutoScroll", js);
        Assert.Contains("document.querySelectorAll('video')", js);
        Assert.Contains("v.paused || v.ended", js);
        Assert.Contains("new KeyboardEvent('keydown', opts)", js);
        Assert.Contains("keyCode: 32", js);
    }

    [Fact]
    public void StepMediaJs_DispatchesByScene()
    {
        string shortNext = WebScripts.StepMediaJs(true, 1);
        Assert.Contains("var key = 'ArrowDown';", shortNext);
        Assert.Contains("var code = 40;", shortNext);
        string shortPrev = WebScripts.StepMediaJs(false, 1);
        Assert.Contains("var key = 'ArrowUp';", shortPrev);
        Assert.Contains("var code = 38;", shortPrev);

        string videoNext = WebScripts.StepMediaJs(true, 2);
        Assert.Contains("var delta = 10.0;", videoNext);
        Assert.Contains("v.currentTime", videoNext);
        string videoPrev = WebScripts.StepMediaJs(false, 2);
        Assert.Contains("var delta = -10.0;", videoPrev);

        string novelNext = WebScripts.StepMediaJs(true, 3);
        Assert.Contains("window.__stealthNovelPage(1)", novelNext);
        Assert.Contains("window.innerHeight * 0.82", novelNext);
        string novelPrev = WebScripts.StepMediaJs(false, 3);
        Assert.Contains("window.__stealthNovelPage(-1)", novelPrev);
        Assert.Contains("window.innerHeight * -0.82", novelPrev);

        string newsNext = WebScripts.StepMediaJs(true, 4);
        Assert.Contains("0.72", newsNext);
        Assert.Contains("behavior: 'smooth'", newsNext);
        string newsPrev = WebScripts.StepMediaJs(false, 4);
        Assert.Contains("-0.72", newsPrev);
    }

    [Fact]
    public void ScrollJs_FormatsFraction()
    {
        Assert.Equal("window.scrollBy({ top: Math.round(window.innerHeight * 0.82), behavior: 'smooth' })", WebScripts.ScrollJs(0.82));
        Assert.Contains("window.innerHeight * -0.72", WebScripts.ScrollJs(-0.72));
        Assert.Contains("window.innerHeight * 0.00", WebScripts.ScrollJs(double.NaN));
        Assert.Contains("window.innerHeight * 1.00", WebScripts.ScrollJs(1.0));
    }

    [Fact]
    public void JsonLiteral_EscapesQuotesBackslashesControlAndLineSeparators()
    {
        Assert.Equal("\"\"", WebScripts.JsonLiteral(""));
        Assert.Equal("\"\"", WebScripts.JsonLiteral(null!));
        Assert.Equal("\"abc\"", WebScripts.JsonLiteral("abc"));
        Assert.Equal("\"中文标题\"", WebScripts.JsonLiteral("中文标题"));

        string raw = "a\"b\\c\nd\te\rf\bg\fh" + (char)1 + "i" + (char)0x2028 + "j" + (char)0x2029 + "k";
        string literal = WebScripts.JsonLiteral(raw);
        Assert.StartsWith("\"", literal);
        Assert.EndsWith("\"", literal);
        Assert.Contains("\\\"", literal);
        Assert.Contains("\\\\", literal);
        Assert.Contains("\\n", literal);
        Assert.Contains("\\t", literal);
        Assert.Contains("\\r", literal);
        Assert.Contains("\\u0001", literal);
        Assert.Contains("\\u2028", literal);
        Assert.Contains("\\u2029", literal);
        Assert.DoesNotContain("\u2028", literal);
        Assert.DoesNotContain("\u2029", literal);

        string? parsed = JsonSerializer.Deserialize<string>(literal);
        Assert.Equal(raw, parsed);

        string injected = WebScripts.JsonLiteral("x\");alert(1);//");
        Assert.Equal("\"x\\\");alert(1);//\"", injected);
        Assert.Equal("x\");alert(1);//", JsonSerializer.Deserialize<string>(injected));
    }

    [Fact]
    public void BuildLocalVideoHtml_ProducesFullViewportVideoAndEscapesInputs()
    {
        string html = WebScripts.BuildLocalVideoHtml("https://lazyscout.local/video.mp4", "My \"Video\" <b>");
        Assert.StartsWith("<!doctype html>", html);
        Assert.Contains("<video", html);
        Assert.Contains("autoplay loop playsinline controls", html);
        Assert.Contains("src=\"https://lazyscout.local/video.mp4\"", html);
        Assert.Contains("background: transparent", html);
        Assert.Contains("background-color: rgba(10, 12, 16, 0)", html);
        Assert.Contains("100vw", html);
        Assert.Contains("100vh", html);
        Assert.Contains("object-fit: contain", html);
        Assert.Contains("My &quot;Video&quot; &lt;b&gt;", html);
        Assert.Contains("<title>My &quot;Video&quot; &lt;b&gt;</title>", html);
        Assert.DoesNotContain("<b>", html);

        string evilUrl = "https://x/v.mp4\" onerror=\"alert(1)\"<script>alert('x')</script>";
        string evilTitle = "\" onmouseover=\"steal()\" <img src=x>";
        string escaped = WebScripts.BuildLocalVideoHtml(evilUrl, evilTitle);
        Assert.DoesNotContain("<script>", escaped);
        Assert.DoesNotContain("<img src=x>", escaped);
        Assert.DoesNotContain("\" onerror=\"", escaped);
        Assert.DoesNotContain("\" onmouseover=\"", escaped);
        Assert.Contains("&quot; onerror=&quot;", escaped);
        Assert.Contains("&lt;script&gt;", escaped);
        Assert.Contains("&lt;img src=x&gt;", escaped);
        Assert.Contains("&#39;", escaped);
        Assert.Contains("autoplay loop playsinline controls", escaped);
    }
}
