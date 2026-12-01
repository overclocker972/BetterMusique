#!/bin/bash
# Fabrique build/BetterMusique-<version>.dmg (binaire universel arm64 + x86_64, signature ad hoc)
# avec la fenêtre classique « glisser BetterMusique dans Applications ».
#
#   ./scripts/make-dmg.sh            # version lue dans Resources/Info.plist
#   ./scripts/make-dmg.sh 1.1.0      # force la version (CFBundleShortVersionString) du .app
#
# Prérequis : macOS 26+, SDK macOS 26 (Command Line Tools ou Xcode 26).
# Rien n'est installé sur le système (uniquement des outils fournis avec macOS : hdiutil, osascript…).
set -euo pipefail
cd "$(dirname "$0")/.."
ROOT="$(pwd)"
PLIST=Resources/Info.plist
VERSION="${1:-$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' "$PLIST")}"
APP="$ROOT/build/BetterMusique.app"
DMG="$ROOT/build/BetterMusique-$VERSION.dmg"
TMP="$(mktemp -d -t bettermusique-dmg)"
trap 'rm -rf "$TMP"' EXIT
mkdir -p build

# SDK : Command Line Tools 26.x en priorité (le SDK 27 des CLT a besoin des macros fournies par Xcode).
SDK="$(ls -d /Library/Developer/CommandLineTools/SDKs/MacOSX26.*.sdk 2>/dev/null | sort -V | tail -1 || true)"
export SDKROOT="${SDK:-$(xcrun --show-sdk-path)}"
echo "▸ SDK : $SDKROOT"

echo "▸ Compilation Release universelle (arm64 + x86_64)"
swift build -c release --arch arm64 --arch x86_64 2>&1 | { grep -v "search path .* not found" || true; }
BIN="$(swift build -c release --arch arm64 --arch x86_64 --show-bin-path)/BetterMusique"
[ -x "$BIN" ] || { echo "❌ Binaire introuvable : $BIN"; exit 1; }
lipo -info "$BIN"

echo "▸ Assemblage du bundle"
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp "$BIN" "$APP/Contents/MacOS/BetterMusique"
cp "$PLIST" "$APP/Contents/Info.plist"
/usr/libexec/PlistBuddy -c "Set :CFBundleShortVersionString $VERSION" "$APP/Contents/Info.plist"
cp Resources/AppIcon.icns "$APP/Contents/Resources/AppIcon.icns"
printf 'APPL????' > "$APP/Contents/PkgInfo"

echo "▸ Économiseur d'écran (universel)"
./scripts/build_saver.sh "$APP/Contents/Resources" universal | tail -1

echo "▸ Signature ad hoc"
codesign --force --deep -s - "$APP"
codesign --verify --deep --strict "$APP"

echo "▸ Création du .dmg"
# Fond de fenêtre (1x + 2x combinés en TIFF pour les écrans Retina)
swift scripts/dmg-background.swift "$TMP/bg.png" 1 2>&1 | { grep -v "search path .* not found" || true; }
swift scripts/dmg-background.swift "$TMP/bg@2x.png" 2 2>&1 | { grep -v "search path .* not found" || true; }
tiffutil -cathidpicheck "$TMP/bg.png" "$TMP/bg@2x.png" -out "$TMP/background.tiff" >/dev/null 2>&1

STAGE="$TMP/stage"; mkdir -p "$STAGE/.background"
ditto "$APP" "$STAGE/BetterMusique.app"
ln -s /Applications "$STAGE/Applications"
cp "$TMP/background.tiff" "$STAGE/.background/background.tiff"
VOL="BetterMusique $VERSION"
hdiutil create -quiet -srcfolder "$STAGE" -volname "$VOL" -fs HFS+ -format UDRW -ov "$TMP/rw.dmg"
[ -d "/Volumes/$VOL" ] && { echo "❌ Un volume « $VOL » est déjà monté : éjectez-le d'abord."; exit 1; }
MNT="$(hdiutil attach -readwrite -noverify -noautoopen "$TMP/rw.dmg" 2>/dev/null | grep -o '/Volumes/.*$' | head -1)"
[ -n "$MNT" ] || { echo "❌ Montage impossible"; exit 1; }
detach() { [ -d "$MNT" ] || return 0; hdiutil detach -quiet "$MNT" 2>/dev/null || hdiutil detach -quiet -force "$MNT" 2>/dev/null || true; }
trap 'detach; rm -rf "$TMP"' EXIT
# Icône du volume
cp Resources/AppIcon.icns "$MNT/.VolumeIcon.icns" && SetFile -a C "$MNT" 2>/dev/null || true
# Mise en page Finder (positions, fond). Sans accès à Finder, le .dmg reste valide mais sans mise en page.
if ! osascript <<OSA
tell application "Finder"
  set d to disk "$VOL"
  open d
  set w to container window of d
  set current view of w to icon view
  set toolbar visible of w to false
  set statusbar visible of w to false
  set pathbar visible of w to false
  set bounds of w to {200, 120, 840, 520}
  set o to icon view options of w
  set arrangement of o to not arranged
  set icon size of o to 128
  set text size of o to 13
  set background picture of o to file ".background:background.tiff" of d
  set position of item "BetterMusique.app" of d to {160, 190}
  set position of item "Applications" of d to {480, 190}
  update d without registering applications
  delay 1
  close w
end tell
OSA
then echo "⚠️  Mise en page Finder impossible (autorisation Automatisation ?) : .dmg sans fond personnalisé."; fi
sync
detach
rm -f "$DMG"
hdiutil convert -quiet "$TMP/rw.dmg" -format UDZO -imagekey zlib-level=9 -o "$DMG"
hdiutil verify -quiet "$DMG"

echo "▸ SHA-256"
( cd build && shasum -a 256 "$(basename "$DMG")" | tee "$(basename "$DMG").sha256" )
echo "✅ $DMG"
