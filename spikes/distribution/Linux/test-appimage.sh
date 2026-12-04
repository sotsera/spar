#!/usr/bin/env bash
# The AppImage on a stock container (RESULTS.md): first without WebKitGTK (what the user sees), then with the
# distribution's WebKitGTK installed; whether anything is registered; run without FUSE (APPIMAGE_EXTRACT_AND_RUN).
#   docker run --rm --security-opt seccomp=unconfined --security-opt systempaths=unconfined --shm-size=1g \
#     -v <repo>:/src:ro -v <repo>/artifacts/distribution/linux:/pkgs:ro -v <results>:/out ubuntu:24.04 \
#     bash /src/spikes/distribution/Linux/test-appimage.sh appimage-ubuntu-24.04
set -uo pipefail
label=$1
out=/out/$label
mkdir -p "$out"
exec > >(tee "$out/log.txt") 2>&1
prlimit --core=1 --pid $$ 2>/dev/null
export DEBIAN_FRONTEND=noninteractive
. /etc/os-release
echo "== $PRETTY_NAME"
t() { local s=$(date +%s%N); "$@"; local e=$?; echo "TIME $(( ($(date +%s%N) - s) / 1000000 )) ms exit $e: $*"; return $e; }
apt-get update -qq
t apt-get install -y --no-install-recommends xvfb xauth dbus dbus-user-session libglib2.0-bin procps passwd >/dev/null
useradd -m spike
mkdir -p /tmp/spike-run && chown spike /tmp/spike-run && chmod 700 /tmp/spike-run
cp /pkgs/Notebook-x86_64.AppImage /home/spike/ && chown spike /home/spike/Notebook-x86_64.AppImage
as() { runuser -u spike -- env HOME=/home/spike XDG_RUNTIME_DIR=/tmp/spike-run APPIMAGE_EXTRACT_AND_RUN=1 "$@"; }
echo "fusermount: $(command -v fusermount fusermount3 || echo none)"

echo "== without WebKitGTK"
as dbus-run-session -- xvfb-run -a timeout 25 /home/spike/Notebook-x86_64.AppImage > "$out/run-without.txt" 2>&1
echo "exit $?"
tail -12 "$out/run-without.txt"

echo "== the distribution's WebKitGTK and GTK"
t apt-get install -y libwebkitgtk-6.0-4 libgtk-4-1 | grep -E "^(Need to get|After this operation)|newly installed"
as dbus-run-session -- xvfb-run -a -s "-screen 0 1280x800x24" timeout 25 /home/spike/Notebook-x86_64.AppImage > "$out/run-with.txt" 2>&1 &
run=$!
sleep 14
ps -o pid,rss,comm -u spike | grep -E "Notebook|WebKit|bwrap|AppRun" || echo "no Notebook process"
wait $run; echo "run ended: exit $? (124 = still running at the timeout)"
tail -5 "$out/run-with.txt"
echo "== registration after running it"
ls /home/spike/.local/share/applications 2>/dev/null || echo "no desktop file under ~/.local/share/applications"
as gio mime x-scheme-handler/sparnotebook
find /home/spike/.local/share/com.example.Notebook -maxdepth 2 2>/dev/null | head
