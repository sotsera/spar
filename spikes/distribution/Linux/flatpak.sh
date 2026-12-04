#!/usr/bin/env bash
# The Flatpak (RESULTS.md): the Notebook on the GNOME runtime from Flathub, built with flatpak-builder in a stock Fedora
# container from the staged tree build.sh made, and exported as a single-file bundle. No icon: exporting one validates it
# in a bwrap sandbox, which root in the container cannot create ("Creating new namespace failed"):
#   docker run --rm --security-opt seccomp=unconfined --security-opt systempaths=unconfined --security-opt apparmor=unconfined \
#     -v <repo>:/src:ro -v <repo>/artifacts/distribution/linux:/out fedora:43 bash /src/spikes/distribution/Linux/flatpak.sh
set -euo pipefail
t() { local s=$(date +%s%N); "$@"; local e=$?; echo "TIME $(( ($(date +%s%N) - s) / 1000000 )) ms exit $e: $*"; return $e; }
dnf install -y flatpak flatpak-builder >/dev/null
t flatpak remote-add --user --if-not-exists flathub https://dl.flathub.org/repo/flathub.flatpakrepo
branch=$(flatpak remote-ls --user flathub --runtime --columns=application,branch | awk '$1 == "org.gnome.Platform" && $2 ~ /^[0-9]+$/ {print $2}' | sort -n | tail -1)
echo "GNOME runtime: $branch"

work=/tmp/flatpak
mkdir -p "$work/src"
cp /out/stage/usr/lib/com.example.Notebook/Notebook /src/spikes/distribution/Linux/files/launcher.sh \
  /src/spikes/distribution/Linux/files/com.example.Notebook.desktop /src/spikes/distribution/Linux/files/com.example.Notebook.xml \
  /out/icon.png "$work/src/"
cat > "$work/src/com.example.Notebook.yml" <<EOF
id: com.example.Notebook
runtime: org.gnome.Platform
runtime-version: '$branch'
sdk: org.gnome.Sdk
command: com.example.Notebook
finish-args:
  - --share=ipc
  - --socket=wayland
  - --socket=fallback-x11
  - --device=dri
modules:
  - name: notebook
    buildsystem: simple
    build-commands:
      - install -Dm755 Notebook /app/lib/com.example.Notebook/Notebook
      - install -Dm755 launcher.sh /app/bin/com.example.Notebook
      - sed -i 's|/usr/lib/com.example.Notebook|/app/lib/com.example.Notebook|' /app/bin/com.example.Notebook
      - sed -i 's/^# launches/DISTPROBE_FORMAT=\${DISTPROBE_FORMAT:-flatpak}\n# launches/' /app/bin/com.example.Notebook
      - install -Dm644 com.example.Notebook.desktop /app/share/applications/com.example.Notebook.desktop
      - install -Dm644 com.example.Notebook.xml /app/share/mime/packages/com.example.Notebook.xml
    sources:
      - type: file
        path: Notebook
      - type: file
        path: launcher.sh
      - type: file
        path: com.example.Notebook.desktop
      - type: file
        path: com.example.Notebook.xml
EOF
cd "$work/src"
t flatpak-builder --user --disable-rofiles-fuse --install-deps-from=flathub --force-clean --repo="$work/repo" "$work/build" com.example.Notebook.yml > "$work/builder.log" 2>&1 \
  || { tail -30 "$work/builder.log"; exit 1; }
grep -E "Installing|Downloading|org.gnome" "$work/builder.log" | head -10
t flatpak build-bundle --runtime-repo=https://dl.flathub.org/repo/flathub.flatpakrepo "$work/repo" /out/com.example.Notebook.flatpak com.example.Notebook
ls -l /out/com.example.Notebook.flatpak
echo "runtime $branch:"; du -sh ~/.local/share/flatpak/runtime/org.gnome.Platform/x86_64/$branch 2>/dev/null
find ~/.local/share/flatpak/runtime/org.gnome.Platform/x86_64/$branch -name 'libwebkitgtk-6.0.so*' -o -name 'WebKitWebProcess' 2>/dev/null | head -4
echo "$branch" > /out/flatpak-branch.txt
