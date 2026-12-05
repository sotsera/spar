#!/usr/bin/env bash
# The exit's proof of M4a on Linux (decision "The Notebook and the exit's proof: the implementation's choices (M4a step
# 9)"): the Notebook's deb or rpm (build.sh) on a stock distribution container. The distribution's package manager
# installs 1.0.0 with its dependencies; then, as an ordinary user under Xvfb and a private session bus: 1.0.0 started
# from its menu entry, a plain page written as a Notebook before 2.0 kept one, 2.0.0 installed and started (its upgrade
# gives the page a front matter), the black-box tests run against the installed executable, 1.0.0 offered as a
# downgrade (and, where the manager allows it, started on 2.0's data, which it refuses with exit code 12), and removal
# with the data kept. Before the downgrade, launches.sh checks M4b's exit: links, files and notifications reaching the
# installed app, with dunst, the desktop portal and xdotool added as tools. Each check prints PASS or FAIL; the script's
# exit code is the number of failures.
#   docker run --rm --security-opt seccomp=unconfined --security-opt systempaths=unconfined --shm-size=1g \
#     -v <repo>:/src:ro -v <repo>/artifacts/notebook-packages:/pkgs:ro -v <results>:/out <image> \
#     bash /src/eng/notebook-packages/install.sh <label>
# seccomp and /proc are unmasked for WebKit's bwrap sandbox, as in Spar's CI container.
set -uo pipefail
label=$1
out=/out/$label
mkdir -p "$out"
exec > >(tee "$out/log.txt") 2>&1
tee_pid=$!
prlimit --core=1 --pid $$ 2>/dev/null
. /etc/os-release
echo "== $PRETTY_NAME, $(uname -r)"
id=com.example.Notebook
package=com.example.notebook
desktop=/usr/share/applications/$id.desktop
executable=/usr/lib/$id/Notebook
failures=0

t() { local s=$(date +%s%N); "$@"; local e=$?; echo "TIME $(( ($(date +%s%N) - s) / 1000000 )) ms exit $e: $*"; return $e; }
check() { if eval "$2"; then echo "PASS $1"; else echo "FAIL $1"; failures=$((failures + 1)); fi; }

if command -v apt-get >/dev/null; then
  export DEBIAN_FRONTEND=noninteractive
  t apt-get update -qq
  install_pkg() { t apt-get install -y "$@" > "$out/apt-$(date +%s%N).txt" 2>&1; }
  tools() { t apt-get install -y --no-install-recommends xvfb xauth dbus dbus-user-session at-spi2-core libglib2.0-bin procps passwd \
    dunst xdg-desktop-portal xdg-desktop-portal-gtk xdotool >/dev/null; }
  remove_pkg() { t apt-get remove -y "$package" >/dev/null; }
  installed() { dpkg-query -W -f='${Version}' "$package" 2>/dev/null; }
  pkg() { echo "/pkgs/$1/Notebook-$1-x64.deb"; }
  downgrade_allowed=(--allow-downgrades)
else
  install_pkg() { t dnf install -y "$@" > "$out/dnf-$(date +%s%N).txt" 2>&1; }
  tools() { t dnf install -y --setopt=install_weak_deps=False xorg-x11-server-Xvfb xorg-x11-xauth dbus-daemon dbus-tools at-spi2-core glib2 procps-ng shadow-utils util-linux which \
    dunst xdg-desktop-portal xdg-desktop-portal-gtk xdotool >/dev/null; }
  remove_pkg() { t dnf remove -y "$package" >/dev/null; }
  installed() { rpm -q --qf '%{VERSION}' "$package" 2>/dev/null; }
  pkg() { echo "/pkgs/$1/Notebook-$1-x64.rpm"; }
  downgrade_allowed=()
fi

echo "== install 1.0.0 with its dependencies"
install_pkg "$(pkg 1.0.0)"
check "1.0.0 installed" '[ "$(installed)" = 1.0.0 ] && [ -x "$executable" ] && [ -f "$desktop" ]'

echo "== tools for the checks (not the app's dependencies)"
tools
useradd -m tester
mkdir -p /tmp/tester-run && chown tester /tmp/tester-run && chmod 700 /tmp/tester-run
as() { runuser -u tester -- env HOME=/home/tester XDG_RUNTIME_DIR=/tmp/tester-run "$@"; }
data=/home/tester/.local/share/$id
log=$data/logs/app.log
pages=$data/data/pages

