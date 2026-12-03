using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Spar.Windows.Interop;

// Find in page, hand-declared from WebView2.h (see WebView2.Environment.cs for the rules): ICoreWebView2_28's get_Find
// and ICoreWebView2Environment15's CreateFindOptions, stable since Runtime 139.0.3405.78, Spar's minimum
// (docs/evidence/webview2-flags). The two flat interfaces repeat every earlier slot as a placeholder.

/// <summary><c>ICoreWebView2_28</c>, flat: every slot of ICoreWebView2 and _2 to _27 as placeholders, then _28's <c>get_Find</c> (135).</summary>
[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16, Options = ComInterfaceOptions.ComObjectWrapper)]
[Guid("62e50381-5bf5-51a8-aae0-f20a3a9c8a90")]
internal partial interface ICoreWebView2_28
{
    // ICoreWebView2
    [PreserveSig] int Slot003_GetSettings();
    [PreserveSig] int Slot004_GetSource();
    [PreserveSig] int Slot005_Navigate();
    [PreserveSig] int Slot006_NavigateToString();
    [PreserveSig] int Slot007_AddNavigationStarting();
    [PreserveSig] int Slot008_RemoveNavigationStarting();
    [PreserveSig] int Slot009_AddContentLoading();
    [PreserveSig] int Slot010_RemoveContentLoading();
    [PreserveSig] int Slot011_AddSourceChanged();
    [PreserveSig] int Slot012_RemoveSourceChanged();
    [PreserveSig] int Slot013_AddHistoryChanged();
    [PreserveSig] int Slot014_RemoveHistoryChanged();
    [PreserveSig] int Slot015_AddNavigationCompleted();
    [PreserveSig] int Slot016_RemoveNavigationCompleted();
    [PreserveSig] int Slot017_AddFrameNavigationStarting();
    [PreserveSig] int Slot018_RemoveFrameNavigationStarting();
    [PreserveSig] int Slot019_AddFrameNavigationCompleted();
    [PreserveSig] int Slot020_RemoveFrameNavigationCompleted();
    [PreserveSig] int Slot021_AddScriptDialogOpening();
    [PreserveSig] int Slot022_RemoveScriptDialogOpening();
    [PreserveSig] int Slot023_AddPermissionRequested();
    [PreserveSig] int Slot024_RemovePermissionRequested();
    [PreserveSig] int Slot025_AddProcessFailed();
    [PreserveSig] int Slot026_RemoveProcessFailed();
    [PreserveSig] int Slot027_AddScriptToExecuteOnDocumentCreated();
    [PreserveSig] int Slot028_RemoveScriptToExecuteOnDocumentCreated();
    [PreserveSig] int Slot029_ExecuteScript();
    [PreserveSig] int Slot030_CapturePreview();
    [PreserveSig] int Slot031_Reload();
    [PreserveSig] int Slot032_PostWebMessageAsJson();
    [PreserveSig] int Slot033_PostWebMessageAsString();
    [PreserveSig] int Slot034_AddWebMessageReceived();
    [PreserveSig] int Slot035_RemoveWebMessageReceived();
    [PreserveSig] int Slot036_CallDevToolsProtocolMethod();
    [PreserveSig] int Slot037_GetBrowserProcessId();
    [PreserveSig] int Slot038_GetCanGoBack();
    [PreserveSig] int Slot039_GetCanGoForward();
    [PreserveSig] int Slot040_GoBack();
    [PreserveSig] int Slot041_GoForward();
    [PreserveSig] int Slot042_GetDevToolsProtocolEventReceiver();
    [PreserveSig] int Slot043_Stop();
    [PreserveSig] int Slot044_AddNewWindowRequested();
    [PreserveSig] int Slot045_RemoveNewWindowRequested();
    [PreserveSig] int Slot046_AddDocumentTitleChanged();
    [PreserveSig] int Slot047_RemoveDocumentTitleChanged();
    [PreserveSig] int Slot048_GetDocumentTitle();
    [PreserveSig] int Slot049_AddHostObjectToScript();
    [PreserveSig] int Slot050_RemoveHostObjectFromScript();
    [PreserveSig] int Slot051_OpenDevToolsWindow();
    [PreserveSig] int Slot052_AddContainsFullScreenElementChanged();
    [PreserveSig] int Slot053_RemoveContainsFullScreenElementChanged();
    [PreserveSig] int Slot054_GetContainsFullScreenElement();
    [PreserveSig] int Slot055_AddWebResourceRequested();
    [PreserveSig] int Slot056_RemoveWebResourceRequested();
    [PreserveSig] int Slot057_AddWebResourceRequestedFilter();
    [PreserveSig] int Slot058_RemoveWebResourceRequestedFilter();
    [PreserveSig] int Slot059_AddWindowCloseRequested();
    [PreserveSig] int Slot060_RemoveWindowCloseRequested();
    // ICoreWebView2_2
    [PreserveSig] int Slot061_AddWebResourceResponseReceived();
    [PreserveSig] int Slot062_RemoveWebResourceResponseReceived();
    [PreserveSig] int Slot063_NavigateWithWebResourceRequest();
    [PreserveSig] int Slot064_AddDOMContentLoaded();
    [PreserveSig] int Slot065_RemoveDOMContentLoaded();
    [PreserveSig] int Slot066_GetCookieManager();
    [PreserveSig] int Slot067_GetEnvironment();
    // ICoreWebView2_3
    [PreserveSig] int Slot068_TrySuspend();
    [PreserveSig] int Slot069_Resume();
    [PreserveSig] int Slot070_GetIsSuspended();
    [PreserveSig] int Slot071_SetVirtualHostNameToFolderMapping();
    [PreserveSig] int Slot072_ClearVirtualHostNameToFolderMapping();
    // ICoreWebView2_4
    [PreserveSig] int Slot073_AddFrameCreated();
    [PreserveSig] int Slot074_RemoveFrameCreated();
    [PreserveSig] int Slot075_AddDownloadStarting();
    [PreserveSig] int Slot076_RemoveDownloadStarting();
    // ICoreWebView2_5
    [PreserveSig] int Slot077_AddClientCertificateRequested();
    [PreserveSig] int Slot078_RemoveClientCertificateRequested();
    // ICoreWebView2_6
    [PreserveSig] int Slot079_OpenTaskManagerWindow();
    // ICoreWebView2_7
    [PreserveSig] int Slot080_PrintToPdf();
    // ICoreWebView2_8
    [PreserveSig] int Slot081_AddIsMutedChanged();
    [PreserveSig] int Slot082_RemoveIsMutedChanged();
    [PreserveSig] int Slot083_GetIsMuted();
    [PreserveSig] int Slot084_PutIsMuted();
    [PreserveSig] int Slot085_AddIsDocumentPlayingAudioChanged();
    [PreserveSig] int Slot086_RemoveIsDocumentPlayingAudioChanged();
    [PreserveSig] int Slot087_GetIsDocumentPlayingAudio();
    // ICoreWebView2_9
    [PreserveSig] int Slot088_AddIsDefaultDownloadDialogOpenChanged();
    [PreserveSig] int Slot089_RemoveIsDefaultDownloadDialogOpenChanged();
    [PreserveSig] int Slot090_GetIsDefaultDownloadDialogOpen();
    [PreserveSig] int Slot091_OpenDefaultDownloadDialog();
    [PreserveSig] int Slot092_CloseDefaultDownloadDialog();
    [PreserveSig] int Slot093_GetDefaultDownloadDialogCornerAlignment();
    [PreserveSig] int Slot094_PutDefaultDownloadDialogCornerAlignment();
    [PreserveSig] int Slot095_GetDefaultDownloadDialogMargin();
    [PreserveSig] int Slot096_PutDefaultDownloadDialogMargin();
    // ICoreWebView2_10
    [PreserveSig] int Slot097_AddBasicAuthenticationRequested();
    [PreserveSig] int Slot098_RemoveBasicAuthenticationRequested();
    // ICoreWebView2_11
    [PreserveSig] int Slot099_CallDevToolsProtocolMethodForSession();
    [PreserveSig] int Slot100_AddContextMenuRequested();
    [PreserveSig] int Slot101_RemoveContextMenuRequested();
    // ICoreWebView2_12
    [PreserveSig] int Slot102_AddStatusBarTextChanged();
    [PreserveSig] int Slot103_RemoveStatusBarTextChanged();
    [PreserveSig] int Slot104_GetStatusBarText();
    // ICoreWebView2_13
    [PreserveSig] int Slot105_GetProfile();
    // ICoreWebView2_14
    [PreserveSig] int Slot106_AddServerCertificateErrorDetected();
    [PreserveSig] int Slot107_RemoveServerCertificateErrorDetected();
    [PreserveSig] int Slot108_ClearServerCertificateErrorActions();
    // ICoreWebView2_15
    [PreserveSig] int Slot109_AddFaviconChanged();
    [PreserveSig] int Slot110_RemoveFaviconChanged();
    [PreserveSig] int Slot111_GetFaviconUri();
    [PreserveSig] int Slot112_GetFavicon();
    // ICoreWebView2_16
    [PreserveSig] int Slot113_Print();
    [PreserveSig] int Slot114_ShowPrintUI();
    [PreserveSig] int Slot115_PrintToPdfStream();
    // ICoreWebView2_17
    [PreserveSig] int Slot116_PostSharedBufferToScript();
    // ICoreWebView2_18
    [PreserveSig] int Slot117_AddLaunchingExternalUriScheme();
    [PreserveSig] int Slot118_RemoveLaunchingExternalUriScheme();
    // ICoreWebView2_19
    [PreserveSig] int Slot119_GetMemoryUsageTargetLevel();
    [PreserveSig] int Slot120_PutMemoryUsageTargetLevel();
    // ICoreWebView2_20
    [PreserveSig] int Slot121_GetFrameId();
    // ICoreWebView2_21
    [PreserveSig] int Slot122_ExecuteScriptWithResult();
    // ICoreWebView2_22
    [PreserveSig] int Slot123_AddWebResourceRequestedFilterWithRequestSourceKinds();
    [PreserveSig] int Slot124_RemoveWebResourceRequestedFilterWithRequestSourceKinds();
    // ICoreWebView2_23
    [PreserveSig] int Slot125_PostWebMessageAsJsonWithAdditionalObjects();
    // ICoreWebView2_24
    [PreserveSig] int Slot126_AddNotificationReceived();
    [PreserveSig] int Slot127_RemoveNotificationReceived();
    // ICoreWebView2_25
    [PreserveSig] int Slot128_AddSaveAsUIShowing();
    [PreserveSig] int Slot129_RemoveSaveAsUIShowing();
    [PreserveSig] int Slot130_ShowSaveAsUI();
    // ICoreWebView2_26
    [PreserveSig] int Slot131_AddSaveFileSecurityCheckStarting();
    [PreserveSig] int Slot132_RemoveSaveFileSecurityCheckStarting();
    // ICoreWebView2_27
    [PreserveSig] int Slot133_AddScreenCaptureStarting();
    [PreserveSig] int Slot134_RemoveScreenCaptureStarting();
    // ICoreWebView2_28

