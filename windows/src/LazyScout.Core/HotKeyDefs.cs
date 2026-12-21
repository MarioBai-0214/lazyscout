namespace LazyScout.Core;

public enum HotKeyId : int
{
    ToggleVisibility = 1,
    ToggleClickThrough = 2,
    ToggleLoginMode = 3,
    CycleDisplay = 4,
    PlayPause = 5,
    PrevOrBack = 6,
    NextOrForward = 7,
    OpacityDown = 8,
    OpacityUp = 9,
    OpenClipboard = 10,
    ToggleMute = 11,
    Scene1 = 12,
    Scene2 = 13,
    Scene3 = 14,
    Scene4 = 15,
    ToggleSmartFocus = 16,
    MimicSample = 17,
}

public sealed record HotKeyBinding(HotKeyId Id, uint Modifiers, uint VirtualKey, string Label);

public static class HotKeyDefs
{
    public const uint MOD_ALT = 0x0001;
    public const uint MOD_SHIFT = 0x0004;
    public const uint MOD_NOREPEAT = 0x4000;

    private const uint Alt = MOD_ALT | MOD_NOREPEAT;
    private const uint AltShift = MOD_ALT | MOD_SHIFT | MOD_NOREPEAT;

    private const uint VkH = 0x48;
    private const uint VkT = 0x54;
    private const uint VkB = 0x42;
    private const uint VkG = 0x47;
    private const uint VkSpace = 0x20;
    private const uint VkUp = 0x26;
    private const uint VkDown = 0x28;
    private const uint VkMinus = 0xBD;
    private const uint VkEquals = 0xBB;
    private const uint VkL = 0x4C;
    private const uint VkM = 0x4D;
    private const uint Vk1 = 0x31;
    private const uint Vk2 = 0x32;
    private const uint Vk3 = 0x33;
    private const uint Vk4 = 0x34;
    private const uint VkF = 0x46;
    private const uint VkC = 0x43;

    public static IReadOnlyList<HotKeyBinding> All { get; } = new HotKeyBinding[]
    {
        new(HotKeyId.ToggleVisibility, Alt, VkH, "Alt+H"),
        new(HotKeyId.ToggleClickThrough, Alt, VkT, "Alt+T"),
        new(HotKeyId.ToggleLoginMode, AltShift, VkB, "Alt+Shift+B"),
        new(HotKeyId.CycleDisplay, Alt, VkG, "Alt+G"),
        new(HotKeyId.PlayPause, Alt, VkSpace, "Alt+Space"),
        new(HotKeyId.PrevOrBack, Alt, VkUp, "Alt+Up"),
        new(HotKeyId.NextOrForward, Alt, VkDown, "Alt+Down"),
        new(HotKeyId.OpacityDown, Alt, VkMinus, "Alt+-"),
        new(HotKeyId.OpacityUp, Alt, VkEquals, "Alt+="),
        new(HotKeyId.OpenClipboard, Alt, VkL, "Alt+L"),
        new(HotKeyId.ToggleMute, Alt, VkM, "Alt+M"),
        new(HotKeyId.Scene1, Alt, Vk1, "Alt+1"),
        new(HotKeyId.Scene2, Alt, Vk2, "Alt+2"),
        new(HotKeyId.Scene3, Alt, Vk3, "Alt+3"),
        new(HotKeyId.Scene4, Alt, Vk4, "Alt+4"),
        new(HotKeyId.ToggleSmartFocus, Alt, VkF, "Alt+F"),
        new(HotKeyId.MimicSample, Alt, VkC, "Alt+C"),
    };
}
