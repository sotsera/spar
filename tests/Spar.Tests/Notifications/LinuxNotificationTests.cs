using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Spar.Linux.Interop;
using Spar.Linux.Notifications;

namespace Spar.Tests.Notifications;

/// <summary>
/// The Linux host's notifications' pure parts (<c>docs/app-model.md</c> 3.26; decision "The registration spike's
/// proposals", items 8 and 9): the server's <c>Notify</c> and the portal's <c>AddNotification</c> in GVariant's text
/// format, which GLib parses to the methods' signatures, the exported object's path, and the clicks each way reports. A
/// click that is not exactly one Spar sent is dropped.
/// </summary>
[SupportedOSPlatform("linux")]
public sealed class LinuxNotificationTests
{
    private static readonly Notification Build = new("Build done", "a < b & c\nnext line")
    {
        Id = "build-7",
        Buttons = [new NotificationButton("open", "Open"), new NotificationButton("log", "It's the log")],
    };

    [Fact]
    public void Notify_carries_the_name_the_escaped_body_the_actions_and_the_desktop_entry()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The Linux host's notifications.");

        var text = NotificationMessages.Notify("Contoso Notes", 0, Build, "com.example.Notes", markup: true, actions: true);

        Assert.Equal(
            "('Contoso Notes', uint32 0, '', 'Build done', 'a &lt; b &amp; c\\u000anext line', " +
            "@as ['default', 'Build done', 'id=build-7&button=open', 'Open', 'id=build-7&button=log', 'It\\'s the log'], " +
            "@a{sv} {'desktop-entry': <'com.example.Notes'>}, -1)",
            text);
        Assert.True(ParsesAs(text, "(susssasa{sv}i)"));
    }

    [Fact]
    public void A_server_without_markup_or_actions_gets_the_body_as_written_and_no_buttons()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The Linux host's notifications.");

        var text = NotificationMessages.Notify("Notes", 42, Build, "com.example.Notes", markup: false, actions: false);

        Assert.Equal(
            "('Notes', uint32 42, '', 'Build done', 'a < b & c\\u000anext line', @as [], @a{sv} {'desktop-entry': <'com.example.Notes'>}, -1)",
            text);
        Assert.True(ParsesAs(text, "(susssasa{sv}i)"));
    }

    [Fact]
    public void AddNotification_carries_the_click_s_action_and_target_and_each_button_s()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The Linux host's notifications.");

        var text = NotificationMessages.AddNotification("build-7", Build);

        Assert.Equal(
            "('build-7', @a{sv} {'title': <'Build done'>, 'body': <'a < b & c\\u000anext line'>, " +
            "'default-action': <'app.notification'>, 'default-action-target': <'id=build-7'>, " +
            "'buttons': <@aa{sv} [{'label': <'Open'>, 'action': <'app.notification'>, 'target': <'id=build-7&button=open'>}, " +
            "{'label': <'It\\'s the log'>, 'action': <'app.notification'>, 'target': <'id=build-7&button=log'>}]>})",
            text);
        Assert.True(ParsesAs(text, "(sa{sv})"));

        var bare = NotificationMessages.AddNotification("spar-1", new Notification("Saved"));
        Assert.Equal("('spar-1', @a{sv} {'title': <'Saved'>, 'default-action': <'app.notification'>, 'default-action-target': <''>})", bare);
        Assert.True(ParsesAs(bare, "(sa{sv})"));
    }

    [Theory]
    [InlineData("com.example.Notes", "/com/example/Notes")]
    [InlineData("io.github.my-org.My-App", "/io/github/my_org/My_App")]
    public void The_application_object_s_path_is_the_app_id_s(string appId, string path)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The Linux host's notifications.");

        Assert.Equal(path, NotificationMessages.ObjectPath(appId));
    }

    [Theory]
    [InlineData("default", "build-7", "build-7", null)]
    [InlineData("default", null, null, null)]
    [InlineData("id=build-7&button=open", "build-7", "build-7", "open")]
    [InlineData("button=open", null, null, "open")]
    public void A_server_s_action_key_is_the_body_s_or_a_button_s_of_the_notification_clicked(string key, string? shownId, string? id, string? button)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The Linux host's notifications.");

        var activation = LinuxNotifications.ServerClick(key, shownId);

        Assert.NotNull(activation);
        Assert.Equal((id, button, false), (activation.Id, activation.Button, activation.IsFirstLaunch));
    }

    [Theory]
    [InlineData("id=other&button=open", "build-7")]
    [InlineData("button=open", "build-7")]
    [InlineData("id=build-7", "build-7")]
    [InlineData("open", "build-7")]
    [InlineData("id=build-7&button=../x", "build-7")]
    public void Any_other_action_key_is_dropped(string key, string? shownId)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The Linux host's notifications.");

        Assert.Null(LinuxNotifications.ServerClick(key, shownId));
    }

    [Fact]
    public void A_portal_click_is_Spar_s_one_action_with_a_target_Spar_wrote()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The Linux host's notifications.");

        var button = LinuxNotifications.PortalClick("notification", "id=build-7&button=open", isFirstLaunch: true);
        var body = LinuxNotifications.PortalClick("notification", "", isFirstLaunch: false);

        Assert.Equal(("build-7", "open", true), (button?.Id, button?.Button, button?.IsFirstLaunch));
        Assert.Equal((null, null, false), (body?.Id, body?.Button, body?.IsFirstLaunch));
        Assert.Null(LinuxNotifications.PortalClick("quit", "id=build-7", isFirstLaunch: false));
        Assert.Null(LinuxNotifications.PortalClick("notification", null, isFirstLaunch: false));
        Assert.Null(LinuxNotifications.PortalClick("notification", "id=a&id=b", isFirstLaunch: false));
    }

    /// <summary>Whether GLib parses <paramref name="text"/> to a value of <paramref name="type"/>.</summary>
    private static bool ParsesAs(string text, string type)
    {
        var value = GLib.Parse(text);
        try
        {
            return Marshal.PtrToStringUTF8(GLib.g_variant_get_type_string(value)) == type;
        }
        finally
        {
            GLib.g_variant_unref(value);
        }
    }
}
