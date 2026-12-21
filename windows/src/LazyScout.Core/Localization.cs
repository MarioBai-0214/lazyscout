namespace LazyScout.Core;

public static class L10n
{
    public static string Pick(bool isEnglish, string zh, string en)
    {
        return isEnglish ? en : zh;
    }

    public static string SceneTitle(SceneMode mode, bool isEnglish)
    {
        return mode switch
        {
            SceneMode.ShortVideo => Pick(isEnglish, "短视频", "Short Video"),
            SceneMode.Video => Pick(isEnglish, "视频", "Video"),
            SceneMode.Novel => Pick(isEnglish, "小说", "Novel"),
            SceneMode.News => Pick(isEnglish, "新闻", "News"),
            _ => Pick(isEnglish, "短视频", "Short Video"),
        };
    }

    public static string DisplayModeTitle(DisplayMode mode, bool isEnglish)
    {
        return mode switch
        {
            DisplayMode.Original => Pick(isEnglish, "原色", "Original Color"),
            DisplayMode.Gray => Pick(isEnglish, "灰度隐身", "Gray Stealth"),
            DisplayMode.Sketch => Pick(isEnglish, "线稿", "Sketch"),
            DisplayMode.Mimic => Pick(isEnglish, "拟态", "Mimic"),
            _ => Pick(isEnglish, "线稿", "Sketch"),
        };
    }
}
