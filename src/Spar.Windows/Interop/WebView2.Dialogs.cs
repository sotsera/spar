using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Spar.Windows.Interop;

// The browser's script dialogs, hand-declared from WebView2.h (see WebView2.Environment.cs for the rules): with
// AreDefaultScriptDialogsEnabled off, ScriptDialogOpening hands the host every alert, confirm, prompt and
// beforeunload, which it answers later through a deferral. In the base set, so in every Runtime Spar supports.

/// <summary><c>COREWEBVIEW2_SCRIPT_DIALOG_KIND</c>.</summary>
internal enum ScriptDialogKind
{
    Alert = 0,
    Confirm = 1,
    Prompt = 2,
    BeforeUnload = 3,
}

/// <summary><c>ICoreWebView2ScriptDialogOpeningEventArgs</c>: slots 3–10.</summary>
[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16, Options = ComInterfaceOptions.ComObjectWrapper)]
[Guid("7390bb70-abe0-4843-9529-f143b31b03d6")]
internal partial interface ICoreWebView2ScriptDialogOpeningEventArgs
{
    string GetUri();
    int GetKind();
    string GetMessage();
    void Accept();
    string GetDefaultText();
    string GetResultText();
    void PutResultText(string resultText);
    nint GetDeferral();
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("ef381bf9-afa8-4e37-91c4-8ac48524bdfb")]
internal partial interface ICoreWebView2ScriptDialogOpeningEventHandler
{
    void Invoke(nint sender, nint args);
}
