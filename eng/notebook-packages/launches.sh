#!/usr/bin/env bash
# The exit's proof of M4b on Linux (plan, M4b item 10): an installed Notebook (the deb or rpm from install.sh, the
# Flatpak from flatpak.sh) reached by a spar-notebook: link and a Markdown file opened with gio, as a desktop's file
# manager and browser open them, when it is not running (they start it) and when it is (they reach the running
# instance), and by a click on the notification a finished export shows. Run inside a private session bus and Xvfb:
#   dbus-run-session -- xvfb-run -a -s "-screen 0 1280x800x24" bash launches.sh <host|flatpak> <data root> <out>
# The page Groceries must exist. dunst is the notification server (dunstctl action 0 clicks the newest notification's
# body; dunstctl context, with a menu that picks "Show in folder", its button), and xdg-desktop-portal on its GTK
# backend shows the save dialog. The export is driven by keyboard with xdotool: Ctrl+E in the page's window, Return in
# the dialog. Outside a Flatpak a click reaches only a running app (fdo has no activation), so the click after the
# app ended is the Flatpak's only. Each check prints PASS or FAIL; the exit code is the number of failures.
set -uo pipefail
mode=$1
data=$2
out=$3
log=$data/logs/app.log
failures=0
mkdir -p "$out"

check() { if eval "$2"; then echo "PASS $1"; else echo "FAIL $1"; failures=$((failures + 1)); fi; }
size() { stat -c %s "$log" 2>/dev/null || echo 0; }

# Waits up to $3 s (default 60) for $2 in the log after byte $1; prints the time it took.
logged() {
  local from=$1 line=$2 limit=${3:-60} start
  start=$(date +%s%N)
  for _ in $(seq 1 $((limit * 10))); do
    if tail -c +$((from + 1)) "$log" 2>/dev/null | grep -qF "$line"; then
      echo "TIME $(( ($(date +%s%N) - start) / 1000000 )) ms: $line"
      return 0
    fi
    sleep 0.1
  done
  echo "the log's end:"; tail -5 "$log" | cut -c1-240
  return 1
}

running() { pgrep -x Notebook | wc -l; }

stop_app() {
  pkill -TERM -x Notebook
  for _ in $(seq 1 100); do [ "$(running)" = 0 ] && return 0; sleep 0.1; done
  pkill -KILL -x Notebook
}

# Opens $2 with gio and checks that $3 is logged and that one Notebook runs afterwards.
open_check() {
  local what=$1 target=$2 line=$3 from
  from=$(size)
  gio open "$target" >> "$out/gio.txt" 2>&1
  check "$what" 'logged "$from" "$line"'
  sleep 1
  check "$what: one Notebook runs" '[ "$(running)" = 1 ]'
}

# The first window whose name starts with $1, within 20 s. xdotool's own --name pattern missed the page's window
# outside the Flatpak, though getwindowname gives its name; so each window's name is read and compared here.
find_window() {
  local w
  for _ in $(seq 1 80); do
    for w in $(xdotool search --name . 2>/dev/null); do
      case "$(xdotool getwindowname "$w" 2>/dev/null)" in "$1"*) echo "$w"; return 0 ;; esac
    done
    sleep 0.25
  done
  return 1
}

# Ctrl+E in the page's own window, then Return in the portal's save dialog; waits for the export's notification. An
# earlier export is deleted first, so the dialog asks nothing more; the notification server starts empty.
export_page() {
  local what=$1 from window dialog
  find "$HOME" -name groceries.md -not -path "*/.var/*" -not -path "*/.local/*" -delete 2>/dev/null
  dunstctl close-all
  from=$(size)
  window=$(find_window 'Groceries')
  xdotool windowfocus --sync "$window" key --clearmodifiers ctrl+e
  dialog=$(find_window 'Export Groceries')
  echo "page window $window, save dialog ${dialog:-none}"
  [ -n "$dialog" ] && xdotool windowfocus --sync "$dialog" key Return
  sleep 2
  [ -n "$dialog" ] && echo "after Return, the dialog: $(xdotool getwindowname "$dialog" 2>&1 | head -1)"
  check "$what: exported and notified" 'logged "$from" "Notified the export of page groceries." 30'
  sleep 2
}

# The notification server, with a menu that picks the button; the portal on its GTK backend, for the save dialog
# (and the Flatpak's notifications). Services the bus starts need the display.
mkdir -p "$HOME/.config/dunst" "$HOME/.config/xdg-desktop-portal"
printf '#!/bin/sh\ngrep -m1 -i "show in folder"\n' > "$out/pick-show.sh"
chmod +x "$out/pick-show.sh"
printf '[global]\ndmenu = %s\n' "$out/pick-show.sh" > "$HOME/.config/dunst/dunstrc"
printf '[preferred]\ndefault=gtk\n' > "$HOME/.config/xdg-desktop-portal/portals.conf"
dbus-update-activation-environment DISPLAY XAUTHORITY 2>/dev/null
dunst > "$out/dunst.txt" 2>&1 &
portal=$(ls /usr/libexec/xdg-desktop-portal /usr/lib/xdg-desktop-portal 2>/dev/null | head -1)
"$portal" > "$out/portal.txt" 2>&1 &
sleep 3
dbus-monitor --session "interface='org.freedesktop.Notifications'" "interface='org.freedesktop.portal.Notification'" \
  "interface='org.freedesktop.Application'" > "$out/monitor.txt" 2>&1 &

echo "== the handlers"
gio mime x-scheme-handler/spar-notebook > "$out/handlers.txt" 2>&1
gio mime text/markdown >> "$out/handlers.txt" 2>&1
cat "$out/handlers.txt"
check "the Notebook handles spar-notebook: links" 'gio mime x-scheme-handler/spar-notebook | grep -q "com.example.Notebook.desktop"'
check "the Notebook is offered for Markdown files" 'gio mime text/markdown | grep -q "com.example.Notebook.desktop"'

file="$HOME/Trip plans.md"
printf '# Trip\n\n- tickets\n' > "$file"
stop_app
echo "== links and files"
open_check "a link, not running" "spar-notebook:page/groceries" "Opened page groceries from a link."
open_check "a file, running" "$file" "Opened page trip-plans from a file."
stop_app
open_check "a file, not running" "$file" "Opened page trip-plans-2 from a file."
open_check "a link, running" "spar-notebook:page/trip-plans" "Opened page trip-plans from a link."
stop_app

echo "== a notification, the app running"
open_check "the page in its window" "spar-notebook:page/groceries" "Opened page groceries from a link."
export_page "the first export"
from=$(size)
dunstctl action 0 2>&1
check "a click on the notification's body opens the page in the running app" 'logged "$from" "Opened page groceries from a notification." 30'

export_page "the second export"
from=$(size)
dunstctl context 2>&1
check "a click on its button reaches the running app" 'logged "$from" "The export of page groceries was shown in its folder" 30'

if [ "$mode" = flatpak ]; then
  echo "== a notification, the app ended"
  export_page "the third export"
  stop_app
  from=$(size)
  dunstctl action 0 2>&1
  check "a click on the notification of an ended app starts it through D-Bus and opens the page" \
    'logged "$from" "Opened page groceries from a notification that started the app." 60'
fi

stop_app
dunstctl history > "$out/dunst-history.json" 2>&1
kill $(jobs -p) 2>/dev/null
echo "== launches: $failures failures"
exit $failures
