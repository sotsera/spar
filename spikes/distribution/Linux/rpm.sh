#!/usr/bin/env bash
# The rpm (RESULTS.md), built in a stock Fedora container from the staged tree build.sh made:
#   docker run --rm -v <repo>:/src:ro -v <repo>/artifacts/distribution/linux:/out fedora:43 bash /src/spikes/distribution/Linux/rpm.sh
set -euo pipefail
dnf install -y rpm-build >/dev/null
for version in 1.0.0 2.0.0; do
  top=/tmp/rpm-$version
  mkdir -p "$top/SPECS"
  cat > "$top/SPECS/notebook.spec" <<EOF
# NativeAOT output is already stripped of its symbols, and has no debug package.
%global debug_package %{nil}
%global __os_install_post %{nil}
Name: com.example.notebook
Version: $version
Release: 1
Summary: The distribution spike's Spar app
License: MIT
BuildArch: x86_64
Requires: webkitgtk6.0
Requires: gtk4

%description
The Notebook sample, packaged to measure what an rpm gives a Spar app.

%install
cp -a /out/stage/. %{buildroot}/
sed -i "s/^# launches/DISTPROBE_FORMAT=\\\${DISTPROBE_FORMAT:-rpm-$version}\n# launches/" %{buildroot}/usr/bin/com.example.Notebook

%files
/usr/lib/com.example.Notebook
/usr/bin/com.example.Notebook
/usr/share/applications/com.example.Notebook.desktop
/usr/share/mime/packages/com.example.Notebook.xml
/usr/share/icons/hicolor/256x256/apps/com.example.Notebook.png
EOF
  start=$(date +%s%N)
  rpmbuild -bb --define "_topdir $top" "$top/SPECS/notebook.spec" > "$top/build.log" 2>&1 || { tail -20 "$top/build.log"; exit 1; }
  cp "$top"/RPMS/x86_64/*.rpm /out/
  echo "rpm $version: $(( ($(date +%s%N) - start) / 1000000 )) ms, $(stat -c %s /out/com.example.notebook-$version-1.x86_64.rpm) bytes"
  rpm -qp --requires /out/com.example.notebook-$version-1.x86_64.rpm | tr '\n' ' '; echo
done
