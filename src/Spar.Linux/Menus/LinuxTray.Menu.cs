using System.Text;
using Spar.AppWindows;
using Spar.Linux.Interop;

namespace Spar.Linux;

/// <summary>
/// The tray's menu as <c>com.canonical.dbusmenu</c> (version 3), which the panel draws: a root (id 0) whose children
/// are the menu's items, numbered from 1 in their order, read fresh at each <c>GetLayout</c>; a change of the tooltip or
/// an item's state sends <c>LayoutUpdated</c> with a new revision. <c>Event</c> and <c>EventGroup</c> (which xfce4-panel
/// uses) take <c>clicked</c>; <c>AboutToShow</c> and <c>AboutToShowGroup</c> need no update.
/// </summary>
internal sealed partial class LinuxTray
{
    private const string Introspection = """
        <node>
          <interface name="org.kde.StatusNotifierItem">
            <method name="Activate"><arg name="x" type="i" direction="in"/><arg name="y" type="i" direction="in"/></method>
            <method name="SecondaryActivate"><arg name="x" type="i" direction="in"/><arg name="y" type="i" direction="in"/></method>
            <method name="ContextMenu"><arg name="x" type="i" direction="in"/><arg name="y" type="i" direction="in"/></method>
            <method name="Scroll"><arg name="delta" type="i" direction="in"/><arg name="orientation" type="s" direction="in"/></method>
            <property name="Category" type="s" access="read"/>
            <property name="Id" type="s" access="read"/>
            <property name="Title" type="s" access="read"/>
            <property name="Status" type="s" access="read"/>
            <property name="WindowId" type="i" access="read"/>
            <property name="IconName" type="s" access="read"/>
            <property name="IconPixmap" type="a(iiay)" access="read"/>
            <property name="IconThemePath" type="s" access="read"/>
            <property name="OverlayIconName" type="s" access="read"/>
            <property name="OverlayIconPixmap" type="a(iiay)" access="read"/>
            <property name="AttentionIconName" type="s" access="read"/>
            <property name="AttentionIconPixmap" type="a(iiay)" access="read"/>
            <property name="ToolTip" type="(sa(iiay)ss)" access="read"/>
            <property name="ItemIsMenu" type="b" access="read"/>
            <property name="Menu" type="o" access="read"/>
            <signal name="NewTitle"/>
            <signal name="NewIcon"/>
            <signal name="NewToolTip"/>
            <signal name="NewStatus"><arg name="status" type="s"/></signal>
          </interface>
          <interface name="com.canonical.dbusmenu">
            <method name="GetLayout">
              <arg name="parentId" type="i" direction="in"/><arg name="recursionDepth" type="i" direction="in"/>
              <arg name="propertyNames" type="as" direction="in"/>
              <arg name="revision" type="u" direction="out"/><arg name="layout" type="(ia{sv}av)" direction="out"/>
            </method>
            <method name="GetGroupProperties">
              <arg name="ids" type="ai" direction="in"/><arg name="propertyNames" type="as" direction="in"/>
              <arg name="properties" type="a(ia{sv})" direction="out"/>
            </method>
            <method name="GetProperty">
              <arg name="id" type="i" direction="in"/><arg name="name" type="s" direction="in"/>
              <arg name="value" type="v" direction="out"/>
            </method>
            <method name="Event">
              <arg name="id" type="i" direction="in"/><arg name="eventId" type="s" direction="in"/>
              <arg name="data" type="v" direction="in"/><arg name="timestamp" type="u" direction="in"/>
            </method>
            <method name="EventGroup">
              <arg name="events" type="a(isvu)" direction="in"/><arg name="idErrors" type="ai" direction="out"/>
            </method>
            <method name="AboutToShow">
              <arg name="id" type="i" direction="in"/><arg name="needUpdate" type="b" direction="out"/>
            </method>
            <method name="AboutToShowGroup">
              <arg name="ids" type="ai" direction="in"/>
              <arg name="updatesNeeded" type="ai" direction="out"/><arg name="idErrors" type="ai" direction="out"/>
            </method>
            <property name="Version" type="u" access="read"/>
            <property name="TextDirection" type="s" access="read"/>
            <property name="Status" type="s" access="read"/>
            <property name="IconThemePath" type="as" access="read"/>
            <signal name="ItemsPropertiesUpdated">
              <arg name="updatedProps" type="a(ia{sv})"/><arg name="removedProps" type="a(ias)"/>
            </signal>
            <signal name="LayoutUpdated"><arg name="revision" type="u"/><arg name="parent" type="i"/></signal>
            <signal name="ItemActivationRequested"><arg name="id" type="i"/><arg name="timestamp" type="u"/></signal>
          </interface>
        </node>
        """;

