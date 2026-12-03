#!/usr/bin/env bash
# M4a step 7: the SDK's bundles of three versions, installed per user in turn in the container, as run.sh's session
# does: the middle version started, the newer one installed while it runs, the running app checked, the newer one
# started, then the older one installed (a downgrade) and started, which must refuse the newer data (exit 12).
#   docker exec <container> bash /src/spikes/packaging/Flatpak/upgrade.sh <old bundle> <middle bundle> <new bundle> <label>
set -uo pipefail
prlimit --core=1 --pid $$
old=$1
middle=$2
new=$3
out=$HOME/flatpak/out/$4
mkdir -p "$out"
exec > >(tee "$out/log.txt") 2>&1
id=com.example.tests.WindowHost
t() { local s=$(date +%s%N); "$@"; local e=$?; echo "TIME $(( ($(date +%s%N) - s) / 1000000 )) ms exit $e: $*"; return $e; }
install() { t flatpak install --user --noninteractive -y "$1" 2>&1 | grep -vE '^\s*$' | tail -2; flatpak list --user --app --columns=application,version; }
started() { grep -E 'ui-ready at|Upgrade|upgrade|newer|Newer|exit [0-9]+' "$1" | cut -c1-220 | head -8; }

dbus-run-session -- flatpak uninstall --user --noninteractive -y "$id" > /dev/null 2>&1
rm -rf "$HOME/.var/app/$id"

dbus-run-session -- xvfb-run -a -s "-screen 0 1280x800x24" bash -c "
  $(declare -f t install started)
  id=$id; out='$out'
  echo '== install the middle version'; install '$middle'
  flatpak run \$id > \"\$out/middle.txt\" 2>&1 &
  sleep 10
  echo '== install the newer version while it runs'; install '$new'
  echo '-- still running:'; flatpak ps --columns=pid,application; ps -eo pid,args | grep -E '[W]indowHost\$' | head -2
  pkill -TERM -x WindowHost; sleep 4
  echo '-- the middle version:'; started \"\$out/middle.txt\"
  echo '== start the newer version'
  flatpak run \$id > \"\$out/new.txt\" 2>&1 &
  sleep 10; pkill -TERM -x WindowHost; sleep 4
  started \"\$out/new.txt\"
  echo '== install the older version (a downgrade)'; install '$old'
  flatpak run \$id > \"\$out/old.txt\" 2>&1; echo \"older: exit \$?\"
  started \"\$out/old.txt\"
  echo '== app-version.json'; find \"\$HOME/.var/app/\$id\" -name app-version.json -exec cat {} \;; echo
"
dbus-run-session -- flatpak uninstall --user --noninteractive -y "$id" 2>&1 | tail -1
