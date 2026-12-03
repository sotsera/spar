#!/bin/sh
# The spike's launcher (RESULTS.md): records how it was started, so a deep link and a file association show up as
# launches, then runs the Notebook. With DISTPROBE_ONLY set (inherited from whoever opened the link) it only records.
# APP_DIR is set by the package format's own launcher.
log=${DISTPROBE_LOG:-${XDG_STATE_HOME:-$HOME/.local/state}/distprobe/launches.log}
mkdir -p "$(dirname "$log")"
printf '%s pid=%s format=%s args=%s\n' "$(date +%H:%M:%S.%N)" "$$" "${DISTPROBE_FORMAT:-?}" "$*" >> "$log"
if [ -n "${DISTPROBE_ONLY:-}" ]; then
  exit 0
fi
exec "${APP_DIR:-/usr/lib/com.example.Notebook}/Notebook" "$@"
