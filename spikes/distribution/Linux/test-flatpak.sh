#!/usr/bin/env bash
# The Flatpak bundle on a stock Fedora container (RESULTS.md): flatpak and Flathub added as a user would, the bundle
# installed per user (the GNOME runtime fetched from Flathub), its exported desktop file and handlers, a link opened
# through GIO, the Notebook in Flatpak's sandbox under Xvfb, its data folder, and removal. Installing needs a session bus
# ("Could not connect: No such file or directory" without one).
#   docker run --rm --security-opt seccomp=unconfined --security-opt systempaths=unconfined --security-opt apparmor=unconfined \
#     --shm-size=1g -v <repo>:/src:ro -v <repo>/artifacts/distribution/linux:/pkgs:ro -v <results>:/out fedora:43 \
#     bash /src/spikes/distribution/Linux/test-flatpak.sh flatpak-fedora-43
set -uo pipefail
label=$1
out=/out/$label
mkdir -p "$out"
exec > >(tee "$out/log.txt") 2>&1
prlimit --core=1 --pid $$ 2>/dev/null
. /etc/os-release
echo "== $PRETTY_NAME"
t() { local s=$(date +%s%N); "$@"; local e=$?; echo "TIME $(( ($(date +%s%N) - s) / 1000000 )) ms exit $e: $*"; return $e; }
t dnf install -y --setopt=install_weak_deps=False flatpak xorg-x11-server-Xvfb xorg-x11-xauth dbus-daemon dbus-tools glib2 procps-ng shadow-utils util-linux >/dev/null
useradd -m spike
# A system bus (flatpak asks it for the parental-controls filter when installing an app) and the system installation
# flatpak run opens: what a desktop has, missing in a container.
mkdir -p /run/dbus && dbus-daemon --system --fork
flatpak remote-add --system --if-not-exists flathub https://dl.flathub.org/repo/flathub.flatpakrepo
mkdir -p /tmp/spike-run && chown spike /tmp/spike-run && chmod 700 /tmp/spike-run
as() { runuser -u spike -- env HOME=/home/spike XDG_RUNTIME_DIR=/tmp/spike-run "$@"; }
exports=/home/spike/.local/share/flatpak/exports/share

t as flatpak remote-add --user --if-not-exists flathub https://dl.flathub.org/repo/flathub.flatpakrepo
echo "== install the bundle (with the runtime it needs)"
t as dbus-run-session -- flatpak install --user --noninteractive --assumeyes /pkgs/com.example.Notebook.flatpak 2>&1 | grep -vE "^\s*$" | tail -8
as flatpak list --user --columns=application,branch,size
du -sh /home/spike/.local/share/flatpak/runtime /home/spike/.local/share/flatpak/app 2>/dev/null

echo "== exported registration"
ls -l "$exports/applications" "$exports/mime/packages" 2>&1
grep -E "^(Exec|MimeType)=" "$exports/applications/com.example.Notebook.desktop"
as env XDG_DATA_DIRS="$exports:/usr/share" gio mime x-scheme-handler/sparnotebook
as env XDG_DATA_DIRS="$exports:/usr/share" gio mime application/x-sparnote
echo note > /tmp/a.sparnote && chmod 644 /tmp/a.sparnote

echo "== the Notebook in its sandbox under Xvfb, 30 s"
as dbus-run-session -- xvfb-run -a -s "-screen 0 1280x800x24" timeout 30 flatpak run com.example.Notebook > "$out/notebook-run.txt" 2>&1 &
run=$!
sleep 18
ps -o pid,rss,comm -u spike | grep -E "Notebook|WebKit|bwrap|flatpak" || echo "no Notebook process"
wait $run; echo "run ended: exit $? (124 = still running at the timeout)"
tail -8 "$out/notebook-run.txt"

echo "== a link and a file through GIO (the launcher only records)"
as dbus-run-session -- env XDG_DATA_DIRS="$exports:/usr/share" DISTPROBE_ONLY=1 gio open "sparnotebook:hello?from=link"
as dbus-run-session -- env XDG_DATA_DIRS="$exports:/usr/share" DISTPROBE_ONLY=1 gio open /tmp/a.sparnote
sleep 3
find /home/spike/.var -name launches.log -exec cat {} \; 2>/dev/null || echo "no launches"

echo "== data"
find /home/spike/.var/app/com.example.Notebook -maxdepth 3 2>/dev/null | head -20
find /home/spike/.var/app/com.example.Notebook -name app.log -exec head -8 {} \; 2>/dev/null | cut -c1-220

echo "== remove"
t as dbus-run-session -- flatpak uninstall --user --noninteractive --assumeyes com.example.Notebook | tail -3
ls "$exports/applications" 2>&1
du -sh /home/spike/.var/app/com.example.Notebook 2>/dev/null || echo "no data folder"
du -sh /home/spike/.local/share/flatpak/runtime 2>/dev/null
