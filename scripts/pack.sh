#!/bin/bash
# Builds what the npm package ships (run by 'npm pack' and 'npm publish'):
#   bin/            fuse-preview, Release, framework-dependent (started by lib/run.js)
#   bin/.unoconfig  points uno at packages/
#   packages/build  Release builds of the device packages, with their sources copied in
#
# Needs a built uno and fuselibs, found the usual way: the .unoconfig files around this
# directory, or node_modules. UNO selects the uno command (default: uno on PATH, then ../uno).
set -e
cd "$(dirname "$0")/.."
ROOT=$PWD

UNO=${UNO:-$(command -v uno || echo "$ROOT/../uno/bin/uno")}

echo "Building fuse-preview"
find bin -mindepth 1 ! -name fuse-preview.js -exec rm -rf {} + 2>/dev/null || :
dotnet publish src/FusePreview.Cli -c Release -o bin -p:UseAppHost=false -nologo -v q
rm -f bin/*.pdb
cp scripts/unoconfig bin/.unoconfig

echo "Building the device packages with $UNO"
"$UNO" doctor packages --configuration=Release
