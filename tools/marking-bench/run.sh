#!/bin/sh
# Draws all scenarios with the rules of the working tree and of an earlier revision, and writes
# a page that shows both. Needs Docker and the game assemblies in _managed (see README.md).
#   ./run.sh [-b revision] [-m folder with the game's Managed] [-o output folder] [name filter]
set -e
here=$(cd "$(dirname "$0")" && pwd); repo=$(cd "$here/../.." && pwd)
base=HEAD; managed=$repo/_managed/Managed; out=$here/out
while getopts b:m:o: option; do case $option in b) base=$OPTARG ;; m) managed=$OPTARG ;; o) out=$OPTARG ;; *) exit 2 ;; esac; done
shift $((OPTIND - 1))
mkdir -p "$out/base"; rm -rf "$out/base/src" "$out/before.json" "$out/after.json"
# A revision from before the rules were split off cannot be compared with.
if git -C "$repo" cat-file -e "$base:src/TownRoadLane/Systems/Auto/AutoMarkingRules.cs" 2>/dev/null; then
    git -C "$repo" archive "$base" src/TownRoadLane | tar -x -C "$out/base"
fi
# Build output stays in a volume, so that only what changed is compiled again.
docker run --rm -e "FILTER=${1:-}" -v "$repo:/repo:ro" -v "$managed:/managed:ro" -v "$out:/out" -v ${BENCH_VOLUME:-marking-bench}:/build \
    -e MANAGED=/managed -e DOTNET_CLI_TELEMETRY_OPTOUT=1 -e DOTNET_NOLOGO=1 mcr.microsoft.com/dotnet/sdk:9.0 sh -c '
build() { # name, mod sources
    mkdir -p "/build/$1"; rm -f "/build/$1"/*.cs; cp /repo/tools/marking-bench/*.cs /repo/tools/marking-bench/*.csproj "/build/$1/"
    dotnet build "/build/$1" -c Release -v:q -p:ModSource="$2" -p:ManagedPath=/managed > "/build/$1/build.log" 2>&1 || { grep -E "error" "/build/$1/build.log" | sort -u | head -20; return 1; }
    dotnet "/build/$1/bin/Release/net9.0/MarkingBench.dll" draw /repo/tools/marking-bench "/out/$3" "$FILTER" > "/out/$1.log" 2>&1 || { cat "/out/$1.log"; return 1; }
}
if [ -d /out/base/src ]; then build before /out/base/src/TownRoadLane before.json & before=$!; fi
build after /repo/src/TownRoadLane after.json || exit 1
# Without the earlier drawings the page would say that nothing changed.
if [ -n "${before:-}" ]; then wait "$before" || exit 1; fi
cat /out/after.log
dotnet /build/after/bin/Release/net9.0/MarkingBench.dll page /repo/tools/marking-bench/page.html /out/before.json /out/after.json /out/index.html'
echo "file://$out/index.html"
