#!/bin/bash
# Runs every crash mode in Spar's Linux CI image, with the core limit at 1 byte, and records each exit code, the time
# to end and the files written. Writes /home/spar/linux-crash.txt (the repository is read-only there; docker cp takes it out).
#   bash spikes/system-services/Crash/run-linux.sh   (inside the container, from /src)
set -u
here=$(cd "$(dirname "$0")" && pwd)
out=/home/spar/crash-spike
bin=/home/spar/crash-spike-bin
rm -rf "$out" && mkdir -p "$out"
rm -rf /home/spar/crash-src && cp -r "$here" /home/spar/crash-src && rm -rf /home/spar/crash-src/bin /home/spar/crash-src/obj
dotnet publish /home/spar/crash-src -c Release -r linux-x64 -o "$bin" -nologo -v q >/dev/null || exit 1
report=/home/spar/linux-crash.txt
: > "$report"
for handler in none handler-false handler-true; do
  for mode in clean main thread pool task callback stack failfast fault abort; do
    folder="$out/$handler"
    start=$(date +%s%N)
    prlimit --core=1 "$bin/Crash" "$mode" "$folder" "$handler" > "$folder.$mode.stdout" 2>&1
    code=$?
    ms=$(( ($(date +%s%N) - start) / 1000000 ))
    echo "== $handler $mode: exit $code after $ms ms" >> "$report"
    for f in "$folder/$mode".*.txt; do [ -e "$f" ] && echo "   $(basename "$f"): $(head -c 300 "$f" | tr '\n' ' ')" >> "$report"; done
    echo "   stderr: $(head -c 300 "$folder.$mode.stdout" | tr '\n' ' ')" >> "$report"
  done
done