# The app from its menu entry (GIO reads the desktop file's Exec, as a desktop's launcher does), until its log has a
# new ui-ready line and its data root records the version; then SIGTERM, which closes it as the session's end does.
start_and_stop() {
  local version=$1
  cat > /tmp/session.sh <<EOF
before=\$(grep -c ' ui-ready at ' "$log" 2>/dev/null || echo 0)
gio launch "$desktop"
for i in \$(seq 1 120); do
  now=\$(grep -c ' ui-ready at ' "$log" 2>/dev/null || echo 0)
  [ "\$now" -gt "\$before" ] && grep -q '"$version"' "$data/app-version.json" 2>/dev/null && break
  sleep 0.5
done
grep ' ui-ready at ' "$log" | tail -1
sleep 1
pkill -TERM -u tester -x Notebook
sleep 3
EOF
  chmod 755 /tmp/session.sh
  as dbus-run-session -- xvfb-run -a -s "-screen 0 1280x800x24" sh /tmp/session.sh > "$out/run-$version.txt" 2>&1
  cat "$out/run-$version.txt"
  check "$version started from its menu entry and recorded" 'grep -q "\"$version\"" "$data/app-version.json"'
}

echo "== 1.0.0 from its menu entry"
start_and_stop 1.0.0

echo "== a plain page, as a Notebook before 2.0 kept one"
as mkdir -p "$pages"
as sh -c "printf -- '- Bread\n- Olives\n' > '$pages/Groceries.md'"

echo "== 2.0.0 installed over 1.0.0"
install_pkg "$(pkg 2.0.0)"
check "2.0.0 installed" '[ "$(installed)" = 2.0.0 ]'
start_and_stop 2.0.0
check "the plain page has 2.0's front matter under its id" \
  '[ "$(ls "$pages")" = groceries.md ] && head -2 "$pages/groceries.md" | tail -1 | grep -qx "title: Groceries"'
check "the upgrade logged it" 'grep -q "Gave 1 pages from before 2.0 a front matter (groceries)" "$log"'

echo "== the black-box tests against the installed executable"
cp -r /pkgs/tests /home/tester/tests && chown -R tester /home/tester/tests
as env SPAR_BLACKBOX_EXECUTABLE_NOTEBOOK="$executable" SPAR_TEST_RESULTS="$out/test-results" \
  SPAR_TEST_ARTIFACTS=/home/tester/artifacts /home/tester/tests/Notebook.EndToEndTests -trait Surface=BlackBox \
  > "$out/blackbox.txt" 2>&1
blackbox=$?
tail -8 "$out/blackbox.txt"
check "the black-box tests pass against the installed app" '[ $blackbox = 0 ]'

echo "== links, files and notifications"
mkdir -p "$out/launches" && chown tester "$out/launches"
# From the user's home, as a desktop session starts: the services the bus starts (the portal's save dialog) open there.
(cd /home/tester && as dbus-run-session -- xvfb-run -a -s "-screen 0 1280x800x24" bash /src/eng/notebook-packages/launches.sh host "$data" \
  "$out/launches") > "$out/launches.txt" 2>&1
cat "$out/launches.txt"
failures=$((failures + $(grep -c '^FAIL' "$out/launches.txt")))

echo "== 1.0.0 offered as a downgrade"
install_pkg "$(pkg 1.0.0)"
echo "installed now: $(installed)"
if [ "$(installed)" = 2.0.0 ]; then
  echo "refused by the manager; installing it anyway (${downgrade_allowed[*]})"
  install_pkg "${downgrade_allowed[@]}" "$(pkg 1.0.0)"
fi

check "1.0.0 installed for the app's own check" '[ "$(installed)" = 1.0.0 ]'
as dbus-run-session -- xvfb-run -a -s "-screen 0 1280x800x24" timeout 20 "$executable" > "$out/run-downgraded.txt" 2>&1
grep -E "NewerData|newer|Exit code" "$out/run-downgraded.txt" | cut -c1-240 | head -4
check "1.0.0 refuses 2.0's data (exit code 12)" 'grep -q "Exit code 12" "$out/run-downgraded.txt" && grep -q "\"2.0.0\"" "$data/app-version.json"'

echo "== remove"
remove_pkg
check "every file of the package is gone" '[ ! -e /usr/lib/$id ] && [ ! -e "$desktop" ] && [ -z "$(find /usr/share/icons -name "$id.png")" ]'
check "the data root is kept" 'grep -q "\"2.0.0\"" "$data/app-version.json" && [ -f "$pages/groceries.md" ]'

echo "== $failures failures"
# The log's tee ends once stdout closes; waiting for it keeps the last lines when the container stops at once.
exec >&- 2>&-
wait $tee_pid
exit $failures
