#!/usr/bin/env bash
# The SDK's deb and rpm of WindowHost (M4a step 6, docs/evidence/m4a-linux-packages.md), in three versions for the
# install, upgrade and downgrade session (install.sh), built in Spar's CI image (eng/linux-ci/Dockerfile, which has
# dpkg-deb and rpmbuild) from the tree eng/linux-ci/run.sh's copy step put in ~/repo:
#   docker exec <container> bash /src/eng/linux-ci/run.sh copy client
#   docker exec <container> bash /src/spikes/packaging/Linux/build.sh
#   docker cp <container>:/home/spar/linux-packages artifacts/packaging/payload/linux-sdk
# The facts WindowHost's project lacks (Company, Description) come from the command line, so the project is untouched.
set -euo pipefail
prlimit --core=1 --pid $$
repo=$HOME/repo
out=$HOME/linux-packages
rm -rf "$out" && mkdir -p "$out"
cd "$repo"
for version in 1.2.0 1.3.0 1.1.0; do
  start=$(date +%s%N)
  dotnet publish tests/apps/WindowHost -c Release -r linux-x64 -nologo -v q \
    -p:SparPackages=deb%3Brpm -p:Version=$version -p:Company=Contoso -p:Description="Spar's window test app" \
    > "$out/publish-$version.log" 2>&1 || { tail -30 "$out/publish-$version.log"; exit 1; }
  echo "publish $version: $(( ($(date +%s%N) - start) / 1000000 )) ms"
  cp tests/apps/WindowHost/bin/Production/packages/WindowHost-$version-x64.{deb,rpm} "$out/"
done

publish=$(dirname "$(find tests/apps/WindowHost/bin/Production -path '*/publish/WindowHost' | head -1)")
{
  echo "publish folder:"; ls -l "$publish"
  echo "packages:"; ls -l "$out"/*.deb "$out"/*.rpm
  echo "deb control:"; dpkg-deb --field "$out/WindowHost-1.2.0-x64.deb"
  echo "deb contents:"; dpkg-deb --contents "$out/WindowHost-1.2.0-x64.deb"
  echo "rpm info:"; rpm -qip "$out/WindowHost-1.2.0-x64.rpm"
  echo "rpm requires:"; rpm -qp --requires "$out/WindowHost-1.2.0-x64.rpm"
  echo "rpm files:"; rpm -qplv "$out/WindowHost-1.2.0-x64.rpm"
} > "$out/packages.txt" 2>&1
echo "written $out"
