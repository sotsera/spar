using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Spar.Testing.BlackBox.Interop;

// UI Automation's client interfaces, hand-declared from the Windows SDK's UIAutomationClient.h (10.0.26100.0) with
// source-generated COM interop, so the black-box fixture runs under NativeAOT (skill "spar-native-interop"). Every slot
// of each vtable up to the last one called is declared in header order, unused ones as [PreserveSig] SlotNNN_Name
// placeholders; Spar.Tests checks each slot against the header. The fixture calls these interfaces, so each has the
// COM-object wrapper only, but for the one event handler it implements (IUIAutomationEventHandler), which has the
// managed-object wrapper only. A method that hands out an interface returns a raw pointer with one reference the caller
// owns (Uia.Take wraps it); conditions stay raw pointers, released by the caller.

/// <summary><c>IUIAutomation</c> (slots 3–33).</summary>
[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16, Options = ComInterfaceOptions.ComObjectWrapper)]
[Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee")]
internal partial interface IUIAutomation
{
    [PreserveSig] int Slot003_CompareElements();
    [PreserveSig] int Slot004_CompareRuntimeIds();

    /// <summary>The desktop of the calling thread, with one owned reference.</summary>
    nint GetRootElement();

    nint ElementFromHandle(nint window);

    [PreserveSig] int Slot007_ElementFromPoint();
    [PreserveSig] int Slot008_GetFocusedElement();
    [PreserveSig] int Slot009_GetRootElementBuildCache();
    [PreserveSig] int Slot010_ElementFromHandleBuildCache();
    [PreserveSig] int Slot011_ElementFromPointBuildCache();
    [PreserveSig] int Slot012_GetFocusedElementBuildCache();
    [PreserveSig] int Slot013_CreateTreeWalker();
    [PreserveSig] int Slot014_GetControlViewWalker();
    [PreserveSig] int Slot015_GetContentViewWalker();
    [PreserveSig] int Slot016_GetRawViewWalker();
    [PreserveSig] int Slot017_GetRawViewCondition();
    [PreserveSig] int Slot018_GetControlViewCondition();
    [PreserveSig] int Slot019_GetContentViewCondition();
    [PreserveSig] int Slot020_CreateCacheRequest();

    nint CreateTrueCondition();

    [PreserveSig] int Slot022_CreateFalseCondition();

    nint CreatePropertyCondition(int propertyId, Variant value);

    nint CreatePropertyConditionEx(int propertyId, Variant value, int flags);

    nint CreateAndCondition(nint condition1, nint condition2);

    [PreserveSig] int Slot026_CreateAndConditionFromArray();
    [PreserveSig] int Slot027_CreateAndConditionFromNativeArray();

    nint CreateOrCondition(nint condition1, nint condition2);

    [PreserveSig] int Slot029_CreateOrConditionFromArray();
    [PreserveSig] int Slot030_CreateOrConditionFromNativeArray();
    [PreserveSig] int Slot031_CreateNotCondition();

    /// <summary>Registers <paramref name="handler"/> (borrowed: UI Automation takes a reference of its own) for <paramref name="eventId"/> on <paramref name="element"/>.</summary>
    void AddAutomationEventHandler(int eventId, nint element, int scope, nint cacheRequest, nint handler);

    /// <summary>Unregisters <paramref name="handler"/>; returns once no call of it is in progress. A failure (the element's provider gone with its app) is the caller's to ignore.</summary>
    [PreserveSig]
    int RemoveAutomationEventHandler(int eventId, nint element, nint handler);
}

/// <summary>
/// <c>IUIAutomation2</c> (slots 3–59): IUIAutomation's slots, all placeholders here, then <c>AutoSetFocus</c>. The fixture
/// calls only <see cref="PutAutoSetFocus"/>, on each client object it creates.
/// </summary>
[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16, Options = ComInterfaceOptions.ComObjectWrapper)]
[Guid("34723aff-0c9d-49d0-9896-7ab52df8cd8a")]
internal partial interface IUIAutomation2
{
    [PreserveSig] int Slot003_CompareElements();
    [PreserveSig] int Slot004_CompareRuntimeIds();
    [PreserveSig] int Slot005_GetRootElement();
    [PreserveSig] int Slot006_ElementFromHandle();
    [PreserveSig] int Slot007_ElementFromPoint();
    [PreserveSig] int Slot008_GetFocusedElement();
    [PreserveSig] int Slot009_GetRootElementBuildCache();
    [PreserveSig] int Slot010_ElementFromHandleBuildCache();
    [PreserveSig] int Slot011_ElementFromPointBuildCache();
    [PreserveSig] int Slot012_GetFocusedElementBuildCache();
    [PreserveSig] int Slot013_CreateTreeWalker();
    [PreserveSig] int Slot014_GetControlViewWalker();
    [PreserveSig] int Slot015_GetContentViewWalker();
    [PreserveSig] int Slot016_GetRawViewWalker();
    [PreserveSig] int Slot017_GetRawViewCondition();
    [PreserveSig] int Slot018_GetControlViewCondition();
    [PreserveSig] int Slot019_GetContentViewCondition();
    [PreserveSig] int Slot020_CreateCacheRequest();
    [PreserveSig] int Slot021_CreateTrueCondition();
    [PreserveSig] int Slot022_CreateFalseCondition();
    [PreserveSig] int Slot023_CreatePropertyCondition();
    [PreserveSig] int Slot024_CreatePropertyConditionEx();
    [PreserveSig] int Slot025_CreateAndCondition();
    [PreserveSig] int Slot026_CreateAndConditionFromArray();
    [PreserveSig] int Slot027_CreateAndConditionFromNativeArray();
    [PreserveSig] int Slot028_CreateOrCondition();
    [PreserveSig] int Slot029_CreateOrConditionFromArray();
    [PreserveSig] int Slot030_CreateOrConditionFromNativeArray();
    [PreserveSig] int Slot031_CreateNotCondition();
    [PreserveSig] int Slot032_AddAutomationEventHandler();
    [PreserveSig] int Slot033_RemoveAutomationEventHandler();
    [PreserveSig] int Slot034_AddPropertyChangedEventHandlerNativeArray();
    [PreserveSig] int Slot035_AddPropertyChangedEventHandler();
    [PreserveSig] int Slot036_RemovePropertyChangedEventHandler();
    [PreserveSig] int Slot037_AddStructureChangedEventHandler();
    [PreserveSig] int Slot038_RemoveStructureChangedEventHandler();
    [PreserveSig] int Slot039_AddFocusChangedEventHandler();
    [PreserveSig] int Slot040_RemoveFocusChangedEventHandler();
    [PreserveSig] int Slot041_RemoveAllEventHandlers();
    [PreserveSig] int Slot042_IntNativeArrayToSafeArray();
    [PreserveSig] int Slot043_IntSafeArrayToNativeArray();
    [PreserveSig] int Slot044_RectToVariant();
    [PreserveSig] int Slot045_VariantToRect();
    [PreserveSig] int Slot046_SafeArrayToRectNativeArray();
    [PreserveSig] int Slot047_CreateProxyFactoryEntry();
    [PreserveSig] int Slot048_GetProxyFactoryMapping();
    [PreserveSig] int Slot049_GetPropertyProgrammaticName();
    [PreserveSig] int Slot050_GetPatternProgrammaticName();
    [PreserveSig] int Slot051_PollForPotentialSupportedPatterns();
    [PreserveSig] int Slot052_PollForPotentialSupportedProperties();
    [PreserveSig] int Slot053_CheckNotSupported();
    [PreserveSig] int Slot054_GetReservedNotSupportedValue();
    [PreserveSig] int Slot055_GetReservedMixedAttributeValue();
    [PreserveSig] int Slot056_ElementFromIAccessible();
    [PreserveSig] int Slot057_ElementFromIAccessibleBuildCache();
    [PreserveSig] int Slot058_GetAutoSetFocus();

