using System.Globalization;
using System.Text;
using Spar.Notifications;

namespace Spar.Linux.Notifications;

/// <summary>
/// The D-Bus messages of the app's notifications on Linux, in GVariant's text format (decision "The registration
/// spike's proposals", items 8 and 9): the notification server's <c>Notify</c> outside a Flatpak, and the notification
/// portal's <c>AddNotification</c> inside one. Each click carries what <see cref="NotificationArguments"/> writes: an
/// fdo action's key (the body's is <c>default</c>, as servers expect), or the portal action's target.
/// </summary>
internal static class NotificationMessages
{
    /// <summary>The body's action key: servers treat it as the click on the notification itself.</summary>
    public const string DefaultAction = "default";

    /// <summary>The app's one action the portal activates (<c>org.freedesktop.Application.ActivateAction</c>), without its <c>app.</c> prefix.</summary>
    public const string PortalAction = "notification";

    /// <summary>
    /// <c>Notify</c>'s parameters (<c>susssasa{sv}i</c>): the app's name, the shown notification it replaces (0 for
    /// none), no icon name (the server takes the icon from the desktop entry), the title, the body (escaped where the
    /// server reads markup), the body's action and one per button (where the server shows actions), the
    /// <c>desktop-entry</c> hint and the server's own timeout.
    /// </summary>
    public static string Notify(string appName, uint replaces, Notification notification, string desktopEntry, bool markup, bool actions)
    {
        var body = notification.Body ?? "";
        var text = new StringBuilder("(");
        text.Append(Quote(appName)).Append(", uint32 ").Append(replaces.ToString(CultureInfo.InvariantCulture)).Append(", '', ");
        text.Append(Quote(notification.Title)).Append(", ").Append(Quote(markup ? EscapeMarkup(body) : body)).Append(", @as [");
        if (actions)
        {
            text.Append(Quote(DefaultAction)).Append(", ").Append(Quote(notification.Title));
            foreach (var button in notification.Buttons)
            {
                text.Append(", ").Append(Quote(NotificationArguments.Write(notification.Id, button.Id)));
                text.Append(", ").Append(Quote(button.Label));
            }
        }

        text.Append("], @a{sv} {'desktop-entry': <").Append(Quote(desktopEntry)).Append(">}, -1)");
        return text.ToString();
    }

    /// <summary>
    /// <c>AddNotification</c>'s parameters (<c>sa{sv}</c>): the portal's id, the title, the body, the click's action
    /// and target, and the buttons, each with the same action and a target of its own.
    /// </summary>
    public static string AddNotification(string portalId, Notification notification)
    {
        var action = Quote("app." + PortalAction);
        var text = new StringBuilder("(");
        text.Append(Quote(portalId)).Append(", @a{sv} {'title': <").Append(Quote(notification.Title)).Append('>');
        if (!string.IsNullOrEmpty(notification.Body))
        {
            text.Append(", 'body': <").Append(Quote(notification.Body)).Append('>');
        }

        text.Append(", 'default-action': <").Append(action).Append('>');
        text.Append(", 'default-action-target': <").Append(Quote(NotificationArguments.Write(notification.Id, null))).Append('>');
        if (notification.Buttons.Count > 0)
        {
            text.Append(", 'buttons': <@aa{sv} [");
            for (var i = 0; i < notification.Buttons.Count; i++)
            {
                var button = notification.Buttons[i];
                text.Append(i == 0 ? "{" : ", {");
                text.Append("'label': <").Append(Quote(button.Label)).Append(">, 'action': <").Append(action).Append(">, ");
                text.Append("'target': <").Append(Quote(NotificationArguments.Write(notification.Id, button.Id))).Append(">}");
            }

            text.Append("]>");
        }

        return text.Append("})").ToString();
    }

    /// <summary>The object path of the app's <c>org.freedesktop.Application</c>: its id with <c>/</c> for <c>.</c> and <c>_</c> for <c>-</c>.</summary>
    public static string ObjectPath(string appId) => "/" + appId.Replace('.', '/').Replace('-', '_');

    /// <summary>The body for a server that reads markup: <c>&amp;</c>, <c>&lt;</c> and <c>&gt;</c> as entities, so the text shows as written.</summary>
    public static string EscapeMarkup(string text) =>
        text.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal);

    /// <summary>A string in GVariant's text format.</summary>
    public static string Quote(string text) => LinuxTray.Quote(text);
}
