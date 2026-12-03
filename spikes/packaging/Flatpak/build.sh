#!/usr/bin/env bash
# M4a step 7's spike: a Flatpak of WindowHost from its NativeAOT publication, with the files Spar would write (the
# manifest, the desktop file, the metainfo file, the icon), built by flatpak-builder in Spar's CI image with flatpak and
# flatpak-builder added, as the image's own user, and exported as a single-file bundle. The runtime and SDK are
# installed per user from Flathub first (flatpak install --user flathub org.gnome.Platform//<v> org.gnome.Sdk//<v>):
#   docker exec <container> bash /src/spikes/packaging/Flatpak/build.sh <publish folder> <version> [<runtime version>]
# Output in ~/flatpak/out: the bundle, the manifest and the build's log.
set -euo pipefail
prlimit --core=1 --pid $$
publish=$1
version=$2
runtime=${3:-51}
id=com.example.tests.WindowHost
exe=WindowHost
work=$HOME/flatpak
src=$work/src
out=$work/out
t() { local s=$(date +%s%N); "$@"; local e=$?; echo "TIME $(( ($(date +%s%N) - s) / 1000000 )) ms exit $e: $*"; return $e; }

rm -rf "$src" && mkdir -p "$src/app" "$out"
# The publication without its symbols, as the deb and the rpm carry it.
find "$publish" -maxdepth 1 -type f ! -name '*.pdb' ! -name '*.dbg' -exec cp {} "$src/app/" \;
cp ~/repo/tests/apps/WindowHost/assets/app.png "$src/$id.png"

cat > "$src/$id.desktop" <<EOF
[Desktop Entry]
Type=Application
Name=Spar Window Host
Comment=Spar window test app
Exec=$exe
Icon=$id
Terminal=false
StartupWMClass=$id
Categories=Utility;
EOF

cat > "$src/$id.metainfo.xml" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<component type="desktop-application">
  <id>$id</id>
  <name>Spar Window Host</name>
  <summary>Spar window test app</summary>
  <developer id="com.example"><name>Contoso</name></developer>
  <metadata_license>CC0-1.0</metadata_license>
  <project_license>LicenseRef-proprietary</project_license>
  <description><p>Spar window test app</p></description>
  <launchable type="desktop-id">$id.desktop</launchable>
  <content_rating type="oars-1.1" />
  <releases><release version="$version" date="$(date +%Y-%m-%d)" /></releases>
</component>
EOF

cat > "$src/$id.yml" <<EOF
id: $id
runtime: org.gnome.Platform
runtime-version: '$runtime'
sdk: org.gnome.Sdk
command: $exe
finish-args:
  - --share=ipc
  - --socket=wayland
  - --socket=fallback-x11
  - --device=dri
modules:
  - name: app
    buildsystem: simple
    build-commands:
      - mkdir -p /app/lib/$id /app/bin
      - cp -a app/. /app/lib/$id/
      - ln -s ../lib/$id/$exe /app/bin/$exe
      - install -Dm644 $id.desktop /app/share/applications/$id.desktop
      - install -Dm644 $id.metainfo.xml /app/share/metainfo/$id.metainfo.xml
      - install -Dm644 $id.png /app/share/icons/hicolor/256x256/apps/$id.png
    sources:
      - type: dir
        path: app
        dest: app
      - type: file
        path: $id.desktop
      - type: file
        path: $id.metainfo.xml
      - type: file
        path: $id.png
EOF
cp "$src/$id.yml" "$out/"

cd "$src"
t flatpak-builder --user --disable-rofiles-fuse --force-clean --repo="$work/repo" --state-dir="$work/state" \
  "$work/build" "$id.yml" > "$out/builder.log" 2>&1 || { tail -40 "$out/builder.log"; exit 1; }
grep -iE "warning|error|icon|appstream|compose" "$out/builder.log" | head -20
t flatpak build-bundle --runtime-repo=https://dl.flathub.org/repo/flathub.flatpakrepo "$work/repo" \
  "$out/WindowHost-$version-x64.flatpak" "$id"
ls -l "$out"
find "$work/build/files" -maxdepth 4 | sort | head -40
find "$work/build/export" | sort
