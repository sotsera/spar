using System.Runtime.InteropServices;
using static MenusSpike.Win32;

namespace MenusSpike;

/// <summary>
/// The browser's prompt() as a small native input box: a dialog from a template built in memory (a label, an edit
/// field, OK and Cancel), run modally on the calling thread with the page's window as its owner. Returns the text, or
/// null for Cancel, Escape or the close button.
/// </summary>
internal static unsafe class InputBox
{
    private const int EditId = 100;
    private static string _initial = "";
    private static string? _text;

    public static string? Show(nint owner, string message, string initial)
    {
        _initial = initial;
        _text = null;
        var template = Template(message);
        fixed (byte* bytes = template)
        {
            var result = DialogBoxIndirectParamW(GetModuleHandleW(0), bytes, owner, &Procedure, 0);
            return result == 1 ? _text : null;
        }
    }

    [UnmanagedCallersOnly]
    private static nint Procedure(nint dialog, uint message, nint wParam, nint lParam)
    {
        switch (message)
        {
            case 0x0110: // WM_INITDIALOG
                SetDlgItemTextW(dialog, EditId, _initial);
                var edit = GetDlgItem(dialog, EditId);
                SendMessageW(edit, 0x00B1, 0, -1); // EM_SETSEL: all, so typing replaces the suggestion
                SetFocus(edit);
                return 0; // the focus was set here
            case 0x0111: // WM_COMMAND
                var id = (int)(wParam & 0xFFFF);
                if (id == 1)
                {
                    var buffer = stackalloc char[1024];
                    var length = GetDlgItemTextW(dialog, EditId, buffer, 1024);
                    _text = new string(buffer, 0, length);
                    EndDialog(dialog, 1);
                    return 1;
                }

                if (id == 2)
                {
                    EndDialog(dialog, 0);
                    return 1;
                }

                break;
        }

        return 0;
    }

    /// <summary>A DLGTEMPLATE with DS_SETFONT and four items, each DWORD-aligned, in dialog units.</summary>
    private static byte[] Template(string message)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);

        const uint style = 0x80000000 | 0x00C00000 | 0x00080000 | 0x80 | 0x40 | 0x800; // WS_POPUP|WS_CAPTION|WS_SYSMENU|DS_MODALFRAME|DS_SETFONT|DS_CENTER
        writer.Write(style);
        writer.Write(0u);
        writer.Write((ushort)4);
        writer.Write((short)0);
        writer.Write((short)0);
        writer.Write((short)220);
        writer.Write((short)76);
        writer.Write((ushort)0); // no menu
        writer.Write((ushort)0); // the default class
        WriteString(writer, "menus spike");
        writer.Write((ushort)9);
        WriteString(writer, "Segoe UI");

        Item(writer, 0x50000000, 8, 8, 204, 12, 0xFFFF, 0x0082, message);                      // static
        Item(writer, 0x50810080, 8, 24, 204, 14, EditId, 0x0081, "");                           // edit: border, tabstop, autohscroll
        Item(writer, 0x50010001, 108, 52, 50, 14, 1, 0x0080, "OK");                             // default push button
        Item(writer, 0x50010000, 162, 52, 50, 14, 2, 0x0080, "Cancel");                         // push button
        return stream.ToArray();
    }

    private static void Item(BinaryWriter writer, uint style, short x, short y, short width, short height, int id, ushort atom, string text)
    {
        Align(writer);
        writer.Write(style);
        writer.Write(0u);
        writer.Write(x);
        writer.Write(y);
        writer.Write(width);
        writer.Write(height);
        writer.Write((ushort)id);
        writer.Write((ushort)0xFFFF);
        writer.Write(atom);
        WriteString(writer, text);
        writer.Write((ushort)0); // no creation data
    }

    private static void Align(BinaryWriter writer)
    {
        while (writer.BaseStream.Position % 4 != 0)
        {
            writer.Write((byte)0);
        }
    }

    private static void WriteString(BinaryWriter writer, string text)
    {
        foreach (var character in text)
        {
            writer.Write((ushort)character);
        }

        writer.Write((ushort)0);
    }
}