    /// <summary>
    /// Whether the object's action methods (Invoke, the Value pattern's SetValue, …) first give the element the focus, which
    /// brings its window to the foreground; a <c>BOOL</c>, true by default, held per client object.
    /// </summary>
    void PutAutoSetFocus(int autoSetFocus);
}

/// <summary><c>IUIAutomationElement</c> (slots 3–45).</summary>
[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16, Options = ComInterfaceOptions.ComObjectWrapper)]
[Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e")]
internal partial interface IUIAutomationElement
{
    /// <summary>Gives the element the keyboard focus (and its window the foreground): no input is sent.</summary>
    void SetFocus();

    [PreserveSig] int Slot004_GetRuntimeId();

    /// <summary>The first match, or 0 when there is none (<c>S_OK</c> with a null element).</summary>
    nint FindFirst(int scope, nint condition);

    nint FindAll(int scope, nint condition);

    [PreserveSig] int Slot007_FindFirstBuildCache();
    [PreserveSig] int Slot008_FindAllBuildCache();
    [PreserveSig] int Slot009_BuildUpdatedCache();

    Variant GetCurrentPropertyValue(int propertyId);

    [PreserveSig] int Slot011_GetCurrentPropertyValueEx();
    [PreserveSig] int Slot012_GetCachedPropertyValue();
    [PreserveSig] int Slot013_GetCachedPropertyValueEx();
    [PreserveSig] int Slot014_GetCurrentPatternAs();
    [PreserveSig] int Slot015_GetCachedPatternAs();

    /// <summary>The pattern's object (an <c>IUnknown</c> with one owned reference), or 0 when the element has none.</summary>
    nint GetCurrentPattern(int patternId);

    [PreserveSig] int Slot017_GetCachedPattern();
    [PreserveSig] int Slot018_GetCachedParent();
    [PreserveSig] int Slot019_GetCachedChildren();

    int GetCurrentProcessId();

    int GetCurrentControlType();

    [return: MarshalAs(UnmanagedType.BStr)]
    string GetCurrentLocalizedControlType();

    [return: MarshalAs(UnmanagedType.BStr)]
    string GetCurrentName();

    [PreserveSig] int Slot024_GetCurrentAcceleratorKey();
    [PreserveSig] int Slot025_GetCurrentAccessKey();
    [PreserveSig] int Slot026_GetCurrentHasKeyboardFocus();
    [PreserveSig] int Slot027_GetCurrentIsKeyboardFocusable();

    int GetCurrentIsEnabled();

    [return: MarshalAs(UnmanagedType.BStr)]
    string GetCurrentAutomationId();

    [return: MarshalAs(UnmanagedType.BStr)]
    string GetCurrentClassName();

    [PreserveSig] int Slot031_GetCurrentHelpText();
    [PreserveSig] int Slot032_GetCurrentCulture();
    [PreserveSig] int Slot033_GetCurrentIsControlElement();
    [PreserveSig] int Slot034_GetCurrentIsContentElement();
    [PreserveSig] int Slot035_GetCurrentIsPassword();

    nint GetCurrentNativeWindowHandle();

    [PreserveSig] int Slot037_GetCurrentItemType();

    int GetCurrentIsOffscreen();

    [PreserveSig] int Slot039_GetCurrentOrientation();
    [PreserveSig] int Slot040_GetCurrentFrameworkId();
    [PreserveSig] int Slot041_GetCurrentIsRequiredForForm();
    [PreserveSig] int Slot042_GetCurrentItemStatus();
    /// <summary>The element's rectangle on the screen, in physical pixels; empty when it has none.</summary>
    UiaRect GetCurrentBoundingRectangle();

    [PreserveSig] int Slot044_GetCurrentLabeledBy();

    [return: MarshalAs(UnmanagedType.BStr)]
    string GetCurrentAriaRole();
}

/// <summary><c>IUIAutomationElementArray</c> (slots 3–4).</summary>
[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16, Options = ComInterfaceOptions.ComObjectWrapper)]
[Guid("14314595-b4bc-4055-95f2-58f2e42c9855")]
internal partial interface IUIAutomationElementArray
{
    int GetLength();

