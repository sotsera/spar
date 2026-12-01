using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Spar.Windows.Interop;

// The taskbar button's progress and overlay, declared flat from the Windows SDK's um/ShObjIdl_core.h as the file
// dialogs are (Interop/Shell.cs): every slot from 3, ITaskbarList's and ITaskbarList2's included, so the slot-order test
// reads it as the header does. Slots Spar never calls are placeholders.

internal static class TaskbarList
{
    public static readonly Guid Class = new("56FDF344-FD6D-11d0-958A-006097C9A090");

    /// <summary>The IID of <see cref="ITaskbarList3"/>, passed explicitly so nothing looks a type's GUID up at run time.</summary>
    public static readonly Guid Iid = new("ea1afb91-9e28-4b86-90e9-9e9f8a5eefaf");

    // TBPFLAG.
    public const int NoProgress = 0;
    public const int Indeterminate = 0x1;
    public const int Normal = 0x2;
    public const int Error = 0x4;
    public const int Paused = 0x8;
}

/// <summary>
/// <c>ITaskbarList3</c>, flat: <c>ITaskbarList</c>'s 3–7, <c>ITaskbarList2</c>'s 8, then its own 9–20. Called on the
/// UI thread of the window it changes, after the window's <c>TaskbarButtonCreated</c>.
/// </summary>
[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16, Options = ComInterfaceOptions.ComObjectWrapper)]
[Guid("ea1afb91-9e28-4b86-90e9-9e9f8a5eefaf")]
internal partial interface ITaskbarList3
{
    [PreserveSig] int HrInit();
    [PreserveSig] int Slot004_AddTab();
    [PreserveSig] int Slot005_DeleteTab();
    [PreserveSig] int Slot006_ActivateTab();
    [PreserveSig] int Slot007_SetActiveAlt();
    [PreserveSig] int Slot008_MarkFullscreenWindow();
    [PreserveSig] int SetProgressValue(nint window, ulong completed, ulong total);
    [PreserveSig] int SetProgressState(nint window, int flags);
    [PreserveSig] int Slot011_RegisterTab();
    [PreserveSig] int Slot012_UnregisterTab();
    [PreserveSig] int Slot013_SetTabOrder();
    [PreserveSig] int Slot014_SetTabActive();
    [PreserveSig] int Slot015_ThumbBarAddButtons();
    [PreserveSig] int Slot016_ThumbBarUpdateButtons();
    [PreserveSig] int Slot017_ThumbBarSetImageList();
    [PreserveSig] int SetOverlayIcon(nint window, nint icon, string? description);
}
