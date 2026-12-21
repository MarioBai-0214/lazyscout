using Xunit;

namespace LazyScout.Core.Tests;

public class ModelsTests
{
    [Fact]
    public void Constants_MatchContract()
    {
        Assert.Equal("0.5.2", AppConstants.Version);
        Assert.Equal(12, AppConstants.MaxSavedMarks);
        Assert.Equal(8, AppConstants.EdgeDockMaxVisibleMarks);
        Assert.Equal(0.82, AppConstants.DefaultOpacity);
        Assert.Equal(0.15, AppConstants.MinOpacity);
        Assert.Equal(1.0, AppConstants.MaxOpacity);
        Assert.Equal(380, AppConstants.DefaultWidth);
        Assert.Equal(644, AppConstants.DefaultHeight);
    }

    [Theory]
    [InlineData("www.example.com", "E")]
    [InlineData("  example.com  ", "E")]
    [InlineData("https://github.com/openai", "H")]
    [InlineData("哔哩哔哩", "哔")]
    [InlineData("三体", "三")]
    [InlineData("한글 제목", "한")]
    [InlineData("カタカナ", "カ")]
    [InlineData("123abc", "1")]
    [InlineData("!!!", "★")]
    [InlineData("", "★")]
    [InlineData("   ", "★")]
    [InlineData("WWW.FooBar.com", "F")]
    [InlineData("www.中文网", "中")]
    public void MakeMarkBadge_PicksMinimalBadge(string raw, string expected)
    {
        Assert.Equal(expected, AppState.MakeMarkBadge(raw));
    }

    [Fact]
    public void DefaultFrame_UsesPerSceneSizesAndStaysInsideWorkArea()
    {
        var shortVideo = AppConstants.DefaultFrame(SceneMode.ShortVideo, 1920, 1080);
        Assert.Equal(380, shortVideo.Width);
        Assert.Equal(644, shortVideo.Height);
        Assert.Equal(1920 - 380 - 24, shortVideo.X);
        Assert.Equal(30, shortVideo.Y);

        var video = AppConstants.DefaultFrame(SceneMode.Video, 1920, 1080);
        Assert.Equal(520, video.Width);
        Assert.Equal(293, video.Height);

        var novel = AppConstants.DefaultFrame(SceneMode.Novel, 1920, 1080);
        Assert.Equal(420, novel.Width);
        Assert.Equal(260, novel.Height);

        var news = AppConstants.DefaultFrame(SceneMode.News, 1920, 1080);
        Assert.Equal(460, news.Width);
        Assert.Equal(520, news.Height);

        foreach (var mode in new[] { SceneMode.ShortVideo, SceneMode.Video, SceneMode.Novel, SceneMode.News })
        {
            var frame = AppConstants.DefaultFrame(mode, 1366, 768);
            Assert.True(frame.X >= 0);
            Assert.True(frame.Y >= 0);
            Assert.True(frame.Width <= 1366);
            Assert.True(frame.Height <= 768);
            Assert.True(frame.X + frame.Width <= 1366 + 0.001);
            Assert.True(frame.Y + frame.Height <= 768 + 0.001);
        }

        var small = AppConstants.DefaultFrame(SceneMode.ShortVideo, 800, 600);
        Assert.True(small.Width <= 800);
        Assert.True(small.Height <= 600);
        Assert.True(small.X >= 0);
        Assert.True(small.Y >= 0);
        Assert.True(small.X + small.Width <= 800 + 0.001);
        Assert.True(small.Y + small.Height <= 600 + 0.001);
    }

