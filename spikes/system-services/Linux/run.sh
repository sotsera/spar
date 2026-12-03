#!/bin/bash
# Runs the Linux probe in Spar's Linux CI image (the repository is mounted read-only at /src, so the probe is built
# from a copy in the home), on a private Xvfb with a session bus of its own, a private home and the core limit at
# 1 byte. Results go to /home/spar/system-spike-results, which docker cp takes out.
#   bash spikes/system-services/Linux/run.sh print|network|power
set -eu
mode=$1
here=$(cd "$(dirname "$0")" && pwd)
src=/home/spar/system-spike-src
results=/home/spar/system-spike-results
mkdir -p "$results"
if [ ! -f /home/spar/system-spike-built ] || [ "$here/Program.cs" -nt /home/spar/system-spike-built ]; then
  rm -rf "$src" && mkdir -p "$src/Linux" "$src/Windows"
  cp "$here"/*.cs "$here"/*.csproj "$here"/*.py "$src/Linux/" && cp "$here/../Windows/page.html" "$src/Windows/"
  dotnet build "$src/Linux" -c Release -nologo -v q >/dev/null
  touch /home/spar/system-spike-built
fi
probe="$src/Linux/bin/Release/net11.0/SystemProbe.dll"

home=/home/spar/linux-homes/system-spike-$mode
rm -rf "$home" && mkdir -p "$home"/{data,cache,config,runtime,webkit}
chmod 700 "$home/runtime"
export HOME=$home XDG_DATA_HOME=$home/data XDG_CACHE_HOME=$home/cache XDG_CONFIG_HOME=$home/config \
  XDG_RUNTIME_DIR=$home/runtime LIBGL_ALWAYS_SOFTWARE=1 GDK_BACKEND=x11

if [ "$mode" = power ]; then
  # A private bus stands in for the system bus: DBUS_SYSTEM_BUS_ADDRESS points GIO there.
  address=$(dbus-daemon --session --fork --print-address=1 --print-pid=3 3>"$home/bus.pid")
  export DBUS_SYSTEM_BUS_ADDRESS=$address
  python3 "$src/Linux/fake-logind.py" "$results/linux-power-fake.jsonl" &
  fake=$!
  sleep 1
  prlimit --core=1 dotnet "$probe" power "$results/linux-power.json"
  wait $fake || true
  kill "$(cat "$home/bus.pid")" 2>/dev/null || true
  exit 0
fi

display=:$((90 + RANDOM % 9))
Xvfb "$display" -screen 0 1920x1080x24 -nolisten tcp >/dev/null 2>&1 &
xvfb=$!
trap 'kill $xvfb 2>/dev/null || true' EXIT
sleep 1
export DISPLAY=$display
if [ "${2:-}" = wm ]; then
  openbox >/dev/null 2>&1 &
  sleep 1
fi
if [ "$mode" = network ]; then
  fifo=$home/switch
  mkfifo "$fifo"
  export SPAR_TEST_NETWORK_SWITCH=$fifo
  prlimit --core=1 dbus-run-session -- /src/eng/linux-ci/network-switch.sh dotnet "$probe" network "$results/linux-network.json" "$home/webkit"
else
  prlimit --core=1 dbus-run-session -- dotnet "$probe" "$mode" "$results/linux-$mode.json" "$home/webkit" \
    > "$results/linux-$mode.log" 2>&1
fi
