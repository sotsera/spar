#!/usr/bin/env bash
# The registration spike's Linux runs (RESULTS.md), as the image's user after setup.sh: builds the probe's Flatpak on the
# GNOME 51 runtime (installed per user from Flathub), then, under Xvfb and a private session bus whose service folders
# include Flatpak's exports, runs session.sh: notifications through dunst (fdo), the portal and GNotification, clicked
# with dunstctl, with the probe running and not; and the Flatpak's exported link and file type opened with gio.
# Results: ~/regprobe-out (steps.txt, launches.jsonl for the host runs, flatpak-launches.jsonl for the sandbox's).
set -uo pipefail
prlimit --core=1 --pid $$
spike=/src/spikes/registration/Linux
build=$HOME/regprobe-build
out=$HOME/regprobe-out${REGPROBE_EXEC_ONLY:+-exec-only}
rm -rf "$build" "$out"
mkdir -p "$build" "$out"
cp -r "$spike/files" "$spike/com.example.RegProbe.json" "$spike/session.sh" "$build/"
# REGPROBE_EXEC_ONLY=1: the main desktop file without DBusActivatable, only the D-Bus service file exported, to see
# whether the portal still starts the app for a notification's click and how links and files arrive then.
if [ "${REGPROBE_EXEC_ONLY:-}" = 1 ]; then sed -i "/^DBusActivatable/d" "$build/files/com.example.RegProbe.desktop"; fi

# The icon: a 64 px PNG, made here.
python3 - "$build/files/com.example.RegProbe.png" <<'EOF'
import struct, sys, zlib
size = 64
raw = b"".join(b"\x00" + b"\xd9\x48\x2b" * size for _ in range(size))
def chunk(kind, data):
    return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data) & 0xffffffff)
png = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", size, size, 8, 2, 0, 0, 0)) + chunk(b"IDAT", zlib.compress(raw)) + chunk(b"IEND", b"")
open(sys.argv[1], "wb").write(png)
EOF

retry() { for try in 1 2 3; do "$@" && return 0; [ "$try" = 3 ] || sleep 30; done; return 1; }
flatpak remote-add --user --if-not-exists flathub https://dl.flathub.org/repo/flathub.flatpakrepo
retry flatpak install --user --noninteractive flathub org.gnome.Platform//51 org.gnome.Sdk//51 > "$out/runtime.txt" 2>&1
tail -2 "$out/runtime.txt"

cd "$build"
start=$(date +%s%N)
dbus-run-session -- flatpak-builder --user --install --force-clean --disable-rofiles-fuse build-dir com.example.RegProbe.json > "$out/build.txt" 2>&1
echo "flatpak-builder exit $? in $(( ($(date +%s%N) - start) / 1000000 )) ms"
tail -3 "$out/build.txt"
flatpak info --user com.example.RegProbe | head -12 > "$out/info.txt"
ls -R "$HOME/.local/share/flatpak/exports/share" > "$out/exports.txt"
cat "$HOME/.local/share/flatpak/exports/share/applications/com.example.RegProbe.desktop" > "$out/exported.desktop" 2>&1
cat "$HOME/.local/share/flatpak/exports/share/applications/com.example.RegProbe.Exec.desktop" > "$out/exported-exec.desktop" 2>&1
cat "$HOME/.local/share/flatpak/exports/share/dbus-1/services/com.example.RegProbe.service" > "$out/exported.service" 2>&1

# A runtime folder, as a desktop session has: the document portal mounts there, and Flatpak maps it into the sandbox.
export XDG_RUNTIME_DIR=/run/user/$(id -u)
export XDG_DATA_DIRS=$HOME/.local/share/flatpak/exports/share:/usr/local/share:/usr/share
update-mime-database "$HOME/.local/share/flatpak/exports/share/mime" > /dev/null 2>&1 || true
dbus-run-session -- xvfb-run -a -s "-screen 0 1280x800x24" bash "$build/session.sh" "$out"
echo "results in $out"