    [Fact]
    public void UpsertMark_AddsUpdatesDedupsAndCapsAtMax()
    {
        var state = new AppState();
        var first = state.UpsertMark("  https://a.example  ", "  Alpha Site  ", "web", 1);
        Assert.False(first.Updated);
        Assert.Equal("https://a.example", first.Mark.Target);
        Assert.Equal("Alpha Site", first.Mark.Title);
        Assert.Equal("A", first.Mark.Badge);
        Assert.Equal("web", first.Mark.SourceKind);
        Assert.Equal(1, first.Mark.SceneMode);
        Assert.Single(state.SavedMarks);

        var second = state.UpsertMark("https://b.example", "", "video", 2);
        Assert.False(second.Updated);
        Assert.Equal("https://b.example", second.Mark.Title);
        Assert.Equal("H", second.Mark.Badge);
        Assert.Equal("https://b.example", state.SavedMarks[0].Target);

        var updated = state.UpsertMark("https://a.example", "Alpha Revisited", "novel", 3);
        Assert.True(updated.Updated);
        Assert.Equal(2, state.SavedMarks.Count);
        Assert.Equal("https://a.example", state.SavedMarks[0].Target);
        Assert.Equal("Alpha Revisited", state.SavedMarks[0].Title);
        Assert.Equal("A", state.SavedMarks[0].Badge);
        Assert.Equal("novel", state.SavedMarks[0].SourceKind);
        Assert.Equal(3, state.SavedMarks[0].SceneMode);
        Assert.Equal("https://b.example", state.SavedMarks[1].Target);

        for (int i = 0; i < 20; i++)
        {
            state.UpsertMark($"https://site{i}.example", $"Site {i}", "web", 1);
        }
        Assert.Equal(AppConstants.MaxSavedMarks, state.SavedMarks.Count);
        Assert.Equal("https://site19.example", state.SavedMarks[0].Target);
        Assert.Equal("https://site8.example", state.SavedMarks[11].Target);
        Assert.DoesNotContain(state.SavedMarks, m => m.Target == "https://site7.example");

        var visible = state.VisibleMarks();
        Assert.Equal(AppConstants.EdgeDockMaxVisibleMarks, visible.Count);
        Assert.Equal(state.SavedMarks.Take(8).Select(m => m.Target), visible.Select(m => m.Target));
    }

    [Fact]
    public void RemoveMarkAt_HandlesBounds()
    {
        var state = new AppState();
        Assert.False(state.RemoveMarkAt(-1));
        Assert.False(state.RemoveMarkAt(0));
        state.UpsertMark("https://a.example", "A", "web", 1);
        state.UpsertMark("https://b.example", "B", "web", 1);
        Assert.True(state.RemoveMarkAt(0));
        Assert.Single(state.SavedMarks);
        Assert.Equal("https://a.example", state.SavedMarks[0].Target);
        Assert.False(state.RemoveMarkAt(5));
        Assert.False(state.RemoveMarkAt(-2));
    }

    [Fact]
    public void SceneSnapshots_PersistFrameAndPreserveOtherFields()
    {
        var state = new AppState();
        Assert.Null(state.GetSceneSnapshot(SceneMode.Video));

        var frame = new RectD(100, 120, 520, 293);
        state.PersistSceneSnapshot(SceneMode.Video, frame);
        var snapshot = state.GetSceneSnapshot(SceneMode.Video);
        Assert.NotNull(snapshot);
        Assert.Equal(frame, snapshot!.Frame!.Value);
        Assert.Null(snapshot.Opacity);
        Assert.Null(snapshot.DisplayMode);

        snapshot.Opacity = 0.55;
        snapshot.DisplayMode = (int)DisplayMode.Gray;
        var updated = new RectD(40, 60, 600, 338);
        state.PersistSceneSnapshot(SceneMode.Video, updated);
        var snapshot2 = state.GetSceneSnapshot(SceneMode.Video);
        Assert.NotNull(snapshot2);
        Assert.Equal(updated, snapshot2!.Frame!.Value);
        Assert.Equal(0.55, snapshot2.Opacity!.Value);
        Assert.Equal((int)DisplayMode.Gray, snapshot2.DisplayMode!.Value);

        Assert.Null(state.GetSceneSnapshot(SceneMode.News));
        state.PersistSceneSnapshot(SceneMode.News, new RectD(0, 0, 460, 520));
        Assert.Equal(new RectD(0, 0, 460, 520), state.GetSceneSnapshot(SceneMode.News)!.Frame!.Value);
    }

