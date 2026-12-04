#!/usr/bin/env bash
# The registration spike's Linux container (RESULTS.md), as root: Spar's CI image (Ubuntu 24.04, Xvfb, D-Bus) with a
# real notification server (dunst), the desktop portal and its GTK backend, Flatpak and flatpak-builder, and the
# desktop-file and MIME tools; then a system bus, which Flatpak's installation wants. The FUSE device and SYS_ADMIN are
# for the document portal, which Flatpak's file forwarding needs.
#   docker run -d --name spar-registration --init --shm-size=1g --security-opt seccomp=unconfined \
#     --security-opt systempaths=unconfined --security-opt apparmor=unconfined --device /dev/fuse --cap-add SYS_ADMIN \
#     -v "$PWD:/src:ro" spar-linux-ci:m4a sleep infinity
#   docker exec -u root spar-registration bash /src/spikes/registration/Linux/setup.sh
#   docker exec spar-registration bash /src/spikes/registration/Linux/run.sh
set -euo pipefail
export DEBIAN_FRONTEND=noninteractive
apt-get update -q
apt-get install -y -q --no-install-recommends dunst libnotify-bin xdg-desktop-portal xdg-desktop-portal-gtk flatpak \
  flatpak-builder desktop-file-utils shared-mime-info xdg-utils python3-gi gir1.2-glib-2.0 dbus-x11 > /dev/null
mkdir -p /run/dbus
pgrep -x dbus-daemon > /dev/null || dbus-daemon --system --fork
mkdir -p /run/user/1000 && chown 1000:1000 /run/user/1000 && chmod 700 /run/user/1000
dpkg-query -W dunst xdg-desktop-portal xdg-desktop-portal-gtk flatpak flatpak-builder python3-gi
