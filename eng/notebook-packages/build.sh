#!/usr/bin/env bash
# The Notebook's Linux packages for the exit's proof of M4a (decision "The Notebook and the exit's proof: the
# implementation's choices (M4a step 9)"): the sample published by the SDK at 1.0.0 and at its own version, 2.0.0, as
# deb and rpm (and flatpak when flatpak-builder and the GNOME runtime are there), and Notebook.EndToEndTests published
# with NativeAOT, whose black-box tests install.sh runs against the installed app. In Spar's CI image
# (eng/linux-ci/Dockerfile), from the tree eng/linux-ci/run.sh's copy step put in ~/repo:
#   docker exec <container> bash /src/eng/linux-ci/run.sh copy client
#   docker exec <container> bash /src/eng/notebook-packages/build.sh [deb;rpm;flatpak]
#   docker cp <container>:/home/spar/notebook-packages artifacts/notebook-packages
# The packages are unsigned: a deb or rpm installs from the file without a signature.
set -euo pipefail
[ "${SPAR_CORE_DUMPS:-}" = 1 ] || prlimit --core=1 --pid $$
formats=${1:-deb;rpm}
repo=$HOME/repo
out=$HOME/notebook-packages
rm -rf "$out" && mkdir -p "$out/tests"
cd "$repo"

timed() {
  local start
  start=$(date +%s%N)
  "$@"
  local status=$?
  echo "STEP exit $status in $(( ($(date +%s%N) - start) / 1000000 )) ms: $*"
  return $status
}

# 2.0.0 is the project's own version, published last, so the sample's Production build ends at its own version.
for version in 1.0.0 2.0.0; do
  properties=(-p:SparPackages="${formats//;/%3B}")
  [ "$version" = 2.0.0 ] || properties+=(-p:Version=$version)
  timed dotnet publish samples/Notebook -c Release -r linux-x64 -nologo -v q "${properties[@]}" \
    > "$out/publish-$version.log" 2>&1 || { tail -30 "$out/publish-$version.log"; exit 1; }
  mkdir -p "$out/$version"
  cp samples/Notebook/bin/Production/packages/Notebook-$version-x64.* "$out/$version/"
done

# The black-box tests, as the CI's NativeAOT lane publishes a test project; their Production Notebook comes with them.
timed dotnet publish samples/Notebook.EndToEndTests -c Release -p:SparTestLane=Aot -nologo -v q -o "$out/tests" \
  > "$out/publish-tests.log" 2>&1 || { tail -30 "$out/publish-tests.log"; exit 1; }

ls -l "$out"/1.0.0 "$out"/2.0.0
echo "written $out"
