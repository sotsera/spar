#!/usr/bin/env bash
# The SDK's deb or rpm of WindowHost (build.sh) on a stock distribution container (M4a step 6,
# docs/evidence/m4a-linux-packages.md): the packages at /pkgs, this script at /src, results at /out/<label>:
#   docker run --rm --security-opt seccomp=unconfined --security-opt systempaths=unconfined --shm-size=1g \
#     -v <repo>:/src:ro -v <repo>/artifacts/packaging/payload/linux-sdk:/pkgs:ro -v <results>:/out <image> \
#     bash /src/spikes/packaging/Linux/install.sh <label>
# The distribution's package manager installs 1.2.0 with its dependencies, then, as an ordinary user under Xvfb and a
# private session bus: the menu entry (desktop-file-validate, GIO's launch of the desktop file), the app started from it,
# 1.3.0 installed while it runs, the next start, 1.1.0 offered as a downgrade, and removal. seccomp and /proc are
# unmasked for WebKit's bwrap sandbox, as in Spar's CI container.
set -uo pipefail
label=$1
out=/out/$label
mkdir -p "$out"
exec > >(tee "$out/log.txt") 2>&1
prlimit --core=1 --pid $$ 2>/dev/null
. /etc/os-release
echo "== $PRETTY_NAME, $(uname -r)"
id=com.example.tests.WindowHost
package=com.example.tests.windowhost

t() { local s=$(date +%s%N); "$@"; local e=$?; echo "TIME $(( ($(date +%s%N) - s) / 1000000 )) ms exit $e: $*"; return $e; }

if command -v apt-get >/dev/null; then
  export DEBIAN_FRONTEND=noninteractive
  t apt-get update -qq
  install_pkg() { t apt-get install -y "$@" 2>&1 | grep -E "^(Need to get|After this operation|[0-9]+ upgraded)|newly installed|Unpacking com|Setting up com|^E:|^W:|DOWNGRADE|downgrade|^TIME"; }
  tools() { t apt-get install -y --no-install-recommends xvfb xauth dbus dbus-user-session libglib2.0-bin procps passwd >/dev/null; }
  remove_pkg() { t apt-get remove -y "$package" 2>&1 | grep -E "^Removing|^E:|^TIME"; }
  versions() { dpkg-query -W -f='${Package} ${Version}\n' libwebkitgtk-6.0-4 libgtk-4-1 desktop-file-utils shared-mime-info "$package"; }
  pkg() { echo "/pkgs/WindowHost-$1-x64.deb"; }
else
  install_pkg() { t dnf install -y "$@" 2>&1 | grep -E "^(Total download size|Total size|Installed size|After this operation)|^Install|^Upgrad|^Downgrad|Complete|Nothing|[Ee]rror|already installed|higher version|lower version|^TIME"; }
  tools() { t dnf install -y --setopt=install_weak_deps=False xorg-x11-server-Xvfb xorg-x11-xauth dbus-daemon dbus-tools glib2 procps-ng shadow-utils util-linux which >/dev/null; }
  remove_pkg() { t dnf remove -y "$package" 2>&1 | grep -E "^Removing|Complete|[Ee]rror|^TIME"; }
  versions() { rpm -q webkitgtk6.0 gtk4 desktop-file-utils shared-mime-info "$package"; }
  pkg() { echo "/pkgs/WindowHost-$1-x64.rpm"; }
fi

echo "== install 1.2.0 (weak dependencies and recommends as the manager defaults)"
install_pkg "$(pkg 1.2.0)"
versions
echo "== the installed files"
find /usr/lib/$id /usr/share/applications/$id.desktop /usr/share/icons/hicolor -name "*$id*" -o -path "/usr/lib/$id/*" | sort | xargs ls -ld
cat /usr/share/applications/$id.desktop
desktop-file-validate /usr/share/applications/$id.desktop && echo "desktop-file-validate: no problems"
ls -l /usr/share/icons/hicolor/icon-theme.cache 2>/dev/null || echo "no hicolor icon cache"

echo "== tools for the checks (not the app's dependencies)"
tools
useradd -m tester
mkdir -p /tmp/tester-run && chown tester /tmp/tester-run && chmod 700 /tmp/tester-run
as() { runuser -u tester -- env HOME=/home/tester XDG_RUNTIME_DIR=/tmp/tester-run "$@"; }
data=/home/tester/.local/share/$id

# The app from its menu entry: GIO reads the desktop file's Exec, as a desktop's launcher does.
session() {
  local name=$1 seconds=$2
  as dbus-run-session -- xvfb-run -a -s "-screen 0 1280x800x24" \
    sh -c "gio launch /usr/share/applications/$id.desktop; sleep $seconds; pkill -TERM -u tester -x WindowHost; sleep 3" \
    > "$out/run-$name.txt" 2>&1 &
  session_pid=$!
}

echo "== 1.2.0 started from its menu entry"
session first 40
sleep 20
ps -o pid,rss,args -u tester | grep -E "[W]indowHost|[W]ebKit" || echo "no WindowHost process"
cat "$data/app-version.json" 2>/dev/null; echo
echo "== 1.3.0 installed while 1.2.0 runs"
install_pkg "$(pkg 1.3.0)"
pid=$(pgrep -u tester -x WindowHost | head -1)
echo "running WindowHost after the upgrade: ${pid:-none} $(readlink /proc/$pid/exe 2>/dev/null)"
wait "$session_pid"  # a bare wait also waits for the log's tee (bash 5.2)
versions
echo "== 1.3.0 started from the same entry"
session second 15
sleep 12
ps -o pid,args -u tester | grep -E "[W]indowHost" || echo "no WindowHost process"
wait "$session_pid"  # a bare wait also waits for the log's tee (bash 5.2)
cat "$data/app-version.json" 2>/dev/null; echo

echo "== 1.1.0 offered as a downgrade"
install_pkg "$(pkg 1.1.0)"
versions

# The app refuses data a newer version wrote (decision "Upgrades: the implementation's choices", exit 12).
if grep -q '"1.3.0"' "$data/app-version.json" 2>/dev/null && [ -x /usr/lib/$id/WindowHost ]; then
  echo "== the installed version started on 1.3.0's data"
  as dbus-run-session -- xvfb-run -a -s "-screen 0 1280x800x24" timeout 30 /usr/lib/$id/WindowHost > "$out/run-downgraded.txt" 2>&1
  echo "exit $?"
  grep -iE "downgrade|newer|version" "$out/run-downgraded.txt" | head -5
fi

echo "== remove"
remove_pkg
ls -d /usr/lib/$id /usr/share/applications/$id.desktop /usr/share/icons/hicolor/256x256/apps/$id.png 2>&1
echo "data root kept: $(ls "$data" 2>/dev/null | tr '\n' ' ')"
cat "$data/app-version.json" 2>/dev/null; echo