    /// <summary>The view's find session; one reference the caller owns.</summary>
    nint GetFind();
}

/// <summary><c>ICoreWebView2Environment15</c>, flat: as <see cref="ICoreWebView2Environment13"/>, then _14 26–28, _15 29.</summary>
[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16, Options = ComInterfaceOptions.ComObjectWrapper)]
[Guid("2ac5ebfb-e654-5961-a667-7971885c7b27")]
internal partial interface ICoreWebView2Environment15
{
    // ICoreWebView2Environment
    [PreserveSig] int Slot003_CreateCoreWebView2Controller();
    [PreserveSig] int Slot004_CreateWebResourceResponse();
    [PreserveSig] int Slot005_GetBrowserVersionString();
    [PreserveSig] int Slot006_AddNewBrowserVersionAvailable();
    [PreserveSig] int Slot007_RemoveNewBrowserVersionAvailable();
    // ICoreWebView2Environment2
    [PreserveSig] int Slot008_CreateWebResourceRequest();
    // ICoreWebView2Environment3
    [PreserveSig] int Slot009_CreateCoreWebView2CompositionController();
    [PreserveSig] int Slot010_CreateCoreWebView2PointerInfo();
    // ICoreWebView2Environment4
    [PreserveSig] int Slot011_GetAutomationProviderForWindow();
    // ICoreWebView2Environment5
    [PreserveSig] int Slot012_AddBrowserProcessExited();
    [PreserveSig] int Slot013_RemoveBrowserProcessExited();
    // ICoreWebView2Environment6
    [PreserveSig] int Slot014_CreatePrintSettings();
    // ICoreWebView2Environment7
    [PreserveSig] int Slot015_GetUserDataFolder();
    // ICoreWebView2Environment8
    [PreserveSig] int Slot016_AddProcessInfosChanged();
    [PreserveSig] int Slot017_RemoveProcessInfosChanged();
    [PreserveSig] int Slot018_GetProcessInfos();
    // ICoreWebView2Environment9
    [PreserveSig] int Slot019_CreateContextMenuItem();
    // ICoreWebView2Environment10
    [PreserveSig] int Slot020_CreateCoreWebView2ControllerOptions();
    [PreserveSig] int Slot021_CreateCoreWebView2ControllerWithOptions();
    [PreserveSig] int Slot022_CreateCoreWebView2CompositionControllerWithOptions();
    // ICoreWebView2Environment11
    [PreserveSig] int Slot023_GetFailureReportFolderPath();
    // ICoreWebView2Environment12
    [PreserveSig] int Slot024_CreateSharedBuffer();
    // ICoreWebView2Environment13
    [PreserveSig] int Slot025_GetProcessExtendedInfos();
    // ICoreWebView2Environment14
    [PreserveSig] int Slot026_CreateWebFileSystemFileHandle();
    [PreserveSig] int Slot027_CreateWebFileSystemDirectoryHandle();
    [PreserveSig] int Slot028_CreateObjectCollection();
    // ICoreWebView2Environment15

