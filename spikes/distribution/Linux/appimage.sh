#!/usr/bin/env bash
# The AppImage (RESULTS.md): the Notebook with the system's WebKitGTK (nothing bundled), built in a stock Ubuntu
# container from the staged tree build.sh made, with appimagetool run without FUSE:
#   docker run --rm -v <repo>:/src:ro -v <repo>/artifacts/distribution/linux:/out ubuntu:24.04 bash /src/spikes/distribution/Linux/appimage.sh
set -euo pipefail
export DEBIAN_FRONTEND=noninteractive
apt-get update -qq && apt-get install -y --no-install-recommends file curl ca-certificates >/dev/null
files=/src/spikes/distribution/Linux/files
tool=/out/tools/appimagetool-x86_64.AppImage
if [ ! -x "$tool" ]; then
  mkdir -p /out/tools
  curl -fsSL -o "$tool" https://github.com/AppImage/appimagetool/releases/download/continuous/appimagetool-x86_64.AppImage
  chmod +x "$tool"
fi
ls -l "$tool"

appdir=/tmp/Notebook.AppDir
rm -rf "$appdir" && cp -a /out/stage "$appdir"
cp "$files/com.example.Notebook.desktop" "$appdir/"
cp /out/icon.png "$appdir/com.example.Notebook.png"
cat > "$appdir/AppRun" <<'EOF'
#!/bin/sh
here=$(dirname "$(readlink -f "$0")")
export APP_DIR="$here/usr/lib/com.example.Notebook" DISTPROBE_FORMAT=${DISTPROBE_FORMAT:-appimage}
exec "$here/usr/bin/com.example.Notebook" "$@"
EOF
chmod +x "$appdir/AppRun"
start=$(date +%s%N)
ARCH=x86_64 "$tool" --appimage-extract-and-run --no-appstream "$appdir" /out/Notebook-x86_64.AppImage > /out/appimagetool.log 2>&1 || { tail -20 /out/appimagetool.log; exit 1; }
echo "AppImage: $(( ($(date +%s%N) - start) / 1000000 )) ms, $(stat -c %s /out/Notebook-x86_64.AppImage) bytes"
grep -iE "runtime|squashfs|compress" /out/appimagetool.log | head -5
