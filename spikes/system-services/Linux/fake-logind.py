#!/usr/bin/env python3
# A fake logind for the spike (see ../RESULTS.md), owning org.freedesktop.login1 on the bus DBUS_SYSTEM_BUS_ADDRESS
# names (a private bus, never the machine's). It answers Inhibit with the write end of a pipe and watches the read end,
# so it sees when the client releases an inhibitor; GetSessionByPID with one session. Once the client has taken its
# sleep inhibitor it emits PrepareForSleep(true), then (false), then changes the session's LockedHint to true and
# back. Every event goes to the JSON-lines file given as the first argument, timed on CLOCK_MONOTONIC in ms.
import json
import os
import sys
import time

from gi.repository import Gio, GLib

LOG = open(sys.argv[1], "w", buffering=1)
MANAGER_XML = """<node><interface name="org.freedesktop.login1.Manager">
  <method name="Inhibit"><arg type="s" direction="in"/><arg type="s" direction="in"/><arg type="s" direction="in"/>
    <arg type="s" direction="in"/><arg type="h" direction="out"/></method>
  <method name="GetSessionByPID"><arg type="u" direction="in"/><arg type="o" direction="out"/></method>
  <signal name="PrepareForSleep"><arg type="b"/></signal>
</interface></node>"""
SESSION_XML = """<node><interface name="org.freedesktop.login1.Session">
  <property name="LockedHint" type="b" access="read"/>
</interface></node>"""
SESSION_PATH = "/org/freedesktop/login1/session/_31"
loop = GLib.MainLoop()
state = {"locked": False, "scheduled": False}
connection = None


def log(kind, **data):
    data.update(type=kind, at=round(time.monotonic() * 1000, 1))
    LOG.write(json.dumps(data) + "\n")


def on_released(fd, condition, what):
    log("inhibitor-released", what=what)
    os.close(fd)
    return False


def manager_call(conn, sender, path, iface, method, params, invocation):
    if method == "GetSessionByPID":
        invocation.return_value(GLib.Variant("(o)", (SESSION_PATH,)))
        return
    what, who, why, mode = params.unpack()
    read_end, write_end = os.pipe()
    fds = Gio.UnixFDList.new_from_array([write_end])
    invocation.return_value_with_unix_fd_list(GLib.Variant("(h)", (0,)), fds)
    # The list owns the write end; once the reply is out, close this process's copy, so only the client holds it.
    GLib.timeout_add(300, lambda: [os.close(fd) for fd in fds.steal_fds()] and False)
    GLib.io_add_watch(read_end, GLib.IO_HUP | GLib.IO_ERR, on_released, what)
    log("inhibit", what=what, who=who, why=why, mode=mode)
    if what == "sleep" and not state["scheduled"]:
        state["scheduled"] = True
        GLib.timeout_add(1000, emit_sleep, True)
        GLib.timeout_add(3000, emit_sleep, False)
        GLib.timeout_add(4500, set_locked, True)
        GLib.timeout_add(6000, set_locked, False)
        GLib.timeout_add(8000, loop.quit)


def emit_sleep(starting):
    log("PrepareForSleep", start=starting)
    connection.emit_signal(None, "/org/freedesktop/login1", "org.freedesktop.login1.Manager", "PrepareForSleep",
                           GLib.Variant("(b)", (starting,)))
    return False


def set_locked(locked):
    state["locked"] = locked
    log("LockedHint", value=locked)
    connection.emit_signal(None, SESSION_PATH, "org.freedesktop.DBus.Properties", "PropertiesChanged",
                           GLib.Variant("(sa{sv}as)", ("org.freedesktop.login1.Session",
                                                       {"LockedHint": GLib.Variant("b", locked)}, [])))
    return False


def session_get(conn, sender, path, iface, prop):
    return GLib.Variant("b", state["locked"])


connection = Gio.bus_get_sync(Gio.BusType.SYSTEM, None)
manager = Gio.DBusNodeInfo.new_for_xml(MANAGER_XML).interfaces[0]
session = Gio.DBusNodeInfo.new_for_xml(SESSION_XML).interfaces[0]
connection.register_object("/org/freedesktop/login1", manager, manager_call, None, None)
connection.register_object(SESSION_PATH, session, None, session_get, None)
Gio.bus_own_name_on_connection(connection, "org.freedesktop.login1", Gio.BusNameOwnerFlags.NONE,
                               lambda *a: log("name-acquired"), lambda *a: log("name-lost"))
GLib.timeout_add(20000, loop.quit)
loop.run()
