using System.Runtime.Versioning;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Spar.Testing;

/// <summary>
/// Which window has the keyboard focus in a window's input state, read with <c>GetGUIThreadInfo</c> (no message sent).
/// Real keys go to that window, whatever UI Automation reports as focused: a page element can be focused for UI
/// Automation while the keyboard focus is on a window that drops the keys.
/// </summary>
[SupportedOSPlatform("windows10.0.17763")]
internal static unsafe class KeyboardFocus
{
    /// <summary>
    /// The class of the browser's accessibility window inside a WebView2 control. The keyboard focus on it reaches no
    /// page: the page shows no focus and every key is lost (pitfalls, "Windows host").
    /// </summary>
    public const string AccessibilityWindowClass = "Chrome_RenderWidgetHostHWND";

    /// <summary>The keyboard focus of <paramref name="window"/>'s input state, with its active window, or null when unknown.</summary>
    public static (nint Focus, nint Active)? Of(nint window)
    {
        var thread = PInvoke.GetWindowThreadProcessId(new HWND((void*)window), null);
        var info = new GUITHREADINFO { cbSize = (uint)sizeof(GUITHREADINFO) };
        return thread != 0 && PInvoke.GetGUIThreadInfo(thread, ref info) ? ((nint)info.hwndFocus.Value, (nint)info.hwndActive.Value) : null;
    }

    /// <summary>Whether the keyboard focus of <paramref name="window"/>'s input state is on the browser's accessibility window.</summary>
    public static bool IsOnAccessibilityWindow(nint window) =>
        Of(window) is { Focus: not 0 } focus && ClassName(focus.Focus) == AccessibilityWindowClass;

    /// <summary>The focus window and the active window of <paramref name="window"/>'s input state, for evidence.</summary>
    public static string Describe(nint window) =>
        Of(window) is { } focus ? $"focus {Name(focus.Focus)}, active {Name(focus.Active)}" : "unknown (GetGUIThreadInfo failed)";

    private static string Name(nint window)
    {
        if (window == 0)
        {
            return "none";
        }

        uint process;
        PInvoke.GetWindowThreadProcessId(new HWND((void*)window), &process);
        return $"0x{window:X} {ClassName(window)} (process {process})";
    }

    private static string ClassName(nint window)
    {
        var buffer = stackalloc char[256];
        var length = PInvoke.GetClassName(new HWND((void*)window), buffer, 256);
        return new string(buffer, 0, Math.Max(0, length));
    }
}