    /// <summary>The menu's methods (main loop); the answer is owned by the caller, 0 for no out arguments.</summary>
    private unsafe nint MenuCall(string method, nint parameters)
    {
        var items = _tray?.Menu() ?? [];
        switch (method)
        {
            case "GetLayout":
                var parent = Int(parameters, 0);
                return Parse($"(uint32 {Volatile.Read(ref _revision)}, {Layout(items, parent)})");
            case "GetGroupProperties":
                var ids = Ints(GLib.g_variant_get_child_value(parameters, 0));
                var known = ids.Where(id => id >= 1 && id <= items.Count).Select(id => $"({id}, {Properties(items[id - 1])})").ToList();
                return Parse(known.Count == 0 ? "(@a(ia{sv}) [],)" : $"([{string.Join(", ", known)}],)");
            case "GetProperty":
                return Parse($"(<{PropertyOf(items, Int(parameters, 0), StringAt(parameters, 1))}>,)");
            case "Event":
                Clicked(items, Int(parameters, 0), StringAt(parameters, 1));
                return 0;
            case "EventGroup":
                EventGroup(items, parameters);
                return Parse("(@ai [],)");
            case "AboutToShow":
                return Parse("(false,)");
            case "AboutToShowGroup":
                return Parse("(@ai [], @ai [])");
            default:
                return 0;
        }
    }

    /// <summary>The root with every item, or one item without children; ids are an item's place from 1.</summary>
    private static string Layout(IReadOnlyList<MenuItem> items, int parent)
    {
        if (parent >= 1 && parent <= items.Count)
        {
            return $"({parent}, {Properties(items[parent - 1])}, @av [])";
        }

        var children = items.Select((item, index) => $"<({index + 1}, {Properties(item)}, @av [])>").ToList();
        var list = children.Count == 0 ? "@av []" : $"[{string.Join(", ", children)}]";
        return $"(0, {{'children-display': <'submenu'>}}, {list})";
    }

    /// <summary>An item's properties: a separator's type, or its label (an underscore doubled, since one marks the access key), state and check mark.</summary>
    private static string Properties(MenuItem item)
    {
        if (item.IsSeparator)
        {
            return "{'type': <'separator'>}";
        }

        var text = new StringBuilder("{'label': <")
            .Append(Quote(item.Label.Replace("_", "__", StringComparison.Ordinal)))
            .Append(">, 'enabled': <").Append(item.Enabled ? "true" : "false").Append('>');
        if (item.Checked)
        {
            text.Append(", 'toggle-type': <'checkmark'>, 'toggle-state': <1>");
        }

        return text.Append('}').ToString();
    }

    private static string PropertyOf(IReadOnlyList<MenuItem> items, int id, string name)
    {
        if (id < 1 || id > items.Count)
        {
            return "''";
        }

        var item = items[id - 1];
        return name switch
        {
            "label" => Quote(item.Label),
            "enabled" => item.Enabled ? "true" : "false",
            "type" => item.IsSeparator ? "'separator'" : "'standard'",
            _ => "''",
        };
    }

    /// <summary>A <c>clicked</c> event on an item: the tray's choice, by the item's id in the menu read now.</summary>
    private void Clicked(IReadOnlyList<MenuItem> items, int id, string eventId)
    {
        if (eventId == "clicked" && id >= 1 && id <= items.Count && !items[id - 1].IsSeparator)
        {
            _ = _tray?.Choose(items[id - 1].Id);
        }
    }

    private void EventGroup(IReadOnlyList<MenuItem> items, nint parameters)
    {
        var events = GLib.g_variant_get_child_value(parameters, 0);
        try
        {
            var count = GLib.g_variant_n_children(events);
            for (nuint index = 0; index < count; index++)
            {
                var entry = GLib.g_variant_get_child_value(events, index);
                Clicked(items, Int(entry, 0), StringAt(entry, 1));
                GLib.g_variant_unref(entry);
            }
        }
        finally
        {
            GLib.g_variant_unref(events);
        }
    }

    private static int Int(nint tuple, nuint index)
    {
        var child = GLib.g_variant_get_child_value(tuple, index);
        var value = GLib.g_variant_get_int32(child);
        GLib.g_variant_unref(child);
        return value;
    }

    private static unsafe string StringAt(nint tuple, nuint index)
    {
        var child = GLib.g_variant_get_child_value(tuple, index);
        var value = Text(GLib.g_variant_get_string(child, null));
        GLib.g_variant_unref(child);
        return value;
    }

    /// <summary>An <c>ai</c>'s values; the array is consumed.</summary>
    private static List<int> Ints(nint array)
    {
        var values = new List<int>();
        var count = GLib.g_variant_n_children(array);
        for (nuint index = 0; index < count; index++)
        {
            values.Add(Int(array, index));
        }

        GLib.g_variant_unref(array);
        return values;
    }
}
