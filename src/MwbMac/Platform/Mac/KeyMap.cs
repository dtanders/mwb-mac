namespace MwbMac.Platform.Mac;

/// <summary>Windows virtual-key codes to macOS virtual keycodes (kVK_*) and back.</summary>
internal sealed class KeyMap
{
    // Windows virtual keys used below.
    public const int VK_SHIFT = 0x10;
    public const int VK_CONTROL = 0x11;
    public const int VK_MENU = 0x12;
    public const int VK_CAPITAL = 0x14;
    public const int VK_RETURN = 0x0D;
    public const int VK_LWIN = 0x5B;
    public const int VK_RWIN = 0x5C;
    public const int VK_LSHIFT = 0xA0;
    public const int VK_RSHIFT = 0xA1;
    public const int VK_LCONTROL = 0xA2;
    public const int VK_RCONTROL = 0xA3;
    public const int VK_LMENU = 0xA4;
    public const int VK_RMENU = 0xA5;

    // macOS keycodes for modifiers and a few special keys.
    public const ushort KeyCommand = 0x37;
    public const ushort KeyShift = 0x38;
    public const ushort KeyCapsLock = 0x39;
    public const ushort KeyOption = 0x3A;
    public const ushort KeyControl = 0x3B;
    public const ushort KeyRightCommand = 0x36;
    public const ushort KeyRightShift = 0x3C;
    public const ushort KeyRightOption = 0x3D;
    public const ushort KeyRightControl = 0x3E;
    public const ushort KeyFunction = 0x3F;
    public const ushort KeyKeypadEnter = 0x4C;
    public const ushort KeyM = 0x2E;

    // (Windows VK, mac keycode, Windows "extended" flag). The first entry for a mac keycode wins
    // when mapping mac -> Windows.
    private static readonly (int Vk, ushort Mac, bool Extended)[] Table =
    [
        // Letters
        (0x41, 0x00, false), (0x42, 0x0B, false), (0x43, 0x08, false), (0x44, 0x02, false),
        (0x45, 0x0E, false), (0x46, 0x03, false), (0x47, 0x05, false), (0x48, 0x04, false),
        (0x49, 0x22, false), (0x4A, 0x26, false), (0x4B, 0x28, false), (0x4C, 0x25, false),
        (0x4D, 0x2E, false), (0x4E, 0x2D, false), (0x4F, 0x1F, false), (0x50, 0x23, false),
        (0x51, 0x0C, false), (0x52, 0x0F, false), (0x53, 0x01, false), (0x54, 0x11, false),
        (0x55, 0x20, false), (0x56, 0x09, false), (0x57, 0x0D, false), (0x58, 0x07, false),
        (0x59, 0x10, false), (0x5A, 0x06, false),

        // Digits row
        (0x30, 0x1D, false), (0x31, 0x12, false), (0x32, 0x13, false), (0x33, 0x14, false),
        (0x34, 0x15, false), (0x35, 0x17, false), (0x36, 0x16, false), (0x37, 0x1A, false),
        (0x38, 0x1C, false), (0x39, 0x19, false),

        // Punctuation (US layout positions)
        (0xBA, 0x29, false), // ;
        (0xBB, 0x18, false), // =
        (0xBC, 0x2B, false), // ,
        (0xBD, 0x1B, false), // -
        (0xBE, 0x2F, false), // .
        (0xBF, 0x2C, false), // /
        (0xC0, 0x32, false), // `
        (0xDB, 0x21, false), // [
        (0xDC, 0x2A, false), // \
        (0xDD, 0x1E, false), // ]
        (0xDE, 0x27, false), // '
        (0xE2, 0x0A, false), // ISO extra key

        // Editing and navigation
        (VK_RETURN, 0x24, false),
        (0x09, 0x30, false), // Tab
        (0x20, 0x31, false), // Space
        (0x08, 0x33, false), // Backspace
        (0x1B, 0x35, false), // Escape
        (0x2E, 0x75, true),  // Delete -> Forward Delete
        (0x2D, 0x72, true),  // Insert -> Help
        (0x24, 0x73, true),  // Home
        (0x23, 0x77, true),  // End
        (0x21, 0x74, true),  // Page Up
        (0x22, 0x79, true),  // Page Down
        (0x25, 0x7B, true),  // Left
        (0x26, 0x7E, true),  // Up
        (0x27, 0x7C, true),  // Right
        (0x28, 0x7D, true),  // Down
        (VK_CAPITAL, KeyCapsLock, false),
        (0x5D, 0x6E, true),  // Apps / context menu

        // Function keys
        (0x70, 0x7A, false), (0x71, 0x78, false), (0x72, 0x63, false), (0x73, 0x76, false),
        (0x74, 0x60, false), (0x75, 0x61, false), (0x76, 0x62, false), (0x77, 0x64, false),
        (0x78, 0x65, false), (0x79, 0x6D, false), (0x7A, 0x67, false), (0x7B, 0x6F, false),
        (0x7C, 0x69, false), (0x7D, 0x6B, false), (0x7E, 0x71, false), (0x7F, 0x6A, false),
        (0x80, 0x40, false), (0x81, 0x4F, false), (0x82, 0x50, false), (0x83, 0x5A, false),

        // Keys a Mac keyboard lacks: Print Screen, Scroll Lock, Pause -> F13, F14, F15
        (0x2C, 0x69, true), (0x91, 0x6B, false), (0x13, 0x71, false),

        // Numeric keypad
        (0x60, 0x52, false), (0x61, 0x53, false), (0x62, 0x54, false), (0x63, 0x55, false),
        (0x64, 0x56, false), (0x65, 0x57, false), (0x66, 0x58, false), (0x67, 0x59, false),
        (0x68, 0x5B, false), (0x69, 0x5C, false),
        (0x6A, 0x43, false), // *
        (0x6B, 0x45, false), // +
        (0x6D, 0x4E, false), // -
        (0x6E, 0x41, false), // .
        (0x6F, 0x4B, true),  // /
        (0x90, 0x47, true),  // Num Lock -> Clear

        // Media
        (0xAD, 0x4A, true), (0xAE, 0x49, true), (0xAF, 0x48, true),
    ];

