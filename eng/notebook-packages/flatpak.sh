#!/usr/bin/env bash
# The exit's proof of M4a for the Flatpak, as far as a container allows (decision "The Notebook and the exit's proof:
# the implementation's choices (M4a step 9)"): the Notebook's bundles (build.sh with flatpak) installed per user in
# Spar's CI image with flatpak added and the GNOME runtime installed per user, under Xvfb and a private session bus:
# 1.0.0 installed and run, a plain page written as a Notebook before 2.0 kept one, 2.0.0 installed and run (its upgrade
# gives the page a front matter), 1.0.0 installed over it (Flatpak allows it) and run, which refuses 2.0's data with
# exit code 12, and removal with the data in ~/.var/app kept. Before the downgrade, launches.sh checks M4b's exit:
# links, files and notifications reaching the app through its exports and the portals. The black-box tests do not run
# here: inside the sandbox the app takes its data folders from Flatpak, not from the fixture. A real desktop is a check
# that needs the user.
#   docker exec -u root <container> bash /src/eng/notebook-packages/flatpak-setup.sh
#   docker exec <container> bash /src/eng/notebook-packages/flatpak.sh <packages folder> <label>
# Each check prints PASS or FAIL; the script's exit code is the number of failures.
set -uo pipefail
prlimit --core=1 --pid $$
packages=$1
out=$HOME/notebook-packages-results/$2
mkdir -p "$out"
exec > >(tee "$out/log.txt") 2>&1
tee_pid=$!
id=com.example.Notebook
data=$HOME/.var/app/$id/data/$id
log=$data/logs/app.log
pages=$data/data/pages
failures=0

t() { local s=$(date +%s%N); "$@"; local e=$?; echo "TIME $(( ($(date +%s%N) - s) / 1000000 )) ms exit $e: $*"; return $e; }
check() { if eval "$2"; then echo "PASS $1"; else echo "FAIL $1"; failures=$((failures + 1)); fi; }
install() { t dbus-run-session -- flatpak install --user --noninteractive -y "$packages/$1/Notebook-$1-x64.flatpak" 2>&1 | grep -vE '^\s*$' | tail -2; }
version() { flatpak info --user "$id" 2>/dev/null | sed -n 's/^ *Version: //p'; }

# One run under Xvfb and a private session bus, until a new ui-ready line and the version's record, then SIGTERM.
run() {
  local version=$1
  dbus-run-session -- xvfb-run -a -s "-screen 0 1280x800x24" bash -c "
    before=\$(grep -c ' ui-ready at ' '$log' 2>/dev/null || echo 0)
    flatpak run $id > '$out/run-$version.txt' 2>&1 &
    for i in \$(seq 1 120); do
      now=\$(grep -c ' ui-ready at ' '$log' 2>/dev/null || echo 0)
      [ \"\$now\" -gt \"\$before\" ] && grep -q '\"$version\"' '$data/app-version.json' 2>/dev/null && break
      sleep 0.5
    done
    grep ' ui-ready at ' '$log' | tail -1
    sleep 1; pkill -TERM -x Notebook; sleep 4
  "
  check "$version ran in its sandbox and recorded" 'grep -q "\"$version\"" "$data/app-version.json"'
}

dbus-run-session -- flatpak uninstall --user --noninteractive -y "$id" > /dev/null 2>&1
rm -rf "$HOME/.var/app/$id"

echo "== install and run 1.0.0"
install 1.0.0
check "1.0.0 installed" '[ "$(version)" = 1.0.0 ]'
run 1.0.0

echo "== a plain page, as a Notebook before 2.0 kept one"
mkdir -p "$pages"
printf -- '- Bread\n- Olives\n' > "$pages/Groceries.md"

echo "== install and run 2.0.0"
install 2.0.0
check "2.0.0 installed" '[ "$(version)" = 2.0.0 ]'
run 2.0.0
check "the plain page has 2.0's front matter under its id" \
  '[ "$(ls "$pages")" = groceries.md ] && head -2 "$pages/groceries.md" | tail -1 | grep -qx "title: Groceries"'
check "the upgrade logged it" 'grep -q "Gave 1 pages from before 2.0 a front matter (groceries)" "$log"'

# The desktop's environment: Flatpak's exports among the data folders (the desktop file, the MIME types, the D-Bus
# service a notification's click starts), and the runtime folder where the document portal mounts.
echo "== links, files and notifications"
export XDG_RUNTIME_DIR=/run/user/$(id -u)
export XDG_DATA_DIRS=$HOME/.local/share/flatpak/exports/share:/usr/local/share:/usr/share
update-mime-database "$HOME/.local/share/flatpak/exports/share/mime" > /dev/null 2>&1
dbus-run-session -- xvfb-run -a -s "-screen 0 1280x800x24" bash /src/eng/notebook-packages/launches.sh flatpak "$data" \
  "$out/launches" > "$out/launches.txt" 2>&1
cat "$out/launches.txt"
failures=$((failures + $(grep -c '^FAIL' "$out/launches.txt")))

echo "== 1.0.0 installed over 2.0.0 and run on its data"
install 1.0.0
echo "installed now: $(version)"
dbus-run-session -- xvfb-run -a -s "-screen 0 1280x800x24" timeout 20 flatpak run "$id" > "$out/run-downgraded.txt" 2>&1
grep -E "NewerData|Exit code" "$out/run-downgraded.txt" | cut -c1-240 | head -3
check "1.0.0 refuses 2.0's data (exit code 12)" 'grep -q "Exit code 12" "$out/run-downgraded.txt" && grep -q "\"2.0.0\"" "$data/app-version.json"'

echo "== remove"
t dbus-run-session -- flatpak uninstall --user --noninteractive -y "$id" 2>&1 | tail -1
check "the app is gone" '! flatpak info --user "$id" > /dev/null 2>&1'
check "the data in ~/.var/app is kept" 'grep -q "\"2.0.0\"" "$data/app-version.json" && [ -f "$pages/groceries.md" ]'

echo "== $failures failures"
# The log's tee ends once stdout closes; waiting for it keeps the last lines when the container stops at once.
exec >&- 2>&-
wait $tee_pid
exit $failures