    nint GetElement(int index);
}

/// <summary><c>IUIAutomationInvokePattern</c> (slot 3).</summary>
[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16, Options = ComInterfaceOptions.ComObjectWrapper)]
[Guid("fb377fbe-8ea6-46d5-9c73-6499642d3059")]
internal partial interface IUIAutomationInvokePattern
{
    void Invoke();
}

/// <summary>
/// <c>IUIAutomationEventHandler</c> (slot 3), the one interface the fixture implements: UI Automation calls it on a thread
/// of its own, with the sender borrowed for the call.
/// </summary>
[GeneratedComInterface(Options = ComInterfaceOptions.ManagedObjectWrapper)]
[Guid("146c3c17-f12e-4e22-8c27-f894b9b79c69")]
internal partial interface IUIAutomationEventHandler
{
    void HandleAutomationEvent(nint sender, int eventId);
}

/// <summary><c>IUIAutomationValuePattern</c> (slots 3–4).</summary>
[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16, Options = ComInterfaceOptions.ComObjectWrapper)]
[Guid("a94cd8b1-0844-4cd6-9d2d-640537ab39e9")]
internal partial interface IUIAutomationValuePattern
{
    [PreserveSig] int Slot003_SetValue();

    [return: MarshalAs(UnmanagedType.BStr)]
    string GetCurrentValue();
}