    private static readonly HashSet<ushort> NumericPadKeys =
    [
        0x41, 0x43, 0x45, 0x47, 0x4B, 0x4C, 0x4E, 0x51, 0x52, 0x53, 0x54, 0x55, 0x56, 0x57, 0x58, 0x59, 0x5B, 0x5C,
        0x7B, 0x7C, 0x7D, 0x7E,
    ];

    private static readonly HashSet<ushort> FunctionKeys =
    [
        0x7A, 0x78, 0x63, 0x76, 0x60, 0x61, 0x62, 0x64, 0x65, 0x6D, 0x67, 0x6F, 0x69, 0x6B, 0x71, 0x6A, 0x40, 0x4F, 0x50, 0x5A,
        0x72, 0x73, 0x74, 0x75, 0x77, 0x79, 0x7B, 0x7C, 0x7D, 0x7E,
    ];

    private readonly Dictionary<int, ushort> toMac = [];
    private readonly Dictionary<ushort, (int Vk, bool Extended)> toWindows = [];

    public KeyMap(bool swapControlAndCommand)
    {
        foreach ((int vk, ushort mac, bool extended) in Table)
        {
            toMac.TryAdd(vk, mac);
            toWindows.TryAdd(mac, (vk, extended));
        }

        ushort leftCtrl = swapControlAndCommand ? KeyCommand : KeyControl;
        ushort rightCtrl = swapControlAndCommand ? KeyRightCommand : KeyRightControl;
        ushort leftWin = swapControlAndCommand ? KeyControl : KeyCommand;
        ushort rightWin = swapControlAndCommand ? KeyRightControl : KeyRightCommand;

        (int Vk, ushort Mac, bool Extended)[] modifiers =
        [
            (VK_LSHIFT, KeyShift, false), (VK_RSHIFT, KeyRightShift, false),
            (VK_LCONTROL, leftCtrl, false), (VK_RCONTROL, rightCtrl, true),
            (VK_LMENU, KeyOption, false), (VK_RMENU, KeyRightOption, true),
            (VK_LWIN, leftWin, true), (VK_RWIN, rightWin, true),
        ];

        foreach ((int vk, ushort mac, bool extended) in modifiers)
        {
            toMac[vk] = mac;
            toWindows[mac] = (vk, extended);
        }

        toMac[VK_SHIFT] = KeyShift;
        toMac[VK_CONTROL] = leftCtrl;
        toMac[VK_MENU] = KeyOption;
    }

    public ushort? ToMac(int vk, bool extended)
    {
        // Enter on the numeric keypad is VK_RETURN with the extended flag.
        if (vk == VK_RETURN && extended)
        {
            return KeyKeypadEnter;
        }

        return toMac.TryGetValue(vk, out ushort mac) ? mac : null;
    }

    public (int Vk, bool Extended)? ToWindows(ushort mac)
    {
        if (mac == KeyKeypadEnter)
        {
            return (VK_RETURN, true);
        }

        return toWindows.TryGetValue(mac, out var vk) ? vk : null;
    }

    public static bool IsModifier(ushort mac) => mac is KeyCommand or KeyShift or KeyOption or KeyControl
        or KeyRightCommand or KeyRightShift or KeyRightOption or KeyRightControl;

    /// <summary>The CGEventFlags a held modifier key contributes (class bit plus device bit).</summary>
    public static CGEventFlags ModifierFlags(ushort mac) => mac switch
    {
        KeyShift => CGEventFlags.Shift | CGEventFlags.DeviceLeftShift,
        KeyRightShift => CGEventFlags.Shift | CGEventFlags.DeviceRightShift,
        KeyControl => CGEventFlags.Control | CGEventFlags.DeviceLeftControl,
        KeyRightControl => CGEventFlags.Control | CGEventFlags.DeviceRightControl,
        KeyOption => CGEventFlags.Alternate | CGEventFlags.DeviceLeftAlternate,
        KeyRightOption => CGEventFlags.Alternate | CGEventFlags.DeviceRightAlternate,
        KeyCommand => CGEventFlags.Command | CGEventFlags.DeviceLeftCommand,
        KeyRightCommand => CGEventFlags.Command | CGEventFlags.DeviceRightCommand,
        _ => CGEventFlags.None,
    };

    /// <summary>Extra flags real hardware sets on arrow, keypad and function keys.</summary>
    public static CGEventFlags KeyClassFlags(ushort mac) =>
        (NumericPadKeys.Contains(mac) ? CGEventFlags.NumericPad : CGEventFlags.None)
        | (FunctionKeys.Contains(mac) ? CGEventFlags.SecondaryFn : CGEventFlags.None);
}
