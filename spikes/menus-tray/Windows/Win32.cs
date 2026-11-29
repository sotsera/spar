using System.Runtime.InteropServices;

namespace MenusSpike;

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
internal unsafe struct NotifyIconData
{
    public uint Size;
    public nint Window;
    public uint Id;
    public uint Flags;
    public uint CallbackMessage;
    public nint Icon;
    public fixed char Tip[128];
    public uint State;
    public uint StateMask;
    public fixed char Info[256];
    public uint Version;
    public fixed char InfoTitle[64];
    public uint InfoFlags;
    public Guid Item;
    public nint BalloonIcon;
}

[StructLayout(LayoutKind.Sequential)]
internal struct NotifyIconIdentifier
{
    public uint Size;
    public nint Window;
    public uint Id;
    public Guid Item;
}

[StructLayout(LayoutKind.Sequential)]
internal struct Rect
{
    public int Left;
    public int Top;
    public int Right;
    public int Bottom;

    public override string ToString() => $"{Left},{Top},{Right},{Bottom}";
}

[StructLayout(LayoutKind.Sequential)]
internal struct Point
{
    public int X;
    public int Y;
}

[StructLayout(LayoutKind.Sequential)]
internal struct Msg
{
    public nint Window;
    public uint Message;
    public nint WParam;
    public nint LParam;
    public uint Time;
    public Point Point;
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
internal unsafe struct WindowClass
{
    public uint Size;
    public uint Style;
    public delegate* unmanaged<nint, uint, nint, nint, nint> Procedure;
    public int ClassExtra;
    public int WindowExtra;
    public nint Instance;
    public nint Icon;
    public nint Cursor;
    public nint Background;
    public char* MenuName;
    public char* ClassName;
    public nint IconSmall;
}

[StructLayout(LayoutKind.Sequential)]
internal struct KeyboardInput
{
    public ushort VirtualKey;
    public ushort Scan;
    public uint Flags;
    public uint Time;
    public nint Extra;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MouseInput
{
    public int X;
    public int Y;
    public uint Data;
    public uint Flags;
    public uint Time;
    public nint Extra;
}

[StructLayout(LayoutKind.Explicit)]
internal struct InputUnion
{
    [FieldOffset(0)] public MouseInput Mouse;
    [FieldOffset(0)] public KeyboardInput Keyboard;
}

[StructLayout(LayoutKind.Sequential)]
internal struct Input
{
    public uint Type;
    public InputUnion Union;
}

internal static unsafe class Win32
{
    public const uint NimAdd = 0;
    public const uint NimModify = 1;
    public const uint NimDelete = 2;
    public const uint NimSetVersion = 4;
    public const uint NifMessage = 1;
    public const uint NifIcon = 2;
    public const uint NifTip = 4;
    public const uint NifGuid = 0x20;
    public const uint NifShowTip = 0x80;
    public const uint NotifyIconVersion4 = 4;
    public const uint WmApp = 0x8000;
    public const uint WmTimer = 0x0113;
    public const uint WmContextMenu = 0x007B;
    public const uint WmLButtonUp = 0x0202;
    public const uint NinSelect = 0x0400;
    public const uint NinKeySelect = 0x0401;
    public const uint MfString = 0;
    public const uint MfSeparator = 0x800;
    public const uint MfGrayed = 1;
    public const uint MfChecked = 8;
    public const uint MfPopup = 0x10;
    public const uint TpmReturnCmd = 0x100;
    public const uint TpmRightButton = 2;
    public const uint EventSystemMenuPopupStart = 0x0006;
    public const uint EventSystemMenuPopupEnd = 0x0007;
    public const nint HwndMessage = -3;

    [DllImport("shell32.dll", SetLastError = true)] public static extern int Shell_NotifyIconW(uint message, NotifyIconData* data);
    [DllImport("shell32.dll")] public static extern int Shell_NotifyIconGetRect(NotifyIconIdentifier* identifier, Rect* rect);