    [Fact]
    public void SaveLoad_RoundTripsAllFields()
    {
        string dir = Path.Combine(Path.GetTempPath(), "LazyScout.Core.Tests", Guid.NewGuid().ToString("N"));
        string path = Path.Combine(dir, "config.json");
        try
        {
            var state = new AppState
            {
                SceneModeRaw = (int)SceneMode.News,
                DisplayModeRaw = (int)DisplayMode.Mimic,
                Opacity = 0.63,
                ClickThrough = false,
                LoginMode = true,
                Muted = false,
                SmartFocus = false,
                AutoFitAspect = false,
                ScreenShareHidden = false,
                EdgeDockSide = "left",
                NovelLogStyle = true,
                MimicHasSample = true,
                MimicBgHex = "#123456",
                MimicLineR = 0.21,
                MimicLineG = 0.32,
                MimicLineB = 0.43,
                MimicCardFieldB64 = "data:image/png;base64,AAAA",
                SuppressMimicCaptureNotice = true,
                Language = "en",
                LastSource = "https://example.com/watch",
                LastSourceKind = "web",
            };
            state.SavedMarks.Add(new SavedMark
            {
                Target = "https://example.com",
                Title = "Example",
                Badge = "E",
                SourceKind = "web",
                SceneMode = 4,
            });
            state.Scenes[(int)SceneMode.News] = new SceneSnapshot
            {
                Frame = new RectD(12, 34, 460, 520),
                Opacity = 0.63,
                DisplayMode = 3,
            };
            state.SaveToFile(path);
            Assert.True(File.Exists(path));

            var loaded = AppState.LoadFromFile(path);
            Assert.Equal(4, loaded.SceneModeRaw);
            Assert.Equal(SceneMode.News, loaded.Scene);
            Assert.Equal(3, loaded.DisplayModeRaw);
            Assert.Equal(DisplayMode.Mimic, loaded.Display);
            Assert.Equal(0.63, loaded.Opacity, 6);
            Assert.False(loaded.ClickThrough);
            Assert.True(loaded.LoginMode);
            Assert.False(loaded.Muted);
            Assert.False(loaded.SmartFocus);
            Assert.False(loaded.AutoFitAspect);
            Assert.False(loaded.ScreenShareHidden);
            Assert.Equal("left", loaded.EdgeDockSide);
            Assert.True(loaded.NovelLogStyle);
            Assert.True(loaded.MimicHasSample);
            Assert.Equal("#123456", loaded.MimicBgHex);
            Assert.Equal(0.21, loaded.MimicLineR, 6);
            Assert.Equal(0.32, loaded.MimicLineG, 6);
            Assert.Equal(0.43, loaded.MimicLineB, 6);
            Assert.Equal("data:image/png;base64,AAAA", loaded.MimicCardFieldB64);
            Assert.True(loaded.SuppressMimicCaptureNotice);
            Assert.Equal("en", loaded.Language);
            Assert.True(loaded.IsEnglish);
            Assert.Equal("https://example.com/watch", loaded.LastSource);
            Assert.Equal("web", loaded.LastSourceKind);
            Assert.Single(loaded.SavedMarks);
            Assert.Equal("https://example.com", loaded.SavedMarks[0].Target);
            Assert.Equal("Example", loaded.SavedMarks[0].Title);
            Assert.Equal("E", loaded.SavedMarks[0].Badge);
            Assert.Equal("web", loaded.SavedMarks[0].SourceKind);
            Assert.Equal(4, loaded.SavedMarks[0].SceneMode);
            var snapshot = loaded.GetSceneSnapshot(SceneMode.News);
            Assert.NotNull(snapshot);
            Assert.Equal(new RectD(12, 34, 460, 520), snapshot!.Frame!.Value);
            Assert.Equal(0.63, snapshot.Opacity!.Value, 6);
            Assert.Equal(3, snapshot.DisplayMode!.Value);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void LoadFromFile_MissingOrInvalidFileReturnsDefaults()
    {
        var defaults = new AppState();
        Assert.Equal(1, defaults.SceneModeRaw);
        Assert.Equal(SceneMode.ShortVideo, defaults.Scene);
        Assert.Equal(2, defaults.DisplayModeRaw);
        Assert.Equal(DisplayMode.Sketch, defaults.Display);
        Assert.Equal(0.82, defaults.Opacity);
        Assert.True(defaults.ClickThrough);
        Assert.False(defaults.LoginMode);
        Assert.True(defaults.Muted);
        Assert.True(defaults.SmartFocus);
        Assert.True(defaults.AutoFitAspect);
        Assert.True(defaults.ScreenShareHidden);
        Assert.Equal("right", defaults.EdgeDockSide);
        Assert.False(defaults.NovelLogStyle);
        Assert.False(defaults.MimicHasSample);
        Assert.Equal("", defaults.MimicBgHex);
        Assert.Equal(0.18, defaults.MimicLineR);
        Assert.Equal(0.18, defaults.MimicLineG);
        Assert.Equal(0.18, defaults.MimicLineB);
        Assert.Equal("", defaults.MimicCardFieldB64);
        Assert.False(defaults.SuppressMimicCaptureNotice);
        Assert.Equal("zh", defaults.Language);
        Assert.False(defaults.IsEnglish);
        Assert.Equal("", defaults.LastSource);
        Assert.Equal("start", defaults.LastSourceKind);
        Assert.Empty(defaults.Scenes);
        Assert.Empty(defaults.SavedMarks);
        Assert.Empty(defaults.VisibleMarks());

        string missing = Path.Combine(Path.GetTempPath(), "LazyScout.Core.Tests", Guid.NewGuid().ToString("N"), "missing.json");
        var loadedMissing = AppState.LoadFromFile(missing);
        Assert.Equal(SceneMode.ShortVideo, loadedMissing.Scene);
        Assert.Equal(DisplayMode.Sketch, loadedMissing.Display);

        string badDir = Path.Combine(Path.GetTempPath(), "LazyScout.Core.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(badDir);
        string badPath = Path.Combine(badDir, "bad.json");
        try
        {
            File.WriteAllText(badPath, "{ not valid json");
            var loadedBad = AppState.LoadFromFile(badPath);
            Assert.Equal(AppConstants.DefaultOpacity, loadedBad.Opacity);
            Assert.Empty(loadedBad.SavedMarks);

            File.WriteAllText(badPath, "{}");
            var loadedEmpty = AppState.LoadFromFile(badPath);
            Assert.Equal(1, loadedEmpty.SceneModeRaw);
            Assert.Equal(2, loadedEmpty.DisplayModeRaw);
            Assert.Equal("right", loadedEmpty.EdgeDockSide);
            Assert.Equal("zh", loadedEmpty.Language);
            Assert.NotNull(loadedEmpty.Scenes);
            Assert.NotNull(loadedEmpty.SavedMarks);

            string raw = "{\"sceneModeRaw\":99,\"displayModeRaw\":-3,\"opacity\":5,\"language\":\"fr\",\"edgeDockSide\":\"middle\",\"savedMarks\":[{\"target\":\"a\"},{\"target\":\"a\"},{\"target\":\"\"},{\"target\":\"b\"}],\"scenes\":{\"2\":null}}";
            File.WriteAllText(badPath, raw);
            var sanitized = AppState.LoadFromFile(badPath);
            Assert.Equal(1, sanitized.SceneModeRaw);
            Assert.Equal(2, sanitized.DisplayModeRaw);
            Assert.Equal(AppConstants.MaxOpacity, sanitized.Opacity);
            Assert.Equal("zh", sanitized.Language);
            Assert.Equal("right", sanitized.EdgeDockSide);
            Assert.Equal(2, sanitized.SavedMarks.Count);
            Assert.Equal("a", sanitized.SavedMarks[0].Target);
            Assert.Equal("b", sanitized.SavedMarks[1].Target);
            Assert.Equal("A", sanitized.SavedMarks[0].Badge);
            Assert.Empty(sanitized.Scenes);
        }
        finally
        {
            if (Directory.Exists(badDir)) Directory.Delete(badDir, recursive: true);
        }
    }

    [Fact]
    public void SceneAndDisplayProperties_MapToRawValues()
    {
        var state = new AppState();
        state.Scene = SceneMode.Novel;
        Assert.Equal(3, state.SceneModeRaw);
        Assert.Equal(SceneMode.Novel, state.Scene);

        state.Display = DisplayMode.Gray;
        Assert.Equal(1, state.DisplayModeRaw);
        Assert.Equal(DisplayMode.Gray, state.Display);

        state.SceneModeRaw = 42;
        Assert.Equal(SceneMode.ShortVideo, state.Scene);
        state.DisplayModeRaw = -1;
        Assert.Equal(DisplayMode.Sketch, state.Display);

        state.Language = "en";
        Assert.True(state.IsEnglish);
        state.Language = "zh";
        Assert.False(state.IsEnglish);
    }

    [Fact]
    public void DefaultConfigPath_PointsAtLazyScoutConfigJson()
    {
        string path = AppState.DefaultConfigPath();
        Assert.False(string.IsNullOrWhiteSpace(path));
        Assert.Contains("LazyScout", path);
        Assert.EndsWith("config.json", path);
        Assert.EndsWith(Path.Combine("LazyScout", "config.json"), path);
    }

    [Fact]
    public void L10n_PicksLanguageAndTitles()
    {
        Assert.Equal("中文", L10n.Pick(false, "中文", "English"));
        Assert.Equal("English", L10n.Pick(true, "中文", "English"));
        Assert.Equal("短视频", L10n.SceneTitle(SceneMode.ShortVideo, false));
        Assert.Equal("Short Video", L10n.SceneTitle(SceneMode.ShortVideo, true));
        Assert.Equal("视频", L10n.SceneTitle(SceneMode.Video, false));
        Assert.Equal("Video", L10n.SceneTitle(SceneMode.Video, true));
        Assert.Equal("小说", L10n.SceneTitle(SceneMode.Novel, false));
        Assert.Equal("Novel", L10n.SceneTitle(SceneMode.Novel, true));
        Assert.Equal("新闻", L10n.SceneTitle(SceneMode.News, false));
        Assert.Equal("News", L10n.SceneTitle(SceneMode.News, true));
        Assert.Equal("线稿", L10n.DisplayModeTitle(DisplayMode.Sketch, false));
        Assert.Equal("Sketch", L10n.DisplayModeTitle(DisplayMode.Sketch, true));
        Assert.Equal("灰度隐身", L10n.DisplayModeTitle(DisplayMode.Gray, false));
        Assert.Equal("Gray Stealth", L10n.DisplayModeTitle(DisplayMode.Gray, true));
        Assert.Equal("原色", L10n.DisplayModeTitle(DisplayMode.Original, false));
        Assert.Equal("Original Color", L10n.DisplayModeTitle(DisplayMode.Original, true));
        Assert.Equal("拟态", L10n.DisplayModeTitle(DisplayMode.Mimic, false));
        Assert.Equal("Mimic", L10n.DisplayModeTitle(DisplayMode.Mimic, true));
    }

    [Fact]
    public void HotKeyDefs_ExposeAllBindings()
    {
        Assert.Equal(17, HotKeyDefs.All.Count);
        Assert.Equal(17, HotKeyDefs.All.Select(b => b.Id).Distinct().Count());
        foreach (HotKeyId id in Enum.GetValues<HotKeyId>())
        {
            var binding = HotKeyDefs.All.Single(b => b.Id == id);
            Assert.NotEqual(0u, binding.VirtualKey);
            Assert.Equal(HotKeyDefs.MOD_NOREPEAT, binding.Modifiers & HotKeyDefs.MOD_NOREPEAT);
            Assert.False(string.IsNullOrWhiteSpace(binding.Label));
        }
        var visibility = HotKeyDefs.All.Single(b => b.Id == HotKeyId.ToggleVisibility);
        Assert.Equal((uint)'H', visibility.VirtualKey);
        Assert.Equal(HotKeyDefs.MOD_ALT, visibility.Modifiers & HotKeyDefs.MOD_ALT);
        var login = HotKeyDefs.All.Single(b => b.Id == HotKeyId.ToggleLoginMode);
        Assert.Equal(HotKeyDefs.MOD_SHIFT, login.Modifiers & HotKeyDefs.MOD_SHIFT);
        Assert.Equal((uint)'B', login.VirtualKey);
        Assert.Equal((uint)0x20, HotKeyDefs.All.Single(b => b.Id == HotKeyId.PlayPause).VirtualKey);
        Assert.Equal((uint)0x28, HotKeyDefs.All.Single(b => b.Id == HotKeyId.NextOrForward).VirtualKey);
        Assert.Equal((uint)0x26, HotKeyDefs.All.Single(b => b.Id == HotKeyId.PrevOrBack).VirtualKey);
    }
}