    /// <summary>New options for <see cref="ICoreWebView2Find.Start"/>; one reference the caller owns.</summary>
    nint CreateFindOptions();
}

/// <summary><c>ICoreWebView2Find</c> (slots 3–12): the matches' count and active index (1-based, 0 for none), and the moves.</summary>
[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16, Options = ComInterfaceOptions.ComObjectWrapper)]
[Guid("a3ec0f5f-ddbc-54ed-8546-af75a785b9a6")]
internal partial interface ICoreWebView2Find
{
    int GetActiveMatchIndex();
    int GetMatchCount();
    EventRegistrationToken AddActiveMatchIndexChanged(ICoreWebView2FindActiveMatchIndexChangedEventHandler eventHandler);
    void RemoveActiveMatchIndexChanged(EventRegistrationToken token);
    EventRegistrationToken AddMatchCountChanged(ICoreWebView2FindMatchCountChangedEventHandler eventHandler);
    void RemoveMatchCountChanged(EventRegistrationToken token);
    void Start(nint options, ICoreWebView2FindStartCompletedHandler handler);
    void FindNext();
    void FindPrevious();
    void Stop();
}

/// <summary><c>ICoreWebView2FindOptions</c> (slots 3–12): Spar sets the term, the case and the dialog's suppression.</summary>
[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16, Options = ComInterfaceOptions.ComObjectWrapper)]
[Guid("e82e3b2b-a4af-5bc6-94c6-18b44157a16c")]
internal partial interface ICoreWebView2FindOptions
{
    [PreserveSig] int Slot003_GetFindTerm();
    void PutFindTerm(string value);
    [PreserveSig] int Slot005_GetIsCaseSensitive();
    void PutIsCaseSensitive(int value);
    [PreserveSig] int Slot007_GetShouldHighlightAllMatches();
    void PutShouldHighlightAllMatches(int value);
    [PreserveSig] int Slot009_GetShouldMatchWord();
    [PreserveSig] int Slot010_PutShouldMatchWord();
    [PreserveSig] int Slot011_GetSuppressDefaultFindDialog();
    void PutSuppressDefaultFindDialog(int value);
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("6a90ecaf-44b0-5bd9-8f07-1967e17be9fb")]
internal partial interface ICoreWebView2FindStartCompletedHandler
{
    void Invoke(int errorCode);
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("0054f514-9a8e-5876-aed5-30b37f8c86a5")]
internal partial interface ICoreWebView2FindActiveMatchIndexChangedEventHandler
{
    void Invoke(nint sender, nint args);
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("da0d6827-4254-5b10-a6d9-412076afc9f3")]
internal partial interface ICoreWebView2FindMatchCountChangedEventHandler
{
    void Invoke(nint sender, nint args);
}

/// <summary>Completes when a search has started, with the count already final (M1b step 9), or fails with its HRESULT.</summary>
[GeneratedComClass]
internal sealed partial class FindStartCompleted : ICoreWebView2FindStartCompletedHandler
{
    private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Task => _completion.Task;

    public void Invoke(int errorCode)
    {
        if (errorCode < 0)
        {
            _completion.TrySetException(new WebView2Exception("ICoreWebView2Find::Start", errorCode));
            return;
        }

        _completion.TrySetResult();
    }
}
