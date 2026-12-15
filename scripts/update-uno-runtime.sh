#!/bin/bash
# Fills external/uno with the Uno standard libraries compiled for .NET (UnoCore.dll,
# Uno.Collections.dll, ...). The host compiles against them, because the sources it shares
# with the device use Uno types. uno's own build does not produce them: they come from
# building any app for the dotnet target, which is what this does with a throwaway app.
#
# Run it after updating uno. UNO selects the uno command (default: uno on PATH, then ../uno).
set -e
cd "$(dirname "$0")/.."
ROOT=$PWD

UNO=${UNO:-$(command -v uno || echo "$ROOT/../uno/bin/uno")}
# The build below runs in another directory, so a relative path must be made absolute.
case "$UNO" in
    /* | [A-Za-z]:*) ;;
    */*) UNO="$(cd "$(dirname "$UNO")" && pwd)/$(basename "$UNO")" ;;
esac
WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT

# Every package whose .NET assembly the host references.
cat > "$WORK/Runtime.unoproj" <<'JSON'
{
  "Packages": [
    "UnoCore",
    "Uno.Collections",
    "Uno.Data.Json",
    "Uno.Graphics.Utils",
    "Uno.Net.Http",
    "Uno.Net.Sockets",
    "Uno.Testing",
    "Uno.Threading"
  ],
  "Includes": [ "*.uno:SourceFile" ]
}
JSON
echo "public class App : Uno.Application {}" > "$WORK/App.uno"

UNO_NATIVE_URL=https://www.nuget.org/api/v2/package/uno-asset-importer-macOS/1.0.0
UNO_NATIVE_DIR=$(cd "$(dirname "$UNO")/.." 2>/dev/null && pwd)/lib/Uno.Graphics.Utils/dotnet/Uno.Native
if [ "$(uname -s)" = Linux ] && [ -d "$(dirname "$UNO_NATIVE_DIR")" ] && [ ! -f "$UNO_NATIVE_DIR/Uno.Native.dll" ]; then
    echo "Fetching Uno.Native.dll, which uno only downloads for Windows and macOS"
    curl -fsSL -o "$WORK/uno-native.nupkg" "$UNO_NATIVE_URL"
    mkdir -p "$UNO_NATIVE_DIR"
    unzip -p "$WORK/uno-native.nupkg" Uno.Native.dll > "$UNO_NATIVE_DIR/Uno.Native.dll"
fi

echo "Building the Uno runtime with $UNO"
(cd "$WORK" && "$UNO" build dotnet --no-strip)

BUNDLE=$(find "$WORK/build" -type d -name MonoBundle | head -1)
[ -n "$BUNDLE" ] || BUNDLE=$(dirname "$(find "$WORK/build" -name UnoCore.dll | head -1)")
[ -f "$BUNDLE/UnoCore.dll" ] || { echo "UnoCore.dll was not built" >&2; exit 1; }

rm -rf external/uno
mkdir -p external/uno
cp "$BUNDLE"/Uno*.dll external/uno/

# Say where they came from, since nothing else records it.
{
    echo "Built by scripts/update-uno-runtime.sh on $(date -u +%Y-%m-%dT%H:%M:%SZ)"
    echo "uno: $("$UNO" --version 2>/dev/null | head -1)"
    UNO_DIR=$(cd "$(dirname "$UNO")/.." 2>/dev/null && pwd)
    if git -C "$UNO_DIR" rev-parse HEAD >/dev/null 2>&1; then
        echo "uno commit: $(git -C "$UNO_DIR" rev-parse HEAD) ($(git -C "$UNO_DIR" branch --show-current))"
    fi
} > external/uno/SOURCE.txt

echo "Updated external/uno:"
ls external/uno
