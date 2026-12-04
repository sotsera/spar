#!/usr/bin/env bash
# The distribution spike's Linux packages (RESULTS.md), built in Spar's CI image (Ubuntu 24.04) with the repository
# mounted read-only at /src and the output at /out:
#   docker run --rm -v <repo>:/src:ro -v <repo>/artifacts/distribution/linux:/out spar-linux-ci:<tag> bash /src/spikes/distribution/Linux/build.sh
# It publishes the Notebook with NativeAOT for linux-x64, records its glibc floor and libraries, and builds a deb in two
# versions. The rpm, the AppImage and the Flatpak are built from /out/stage in their
# own containers (rpm.sh, appimage.sh, flatpak.sh).
set -euo pipefail
prlimit --core=1 --pid $$
files=/src/spikes/distribution/Linux/files
repo=$HOME/repo
rm -rf "$repo" && mkdir -p "$repo"
tar -C /src --exclude=./.git --exclude=./artifacts --exclude=./spikes --exclude=bin --exclude=obj --exclude=node_modules -cf - . | tar -C "$repo" -xf -
(cd "$repo/src/Spar.Client" && npm ci --ignore-scripts >/dev/null && npm run build >/dev/null)

start=$(date +%s)
(cd "$repo" && dotnet publish samples/Notebook -c Release -r linux-x64 -o /out/notebook -v q)
echo "publish: $(( $(date +%s) - start )) s"
rm -f /out/notebook/*.dbg
ls -l /out/notebook

# What the executable needs from the system.
{
  echo "glibc floor: $(objdump -T /out/notebook/Notebook | grep -o 'GLIBC_[0-9.]*' | sort -uV | tail -1)"
  echo "needed:"; objdump -p /out/notebook/Notebook | awk '/NEEDED/ {print "  " $2}'
  echo "loaded at run time (dlopen):"; strings /out/notebook/Notebook | grep -E '^lib(webkitgtk|gtk-4|javascriptcoregtk|soup|gio|glib|gobject|secret|notify|cups|portal)[^ ]*\.so[.0-9]*$' | sort -u | sed 's/^/  /'
} | tee /out/notebook-needs.txt

# A staged tree every format starts from.
stage=/out/stage
rm -rf "$stage" && mkdir -p "$stage/usr/lib/com.example.Notebook" "$stage/usr/bin" "$stage/usr/share/applications" \
  "$stage/usr/share/mime/packages" "$stage/usr/share/icons/hicolor/256x256/apps"
cp /out/notebook/Notebook "$stage/usr/lib/com.example.Notebook/"
install -m 755 "$files/launcher.sh" "$stage/usr/bin/com.example.Notebook"
cp "$files/com.example.Notebook.desktop" "$stage/usr/share/applications/"
cp "$files/com.example.Notebook.xml" "$stage/usr/share/mime/packages/"
cp /out/icon.png "$stage/usr/share/icons/hicolor/256x256/apps/com.example.Notebook.png"

# deb: WebKitGTK and GTK as dependencies, in two versions for the upgrade.
for version in 1.0.0 2.0.0; do
  root=/out/deb-root-$version
  rm -rf "$root" && cp -a "$stage" "$root" && mkdir -p "$root/DEBIAN"
  sed -i "s/^# launches/DISTPROBE_FORMAT=\${DISTPROBE_FORMAT:-deb-$version}\n# launches/" "$root/usr/bin/com.example.Notebook"
  cat > "$root/DEBIAN/control" <<EOF
Package: com.example.notebook
Version: $version
Architecture: amd64
Maintainer: Spar spike <spike@example.com>
Depends: libwebkitgtk-6.0-4, libgtk-4-1
Installed-Size: $(du -sk "$root/usr" | cut -f1)
Section: misc
Priority: optional
Description: The distribution spike's Spar app
 The Notebook sample, packaged to measure what a deb gives a Spar app.
EOF
  start=$(date +%s%N)
  dpkg-deb --root-owner-group -Zxz --build "$root" "/out/com.example.notebook_${version}_amd64.deb" >/dev/null
  echo "deb $version: $(( ($(date +%s%N) - start) / 1000000 )) ms, $(stat -c %s "/out/com.example.notebook_${version}_amd64.deb") bytes"
done

