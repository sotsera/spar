#!/usr/bin/env bash
# A deb or an rpm on a stock distribution container (RESULTS.md); the packages at /pkgs, the spike at /src, results at
# /out:
#   docker run --rm --security-opt seccomp=unconfined --security-opt systempaths=unconfined --shm-size=1g \
#     -v <repo>:/src:ro -v <repo>/artifacts/distribution/linux:/pkgs:ro -v <results>:/out <image> \
#     bash /src/spikes/distribution/Linux/test-pkg.sh <label>
# The distribution's package manager installs it with its dependencies (what that downloads and adds), then: the desktop
# and MIME registration, a deep link and a file opened through GIO and xdg-open, the Notebook under Xvfb, an upgrade
# while it runs, and removal.
set -uo pipefail
label=$1
out=/out/$label
mkdir -p "$out"
exec > >(tee "$out/log.txt") 2>&1
prlimit --core=1 --pid $$ 2>/dev/null
. /etc/os-release
echo "== $PRETTY_NAME, $(uname -r)"

t() { local s=$(date +%s%N); "$@"; local e=$?; echo "TIME $(( ($(date +%s%N) - s) / 1000000 )) ms exit $e: $*"; return $e; }

if command -v apt-get >/dev/null; then
  export DEBIAN_FRONTEND=noninteractive
  kind=deb
  t apt-get update -qq
  have() { dpkg-query -W -f='${Status}' "$1" 2>/dev/null | grep -q "ok installed" && echo yes || echo no; }
  install_pkg() { t apt-get install -y "$1" | grep -E "^(Need to get|After this operation|[0-9]+ upgraded)|newly installed|Unpacking com|Setting up com"; }
  tools() { t apt-get install -y --no-install-recommends xvfb xauth dbus dbus-user-session libglib2.0-bin xdg-utils procps passwd >/dev/null; }
  remove_pkg() { t apt-get remove -y com.example.notebook >/dev/null; }
  versions() { dpkg-query -W -f='${Package} ${Version}\n' libwebkitgtk-6.0-4 libgtk-4-1 com.example.notebook; }
  v1=/pkgs/com.example.notebook_1.0.0_amd64.deb
  v2=/pkgs/com.example.notebook_2.0.0_amd64.deb
  echo "== before: shared-mime-info $(have shared-mime-info); desktop-file-utils $(have desktop-file-utils)"
else
  kind=rpm
  have() { rpm -q "$1" >/dev/null 2>&1 && echo yes || echo no; }
  install_pkg() { t dnf install -y "$1" | grep -E "^(Total download size|Total size|Installed size|After this operation)|^Install|^Upgrad|Complete|Nothing"; }
  tools() { t dnf install -y --setopt=install_weak_deps=False xorg-x11-server-Xvfb xorg-x11-xauth dbus-daemon dbus-tools glib2 xdg-utils procps-ng shadow-utils util-linux which >/dev/null; }
  remove_pkg() { t dnf remove -y com.example.notebook >/dev/null; }
  versions() { rpm -q webkitgtk6.0 gtk4 com.example.notebook; }
  v1=$(ls /pkgs/com.example.notebook-1.0.0-*.rpm)
  v2=$(ls /pkgs/com.example.notebook-2.0.0-*.rpm)
  echo "== before: shared-mime-info $(have shared-mime-info); desktop-file-utils $(have desktop-file-utils)"
fi

echo "== install 1.0.0 ($kind; weak dependencies and recommends as the manager defaults)"
install_pkg "$v1"
versions
echo "== registration"
ls -l /usr/share/applications/com.example.Notebook.desktop
grep -h "sparnote" /usr/share/applications/mimeinfo.cache 2>/dev/null || echo "no mimeinfo.cache entry"
ls /usr/share/mime/application/x-sparnote.xml 2>/dev/null || echo "MIME database not updated"

echo "== tools for the checks (not the app's dependencies)"
tools
useradd -m spike
as() { runuser -u spike -- env HOME=/home/spike XDG_RUNTIME_DIR=/tmp/spike-run "$@"; }
mkdir -p /tmp/spike-run && chown spike /tmp/spike-run && chmod 700 /tmp/spike-run
echo note > /tmp/a.sparnote && chmod 644 /tmp/a.sparnote

echo "== handlers"
as gio mime x-scheme-handler/sparnotebook
as gio mime application/x-sparnote
as xdg-mime query filetype /tmp/a.sparnote
as xdg-mime query default x-scheme-handler/sparnotebook
echo "== open a link and a file (the launcher only records)"
as env DISTPROBE_ONLY=1 gio open "sparnotebook:hello?from=link"
as env DISTPROBE_ONLY=1 gio open /tmp/a.sparnote
as env DISTPROBE_ONLY=1 xdg-open "sparnotebook:via-xdg-open"
sleep 2
cat /home/spike/.local/state/distprobe/launches.log

echo "== the Notebook under Xvfb, 25 s"
as dbus-run-session -- xvfb-run -a -s "-screen 0 1280x800x24" timeout 25 com.example.Notebook > "$out/notebook-run.txt" 2>&1 &
run=$!
sleep 12
ps -o pid,rss,comm -u spike | grep -E "Notebook|WebKit|bwrap" || echo "no Notebook process"
echo "== upgrade to 2.0.0 while it runs"
install_pkg "$v2"
pid=$(pgrep -u spike -x Notebook | head -1)
echo "running Notebook after the upgrade: ${pid:-none} $(ls -l /proc/$pid/exe 2>/dev/null | sed 's/.*-> //')"
wait $run; echo "run ended: exit $? (124 = still running at the timeout)"
tail -5 "$out/notebook-run.txt"
echo "== data and logs"
find /home/spike/.local -maxdepth 3 | grep -v distprobe | head -20
find /home/spike/.local/share/com.example.Notebook -type f -name "*.log*" 2>/dev/null | head -2 | while read -r f; do echo "-- $f"; grep -iE "start|ready|launcher|desktop|error|warn" "$f" | head -20; done
as env DISTPROBE_ONLY=1 gio open "sparnotebook:after-upgrade"; sleep 1; tail -1 /home/spike/.local/state/distprobe/launches.log
echo "== remove"
remove_pkg
ls /usr/lib/com.example.Notebook /usr/share/applications/com.example.Notebook.desktop 2>&1 | head -3
du -sh /home/spike/.local/share/com.example.Notebook 2>/dev/null || echo "no data folder"
