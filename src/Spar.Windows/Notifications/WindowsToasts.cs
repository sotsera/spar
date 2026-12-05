using System.Runtime.InteropServices;
using System.Text;
using Spar.Notifications;
using Spar.Windows.Interop;

namespace Spar.Windows.Notifications;

/// <summary>
/// The app's notifications on Windows (<c>docs/app-model.md</c> 3.26): toasts through the WinRT notification platform,
/// called through hand-declared COM (<see cref="Toasts"/>) on a pool thread, never on a window's UI thread. Each toast
/// carries its id and its buttons' in <c>launch</c> and <c>arguments</c> (<see cref="NotificationArguments"/>), which a
/// click hands to the app's COM activator (<see cref="ToastActivator"/>). Its tag is the notification's id, so a later
/// one replaces it and <c>RemoveAsync</c> finds it, in a group of Spar's own.
/// </summary>
internal sealed class WindowsToasts(string appUserModelId, string? unavailable) : INativeNotifications
{
    /// <summary>The group every toast of the app is in.</summary>
    private const string Group = "spar";

    public string? Unavailable { get; } = unavailable;

    /// <summary>The AppUserModelID the toasts are sent under, which a click names.</summary>
    public string AppUserModelId => appUserModelId;

    public Task<Result<NotificationError>> ShowAsync(Notification notification, CancellationToken cancellationToken) =>
        Task.Run(() => Show(notification), cancellationToken);

    public Task RemoveAsync(string id, CancellationToken cancellationToken) =>
        Task.Run(() => Remove(id), cancellationToken);

    /// <summary>The toast's XML: its text, its buttons, and what a click hands back, escaped for XML.</summary>
    internal static string Xml(Notification notification)
    {
        var xml = new StringBuilder("<toast launch=\"");
        Escape(xml, NotificationArguments.Write(notification.Id, null)).Append("\"><visual><binding template=\"ToastGeneric\"><text>");
        Escape(xml, notification.Title).Append("</text>");
        if (!string.IsNullOrEmpty(notification.Body))
        {
            Escape(xml.Append("<text>"), notification.Body).Append("</text>");
        }

        xml.Append("</binding></visual>");
        if (notification.Buttons.Count > 0)
        {
            xml.Append("<actions>");
            foreach (var button in notification.Buttons)
            {
                Escape(xml.Append("<action content=\""), button.Label).Append("\" arguments=\"");
                Escape(xml, NotificationArguments.Write(notification.Id, button.Id)).Append("\"/>");
            }

            xml.Append("</actions>");
        }

        return xml.Append("</toast>").ToString();
    }

    private Result<NotificationError> Show(Notification notification)
    {
        try
        {
            EnsureMta();
            var toast = CreateToast(Xml(notification), notification.Id ?? Guid.NewGuid().ToString("N"));
            try
            {
                var notifier = Notifier();
                try
                {
                    notifier.Show(toast);
                }
                finally
                {
                    Com.Release(notifier);
                }
            }
            finally
            {
                Marshal.Release(toast);
            }

            return Result.Success;
        }
        catch (Exception exception) when (exception is COMException or InvalidCastException)
        {
            return new NotificationError.Failed($"Windows refused the toast ({Describe(exception)}).");
        }
    }

    private void Remove(string id)
    {
        try
        {
            EnsureMta();
            var manager = Factory<IToastNotificationManagerStatics2>(Toasts.ManagerClass, Toasts.IidManagerStatics2);
            IToastNotificationHistory? history = null;
            try
            {
                history = Com.Take<IToastNotificationHistory>(manager.GetHistory());
                using var tag = new WinRtString(id);
                using var group = new WinRtString(Group);
                using var app = new WinRtString(appUserModelId);
                history.RemoveGroupedTagWithId(tag.Handle, group.Handle, app.Handle);
            }
            finally
            {
                Com.Release(history);
                Com.Release(manager);
            }
        }
        catch (COMException)
        {
            // Nothing to take away: a toast the user dismissed, or one that was never shown, is not an error.
        }
    }

    /// <summary>A toast for this XML, tagged and grouped; the pointer is <c>IToastNotification</c>, with one reference the caller owns.</summary>
    private static nint CreateToast(string xml, string tag)
    {
        var document = Activate(Toasts.XmlDocumentClass);
        try
        {
            var io = Com.Borrow<IXmlDocumentIO>(document);
            try
            {
                using var text = new WinRtString(xml);
                io.LoadXml(text.Handle);
            }
            finally
            {
                Com.Release(io);
            }

            var factory = Factory<IToastNotificationFactory>(Toasts.NotificationClass, Toasts.IidNotificationFactory);
            nint toast;
            try
            {
                Marshal.ThrowExceptionForHR(Marshal.QueryInterface(document, Toasts.IidXmlDocument, out var content));
                try
                {
                    toast = factory.CreateToastNotification(content);
                }
                finally
                {
                    Marshal.Release(content);
                }
            }
            finally
            {
                Com.Release(factory);
            }

            Tag(toast, tag);
            return toast;
        }
        finally
        {
            Marshal.Release(document);
        }
    }

    private static void Tag(nint toast, string tag)
    {
        var tagged = Com.Borrow<IToastNotification2>(toast);
        try
        {
            using var tagText = new WinRtString(tag);
            using var group = new WinRtString(Group);
            tagged.PutTag(tagText.Handle);
            tagged.PutGroup(group.Handle);
        }
        finally
        {
            Com.Release(tagged);
        }
    }

    private IToastNotifier Notifier()
    {
        var manager = Factory<IToastNotificationManagerStatics>(Toasts.ManagerClass, Toasts.IidManagerStatics);
        try
        {
            using var id = new WinRtString(appUserModelId);
            return Com.Take<IToastNotifier>(manager.CreateToastNotifierWithId(id.Handle));
        }
        finally
        {
            Com.Release(manager);
        }
    }

    /// <summary>An instance of a WinRT class; the pointer is its <c>IInspectable</c>, with one reference the caller owns.</summary>
    private static nint Activate(string className)
    {
        using var name = new WinRtString(className);
        Marshal.ThrowExceptionForHR(ToastNative.RoActivateInstance(name.Handle, out var instance));
        return instance;
    }

    private static T Factory<T>(string className, Guid iid)
        where T : class
    {
        using var name = new WinRtString(className);
        Marshal.ThrowExceptionForHR(ToastNative.RoGetActivationFactory(name.Handle, iid, out var factory));
        return Com.Take<T>(factory);
    }

    /// <summary>
    /// Joins the process's multithreaded apartment, where the notification platform's objects live; a pool thread may
    /// not have joined it yet. Already joined is <c>S_FALSE</c>, which is fine.
    /// </summary>
    private static void EnsureMta() => Marshal.ThrowExceptionForHR(ToastNative.CoInitializeEx(0, ToastNative.MultiThreaded));

    private static StringBuilder Escape(StringBuilder xml, string text)
    {
        foreach (var c in text)
        {
            _ = c switch
            {
                '&' => xml.Append("&amp;"),
                '<' => xml.Append("&lt;"),
                '>' => xml.Append("&gt;"),
                '"' => xml.Append("&quot;"),
                '\'' => xml.Append("&apos;"),
                _ => xml.Append(c),
            };
        }

        return xml;
    }

    private static string Describe(Exception exception) =>
        exception is COMException com ? $"0x{com.HResult:X8}" : exception.GetType().Name;
}
