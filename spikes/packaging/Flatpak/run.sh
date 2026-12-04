#!/usr/bin/env bash
# M4a step 7's spike: the bundle build.sh made, installed per user and run in Flatpak's sandbox under Xvfb and a private
# session bus, in the same container (a system bus started first: flatpak asks it when installing, as in the
# distribution spike). What is recorded: the install, the exported desktop file, the start and ui-ready, the web
# process's sandbox, a second launch while the first runs (single instance), the data folder, the exit at SIGTERM, and
# removal.
#   docker exec -u root <container> bash -c 'mkdir -p /run/dbus && dbus-daemon --system --fork'
#   docker exec <container> bash /src/spikes/packaging/Flatpak/run.sh <bundle> <label>
set -uo pipefail
prlimit --core=1 --pid $$
bundle=$1
label=$2
out=$HOME/flatpak/out/$label
mkdir -p "$out"
exec > >(tee "$out/log.txt") 2>&1
id=com.example.tests.WindowHost
exports=$HOME/.local/share/flatpak/exports/share
data=$HOME/.var/app/$id
t() { local s=$(date +%s%N); "$@"; local e=$?; echo "TIME $(( ($(date +%s%N) - s) / 1000000 )) ms exit $e: $*"; return $e; }

echo "== install $bundle"
t dbus-run-session -- flatpak install --user --noninteractive -y "$bundle" 2>&1 | grep -vE '^\s*$' | tail -4
flatpak list --user --app --columns=application,version,size
grep -E '^(Exec|Icon|StartupWMClass)=' "$exports/applications/$id.desktop"
ls "$exports/icons/hicolor/"*/apps/ 2>&1 | head
ls "$exports/../share/metainfo" "$HOME/.local/share/flatpak/app/$id/current/active/files/share/app-info/xmls" 2>&1 | head

session() {
  dbus-run-session -- xvfb-run -a -s "-screen 0 1280x800x24" sh -c "
    flatpak run $id > '$out/first.txt' 2>&1 &
    sleep 15
    echo '== second launch'
    s=\$(date +%s%N); flatpak run $id --second > '$out/second.txt' 2>&1; e=\$?
    echo \"second: exit \$e in \$(( (\$(date +%s%N) - s) / 1000000 )) ms\"
    sleep 2
    echo '== processes'; ps -eo pid,ppid,rss,args | grep -E '[W]indowHost|[W]ebKit|[b]wrap|[f]latpak' | cut -c1-200
    flatpak ps --columns=instance,pid,child-pid,application
    pkill -TERM -x WindowHost; sleep 4
    echo '== after SIGTERM'; ps -eo pid,args | grep -E '[W]indowHost|[W]ebKit' || echo 'none left'
  "
}

echo "== run"
session
echo "== the first's output"; cut -c1-240 "$out/first.txt" | grep -vE '^\s*$' | head -40
echo "== the second's output"; cut -c1-240 "$out/second.txt" | head -20
echo "== data"
find "$data" -maxdepth 4 | sort | head -40
find "$data" -name '*.log' -path '*logs*' -exec sh -c 'echo "-- $1"; cut -c1-240 "$1" | head -40' _ {} \;

echo "== remove"
t dbus-run-session -- flatpak uninstall --user --noninteractive -y "$id" 2>&1 | tail -2
ls "$exports/applications" 2>&1
du -sh "$data" 2>/dev/null || echo "no data folder"
