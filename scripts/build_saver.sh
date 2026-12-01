#!/bin/bash
# Compile l'économiseur d'écran BetterMusique.saver (module ScreenSaver, Swift + SwiftUI).
# Usage : scripts/build_saver.sh <dossier de sortie> [arm64|universal]
set -euo pipefail
cd "$(dirname "$0")/.."
OUT="${1:-build}"
ARCHS="${2:-arm64}"
SDK="$(ls -d /Library/Developer/CommandLineTools/SDKs/MacOSX26.*.sdk 2>/dev/null | sort -V | tail -1)"
[ -n "$SDK" ] || SDK="$(xcrun --show-sdk-path)"
SAVER="$OUT/BetterMusique.saver"
TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT
SOURCES=(ScreenSaver/BetterMusiqueSaver.swift Sources/BetterMusique/Shared/*.swift)
TARGETS=(arm64)
[ "$ARCHS" = universal ] && TARGETS=(arm64 x86_64)
BINS=()
for a in "${TARGETS[@]}"; do
  swiftc -sdk "$SDK" -target "$a-apple-macos26.0" -O -swift-version 6 -module-name BetterMusiqueSaver \
    -emit-library -Xlinker -bundle -o "$TMP/BetterMusique-$a" "${SOURCES[@]}" \
    -framework ScreenSaver -framework SwiftUI -framework AppKit 2>&1 | { grep -v "search path .* not found" || true; }
  [ -f "$TMP/BetterMusique-$a" ] || { echo "❌ Échec de compilation de l'économiseur ($a)"; exit 1; }
  BINS+=("$TMP/BetterMusique-$a")
done
rm -rf "$SAVER"
mkdir -p "$SAVER/Contents/MacOS" "$SAVER/Contents/Resources"
lipo -create "${BINS[@]}" -output "$SAVER/Contents/MacOS/BetterMusique"
cp ScreenSaver/Info.plist "$SAVER/Contents/Info.plist"
[ -f Resources/AppIcon.icns ] && cp Resources/AppIcon.icns "$SAVER/Contents/Resources/thumbnail.icns" || true
codesign --force --sign - --timestamp=none "$SAVER" >/dev/null
echo "✅ Économiseur : $SAVER"
