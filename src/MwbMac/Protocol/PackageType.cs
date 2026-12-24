namespace MwbMac.Protocol;

// Values mirror MouseWithoutBorders.Core.PackageType in PowerToys.
internal enum PackageType
{
    Invalid = 0xFF,
    Error = 0xFE,

    Hi = 2,
    Hello = 3,
    ByeBye = 4,

    Heartbeat = 20,
    Awake = 21,
    HideMouse = 50,
    Heartbeat_ex = 51,
    Heartbeat_ex_l2 = 52,
    Heartbeat_ex_l3 = 53,

    Clipboard = 69,
    ClipboardDragDrop = 70,
    ClipboardDragDropEnd = 71,
    ExplorerDragDrop = 72,
    ClipboardCapture = 73,
    CaptureScreenCommand = 74,
    ClipboardDragDropOperation = 75,
    ClipboardDataEnd = 76,
    MachineSwitched = 77,
    ClipboardAsk = 78,
    ClipboardPush = 79,

    NextMachine = 121,
    Keyboard = 122,
    Mouse = 123,
    ClipboardText = 124,
    ClipboardImage = 125,

    Handshake = 126,
    HandshakeAck = 127,

    Matrix = 128,
    MatrixSwapFlag = 2,
    MatrixTwoRowFlag = 4,
}

// Windows message ids carried in MOUSEDATA.dwFlags.
internal static class WM
{
    public const int MOUSEMOVE = 0x200;
    public const int LBUTTONDOWN = 0x201;
    public const int LBUTTONUP = 0x202;
    public const int RBUTTONDOWN = 0x204;
    public const int RBUTTONUP = 0x205;
    public const int MBUTTONDOWN = 0x207;
    public const int MBUTTONUP = 0x208;
    public const int MOUSEWHEEL = 0x20A;
    public const int XBUTTONDOWN = 0x20B;
    public const int XBUTTONUP = 0x20C;
    public const int MOUSEHWHEEL = 0x20E;
}

// KBDLLHOOKSTRUCT.flags carried in KEYBDDATA.dwFlags.
[Flags]
internal enum LLKHF
{
    None = 0,
    EXTENDED = 0x01,
    INJECTED = 0x10,
    ALTDOWN = 0x20,
    UP = 0x80,
}
