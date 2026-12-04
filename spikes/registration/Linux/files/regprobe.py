#!/usr/bin/env python3
# The registration spike's Linux probe (RESULTS.md). Every start and every event appends one JSON line to
# launches.jsonl ($REGPROBE_LOG, else the user data folder: ~/.var/app/<id>/data inside a Flatpak), so a link, a file,
# a notification's click and a D-Bus activation all show up.
#   regprobe.py fdo <tag> <seconds>     org.freedesktop.Notifications.Notify with a default action and an "Open" button,
#                                        then stays connected for <seconds> (0: exits at once) logging the signals
#   regprobe.py portal <tag> <seconds>  the same through org.freedesktop.portal.Notification.AddNotification
#   regprobe.py gapp <tag> <seconds>    a GApplication (id com.example.RegProbe) with actions app.default and app.open,
#                                        sending a GNotification; with no tag it only waits for activation
#   anything else                        logged and ended (a link or a file opened with the app)
import json
import os
import sys
import time

import gi

gi.require_version("Gio", "2.0")
from gi.repository import Gio, GLib  # noqa: E402

APP_ID = "com.example.RegProbe"


def log(**fields):
    # Inside the Flatpak the host's REGPROBE_LOG is not writable: the sandbox's own data folder instead.
    sandboxed = os.path.exists("/.flatpak-info")
    path = (not sandboxed and os.environ.get("REGPROBE_LOG")) or os.path.join(GLib.get_user_data_dir(), "launches.jsonl")
    os.makedirs(os.path.dirname(path), exist_ok=True)
    fields = {"time": time.strftime("%H:%M:%S"), "pid": os.getpid(), **fields}
    with open(path, "a", encoding="utf-8") as file:
        file.write(json.dumps(fields) + "\n")


def readable(file):
    path = file.get_path()
    if not path:
        return None
    try:
        with open(path, encoding="utf-8") as handle:
            return handle.read(40).strip()
    except OSError as error:
        return f"error: {error.strerror}"


def stay(seconds):
    if seconds > 0:
        loop = GLib.MainLoop()
        GLib.timeout_add_seconds(seconds, loop.quit)
        loop.run()


def fdo(tag, seconds):
    bus = Gio.bus_get_sync(Gio.BusType.SESSION)

    def on_signal(connection, sender, path, interface, name, parameters):
        log(event="signal", name=name, args=str(parameters.unpack()))

    for name in ("ActionInvoked", "NotificationClosed", "ActivationToken"):
        bus.signal_subscribe(None, "org.freedesktop.Notifications", name, "/org/freedesktop/Notifications", None,
                             Gio.DBusSignalFlags.NONE, on_signal)
    hints = {"desktop-entry": GLib.Variant("s", APP_ID)}
    try:
        reply = bus.call_sync("org.freedesktop.Notifications", "/org/freedesktop/Notifications",
                              "org.freedesktop.Notifications", "Notify",
                              GLib.Variant("(susssasa{sv}i)", ("RegProbe", 0, "", f"RegProbe {tag}", "fdo Notify",
                                                               ["default", "Show", "open", "Open"], hints, -1)),
                              GLib.VariantType("(u)"), Gio.DBusCallFlags.NONE, 5000, None)
        log(event="notified", how="fdo", tag=tag, id=reply.unpack()[0], unique=bus.get_unique_name())
    except GLib.Error as error:
        log(event="notify-failed", how="fdo", tag=tag, error=error.message)
    stay(seconds)


def portal(tag, seconds):
    bus = Gio.bus_get_sync(Gio.BusType.SESSION)

    def on_signal(connection, sender, path, interface, name, parameters):
        log(event="signal", name=name, args=str(parameters.unpack()))

    bus.signal_subscribe(None, "org.freedesktop.portal.Notification", "ActionInvoked", "/org/freedesktop/portal/desktop",
                         None, Gio.DBusSignalFlags.NONE, on_signal)
    notification = {
        "title": GLib.Variant("s", f"RegProbe {tag}"),
        "body": GLib.Variant("s", "portal AddNotification"),
        "default-action": GLib.Variant("s", "app.default"),
        "default-action-target": GLib.Variant("s", tag),
        "buttons": GLib.Variant("aa{sv}", [{"label": GLib.Variant("s", "Open"), "action": GLib.Variant("s", "app.open"),
                                            "target": GLib.Variant("s", tag)}]),
    }
    try:
        bus.call_sync("org.freedesktop.portal.Desktop", "/org/freedesktop/portal/desktop",
                      "org.freedesktop.portal.Notification", "AddNotification",
                      GLib.Variant("(sa{sv})", (tag, notification)), None, Gio.DBusCallFlags.NONE, 5000, None)
        log(event="notified", how="portal", tag=tag, unique=bus.get_unique_name())
    except GLib.Error as error:
        log(event="notify-failed", how="portal", tag=tag, error=error.message)
    stay(seconds)


def gapp(tag, seconds):
    app = Gio.Application(application_id=APP_ID, flags=Gio.ApplicationFlags.HANDLES_OPEN)
    app.set_inactivity_timeout(seconds * 1000)

    def action(name):
        def run(action, parameter):
            log(event="action", name=name, parameter=str(parameter.unpack()) if parameter else "")
        simple = Gio.SimpleAction.new(name, GLib.VariantType("s"))
        simple.connect("activate", run)
        app.add_action(simple)

    action("default")
    action("open")

    def startup(application):
        log(event="startup", service=bool(application.get_flags() & Gio.ApplicationFlags.IS_SERVICE))
        if tag:
            notification = Gio.Notification.new(f"RegProbe {tag}")
            notification.set_body("GNotification")
            notification.set_default_action(f"app.default::{tag}")
            notification.add_button("Open", f"app.open::{tag}")
            application.send_notification(tag, notification)
            log(event="notified", how="gapp", tag=tag)

    app.connect("startup", startup)
    app.connect("activate", lambda application: log(event="activate"))
    def on_open(application, files, count, hint):
        log(event="open", files=[f.get_uri() for f in files], readable=[readable(f) for f in files])

    app.connect("open", on_open)
    app.hold()
    GLib.timeout_add_seconds(max(seconds, 1), app.release)
    app.run(None)


def main(argv):
    log(event="start", args=argv[1:], flatpak=os.path.exists("/.flatpak-info"))
    match argv[1:]:
        case [target] if not target.startswith("-"):
            file = Gio.File.new_for_commandline_arg(target)
            log(event="opened", target=target, readable=readable(file))
        case ["fdo", tag, seconds]:
            fdo(tag, int(seconds))
        case ["portal", tag, seconds]:
            portal(tag, int(seconds))
        case ["gapp", tag, seconds]:
            gapp(tag, int(seconds))
        case ["--gapplication-service"]:
            gapp("", 3)


if __name__ == "__main__":
    main(sys.argv)
