#!/usr/bin/env bash
# The registration spike's Linux session (run.sh starts it under Xvfb and a private session bus). Each step appends its
# label to steps.txt; the probe's own lines go to launches.jsonl (host) or the sandbox's data folder (Flatpak).
set -uo pipefail
out=$1
probe="python3 $HOME/regprobe-build/files/regprobe.py"
export REGPROBE_LOG=$out/launches.jsonl
sandbox_log=$HOME/.var/app/com.example.RegProbe/data/launches.jsonl
rm -f "$sandbox_log"

# dunst, the notification server, with a "menu" that always picks the Open button; the portal on the GTK backend.
mkdir -p "$HOME/.config/dunst" "$HOME/.config/xdg-desktop-portal"
printf '#!/bin/sh\ngrep -m1 -i open\n' > "$HOME/regprobe-build/pick-open.sh"
chmod +x "$HOME/regprobe-build/pick-open.sh"
printf '[global]\ndmenu = %s\n' "$HOME/regprobe-build/pick-open.sh" > "$HOME/.config/dunst/dunstrc"
printf '[preferred]\ndefault=gtk\n' > "$HOME/.config/xdg-desktop-portal/portals.conf"
# Services the bus starts (the GTK portal backend) need the display.
dbus-update-activation-environment DISPLAY XAUTHORITY
dunst > "$out/dunst.txt" 2>&1 &
/usr/libexec/xdg-desktop-portal > "$out/portal.txt" 2>&1 &
sleep 3
dbus-monitor --session "interface='org.freedesktop.Notifications'" "interface='org.freedesktop.portal.Notification'" \
  "interface='org.freedesktop.Application'" > "$out/monitor.txt" 2>&1 &

# Each step starts with no notification on screen and no instance of the probe left from the one before.
step() { dunstctl close-all; sleep 4; echo "== $(date +%H:%M:%S) $*" | tee -a "$out/steps.txt"; }
click() { sleep 2; dunstctl "$@" 2>&1 | tee -a "$out/steps.txt"; sleep 3; }

step "H1 fdo, the probe running, the body clicked"
$probe fdo h1 8 & p=$!; click action 0; wait $p
step "H2 fdo, the probe running, the Open button"
$probe fdo h2 8 & p=$!; click context; wait $p
step "H3 fdo, the probe gone, the body clicked"
$probe fdo h3 0; click action 0
step "H4 portal (host app), the probe running, the body clicked"
$probe portal h4 8 & p=$!; click action 0; wait $p
step "H5 portal (host app), the Open button"
$probe portal h5 8 & p=$!; click context; wait $p
step "H6 portal (host app), the probe gone, the body clicked"
$probe portal h6 0; click action 0
step "H7 GNotification on the host, running"
$probe gapp h7 8 & p=$!; click action 0; wait $p
dunstctl close-all

step "F1 the Flatpak's handlers"
{ gio mime x-scheme-handler/sparreg; gio mime application/x-sparreg; xdg-mime query default x-scheme-handler/sparreg; \
  echo note > "$HOME/a.sparreg"; gio info -a standard::content-type "$HOME/a.sparreg"; } >> "$out/steps.txt" 2>&1
step "F2 a link opened"
gio open "sparreg:hello?from=link" >> "$out/steps.txt" 2>&1; sleep 5
step "F3 a file opened"
gio open "$HOME/a.sparreg" >> "$out/steps.txt" 2>&1; sleep 5
step "F3b a link and a file through the Exec desktop file (file forwarding, the document portal)"
{ gio mime x-scheme-handler/sparregexec; gio mime application/x-sparregexec; } >> "$out/steps.txt" 2>&1
echo note > "$HOME/b.sparregexec"
gio open "sparregexec:hello?from=exec" >> "$out/steps.txt" 2>&1; sleep 5
gio open "$HOME/b.sparregexec" >> "$out/steps.txt" 2>&1; sleep 5
step "F4 fdo from the sandbox (no talk-name)"
flatpak run com.example.RegProbe fdo f4 3 >> "$out/steps.txt" 2>&1
step "F5 portal from the sandbox, running, the body, then the button"
flatpak run com.example.RegProbe portal f5 10 >> "$out/steps.txt" 2>&1 & p1=$!; click action 0
flatpak run com.example.RegProbe portal f5b 10 >> "$out/steps.txt" 2>&1 & p=$!; click context; wait $p1 $p
step "F5c portal from the sandbox, the app gone, the body"
flatpak run com.example.RegProbe portal f5c 0 >> "$out/steps.txt" 2>&1; sleep 2; click action 0; sleep 8
step "F6 GNotification from the sandbox, running, the body"
flatpak run com.example.RegProbe gapp f6 10 >> "$out/steps.txt" 2>&1 & p=$!; click action 0; wait $p
step "F7 GNotification from the sandbox, the app gone, the body"
flatpak run com.example.RegProbe gapp f7 1 >> "$out/steps.txt" 2>&1; sleep 2; click action 0; sleep 10
step "F8 GNotification from the sandbox, the app gone, the button"
flatpak run com.example.RegProbe gapp f8 1 >> "$out/steps.txt" 2>&1; sleep 2; click context; sleep 10

cp "$sandbox_log" "$out/flatpak-launches.jsonl" 2>/dev/null
dunstctl history > "$out/dunst-history.json" 2>&1
pkill -f dbus-monitor
step "done"
kill $(jobs -p) 2>/dev/null