/// <summary><c>IUIAutomationWindowPattern</c> (slot 3): <c>Close</c> asks the window to close, as its close button does.</summary>
[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16, Options = ComInterfaceOptions.ComObjectWrapper)]
[Guid("0faef453-9208-43ef-bbb2-3b485177864f")]
internal partial interface IUIAutomationWindowPattern
{
    void Close();
}

/// <summary>
/// A <c>VARIANT</c> as UI Automation passes it, by value: the type, three reserved words and the value, 24 bytes on
/// 64-bit Windows (16 on 32-bit). Only <c>VT_I4</c>, <c>VT_BOOL</c> and <c>VT_BSTR</c> are written or read.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal partial struct Variant
{
    public const ushort Empty = 0;
    public const ushort Int32 = 3;
    public const ushort String = 8;
    public const ushort Boolean = 11;

    public ushort Type;
    public ushort Reserved1;
    public ushort Reserved2;
    public ushort Reserved3;
    public nint Value;
    public nint Extra;

    public static Variant FromInt32(int value) => new() { Type = Int32, Value = value };

    /// <summary>A <c>VT_BSTR</c> whose string the caller frees with <see cref="Clear"/> after the call.</summary>
    public static Variant FromString(string value) => new() { Type = String, Value = Marshal.StringToBSTR(value) };

    /// <summary>The string a <c>VT_BSTR</c> holds; null for any other type.</summary>
    public readonly string? AsString() => Type == String && Value != 0 ? Marshal.PtrToStringBSTR(Value) : null;

    /// <summary>Frees what the variant owns (<c>VariantClear</c>) and leaves it empty.</summary>
    public static unsafe void Clear(ref Variant variant)
    {
        fixed (Variant* pointer = &variant)
        {
            _ = VariantClear(pointer);
        }
    }

    [LibraryImport("oleaut32")]
    private static unsafe partial int VariantClear(Variant* variant);
}

/// <summary>A <c>RECT</c> as UI Automation returns it: left, top, right and bottom, in physical screen pixels.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct UiaRect
{
    public int Left;
    public int Top;
    public int Right;
    public int Bottom;

    public readonly int Width => Right - Left;

    public readonly int Height => Bottom - Top;

    public readonly bool IsEmpty => Width <= 0 || Height <= 0;

    public override readonly string ToString() => $"[{Left},{Top},{Right},{Bottom}]";
}

/// <summary>
/// <c>IUIAutomationLegacyIAccessiblePattern</c> (slot 3): <c>Select</c> with <c>SELFLAG_TAKEFOCUS</c> asks the element's
/// provider for the focus, as <c>IAccessible::accSelect</c> does.
/// </summary>
[GeneratedComInterface(Options = ComInterfaceOptions.ComObjectWrapper)]
[Guid("828055ad-355b-4435-86d5-3b51c14a9b1b")]
internal partial interface IUIAutomationLegacyIAccessiblePattern
{
    void Select(int flagsSelect);
}