    [DllImport("user32.dll", SetLastError = true)] public static extern nint CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int AppendMenuW(nint menu, uint flags, nint id, string? item);
    [DllImport("user32.dll")] public static extern int TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint window, nint parameters);
    [DllImport("user32.dll")] public static extern int DestroyMenu(nint menu);
    [DllImport("user32.dll")] public static extern int SetForegroundWindow(nint window);
    [DllImport("user32.dll")] public static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] public static extern uint SendInput(uint count, Input* inputs, int size);
    [DllImport("user32.dll")] public static extern nint SetWinEventHook(uint min, uint max, nint module, delegate* unmanaged<nint, uint, nint, int, int, uint, uint, void> callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] public static extern int UnhookWinEvent(nint hook);
    [DllImport("user32.dll")] public static extern int GetWindowRect(nint window, Rect* rect);
    [DllImport("user32.dll")] public static extern int ClientToScreen(nint window, Point* point);
    [DllImport("user32.dll")] public static extern int SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(nint window);
    [DllImport("user32.dll")] public static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32.dll", SetLastError = true)] public static extern nint CreateIconFromResourceEx(byte* bits, uint size, int icon, uint version, int width, int height, uint flags);
    [DllImport("user32.dll")] public static extern int DestroyIcon(nint icon);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint RegisterWindowMessageW(string name);
    [DllImport("user32.dll", SetLastError = true)] public static extern ushort RegisterClassExW(WindowClass* windowClass);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern nint CreateWindowExW(uint exStyle, string className, string? title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);
    [DllImport("user32.dll")] public static extern nint DefWindowProcW(nint window, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll")] public static extern int DestroyWindow(nint window);
    [DllImport("user32.dll")] public static extern int GetMessageW(Msg* message, nint window, uint min, uint max);
    [DllImport("user32.dll")] public static extern int TranslateMessage(Msg* message);
    [DllImport("user32.dll")] public static extern nint DispatchMessageW(Msg* message);
    [DllImport("user32.dll")] public static extern void PostQuitMessage(int code);
    [DllImport("user32.dll")] public static extern int PostMessageW(nint window, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll")] public static extern nint SetTimer(nint window, nint id, uint elapse, nint function);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern nint FindWindowW(string? className, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int MessageBoxW(nint owner, string text, string caption, uint type);
    [DllImport("user32.dll")] public static extern nint DialogBoxIndirectParamW(nint instance, void* template, nint parent, delegate* unmanaged<nint, uint, nint, nint, nint> procedure, nint parameter);
    [DllImport("user32.dll")] public static extern int EndDialog(nint dialog, nint result);
    [DllImport("user32.dll")] public static extern nint GetDlgItem(nint dialog, int id);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int SetDlgItemTextW(nint dialog, int id, string text);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetDlgItemTextW(nint dialog, int id, char* text, int max);
    [DllImport("user32.dll")] public static extern nint SendMessageW(nint window, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll")] public static extern nint SetFocus(nint window);
    [DllImport("kernel32.dll")] public static extern nint GetModuleHandleW(nint name);

    public static void SetTip(ref NotifyIconData data, string tip)
    {
        fixed (char* target = data.Tip)
        {
            var length = Math.Min(tip.Length, 127);
            for (var i = 0; i < length; i++)
            {
                target[i] = tip[i];
            }

            target[length] = '\0';
        }
    }

    public static void PressKeys(params ushort[] virtualKeys)
    {
        foreach (var key in virtualKeys)
        {
            var inputs = stackalloc Input[2];
            inputs[0] = new Input { Type = 1, Union = new InputUnion { Keyboard = new KeyboardInput { VirtualKey = key } } };
            inputs[1] = new Input { Type = 1, Union = new InputUnion { Keyboard = new KeyboardInput { VirtualKey = key, Flags = 2 } } };
            SendInput(2, inputs, sizeof(Input));
            Thread.Sleep(120);
        }
    }

    public static void ClickAt(int x, int y, bool right)
    {
        SetCursorPos(x, y);
        Thread.Sleep(120);
        var down = right ? 0x0008u : 0x0002u;
        var up = right ? 0x0010u : 0x0004u;
        var inputs = stackalloc Input[2];
        inputs[0] = new Input { Type = 0, Union = new InputUnion { Mouse = new MouseInput { Flags = down } } };
        inputs[1] = new Input { Type = 0, Union = new InputUnion { Mouse = new MouseInput { Flags = up } } };
        SendInput(2, inputs, sizeof(Input));
    }
}
