#!/usr/bin/env bash
# The root half of flatpak.sh's container (Spar's CI image, Ubuntu 24.04): Flatpak and flatpak-builder for build.sh's
# flatpak format, and for the checks a notification server (dunst), the desktop portal with its GTK backend (the save
# dialog, the notification portal, the document portal that file forwarding needs) and xdotool (the keys of the export);
# then the system bus Flatpak's installation wants, and the image user's runtime folder, where the document portal
# mounts. The container needs /dev/fuse and SYS_ADMIN for the document portal:
#   docker run -d --name <container> --init --shm-size=1g --security-opt seccomp=unconfined \
#     --security-opt systempaths=unconfined --security-opt apparmor=unconfined --device /dev/fuse --cap-add SYS_ADMIN \
#     -v <repo>:/src:ro <Spar's CI image> sleep infinity
#   docker exec -u root <container> bash /src/eng/notebook-packages/flatpak-setup.sh
set -euo pipefail
export DEBIAN_FRONTEND=noninteractive
apt-get update -q
apt-get install -y -q --no-install-recommends flatpak flatpak-builder dunst xdg-desktop-portal xdg-desktop-portal-gtk \
  xdotool desktop-file-utils shared-mime-info > /dev/null
mkdir -p /run/dbus
pgrep -x dbus-daemon > /dev/null || { rm -f /run/dbus/pid; dbus-daemon --system --fork; }
user=$(id -u spar 2>/dev/null || echo 1000)
mkdir -p "/run/user/$user" && chown "$user:$user" "/run/user/$user" && chmod 700 "/run/user/$user"
dpkg-query -W flatpak flatpak-builder dunst xdg-desktop-portal xdg-desktop-portal-gtk xdotool
