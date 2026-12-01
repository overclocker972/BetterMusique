#!/bin/bash
# Compile BetterMusique en Release, signe localement et installe dans /Applications.
#  - Si Xcode est installé : XcodeGen + xcodebuild.
#  - Sinon : Swift Package Manager (Command Line Tools) + assemblage du bundle .app.
# Options : --no-tests (ne lance pas les tests unitaires), --no-install (compile sans installer).
set -euo pipefail
set -o pipefail   # une erreur de compilation arrête le script, même derrière un « | grep »
cd "$(dirname "$0")/.."
RUN_TESTS=1; INSTALL=1
for arg in "$@"; do
  case "$arg" in
    --no-tests) RUN_TESTS=0 ;;
    --no-install) INSTALL=0 ;;
    *) echo "Option inconnue : $arg"; exit 2 ;;
  esac
done
ROOT="$(pwd)"
APP="$ROOT/build/BetterMusique.app"
mkdir -p build

# Icône : générée une seule fois (supprimer Resources/AppIcon.icns pour la regénérer)
if [ ! -f Resources/AppIcon.icns ]; then
  echo "▸ Génération de l'icône"
  TMP="$(mktemp -d)"
  swift scripts/make_icon.swift "$TMP/icon_1024.png" >/dev/null
  ICONSET="$TMP/AppIcon.iconset"; mkdir -p "$ICONSET"
  ASSET="Resources/Assets.xcassets/AppIcon.appiconset"; mkdir -p "$ASSET"
  for s in 16 32 128 256 512; do
    sips -z $s $s "$TMP/icon_1024.png" --out "$ICONSET/icon_${s}x${s}.png" >/dev/null
    sips -z $((s*2)) $((s*2)) "$TMP/icon_1024.png" --out "$ICONSET/icon_${s}x${s}@2x.png" >/dev/null
    cp "$ICONSET/icon_${s}x${s}.png" "$ICONSET/icon_${s}x${s}@2x.png" "$ASSET/"
  done
  iconutil -c icns "$ICONSET" -o Resources/AppIcon.icns
  rm -rf "$TMP"
fi

if [ "$RUN_TESTS" = 1 ]; then
  echo "▸ Tests unitaires"
  ./scripts/test.sh >/tmp/bettermusique-tests.log 2>&1 || {
    grep -E "✘|error:" /tmp/bettermusique-tests.log | head -20
    echo "❌ Des tests échouent : rien n'a été installé (journal : /tmp/bettermusique-tests.log)."; exit 1; }
  grep -E "Test run with" /tmp/bettermusique-tests.log | tail -1
fi

if xcodebuild -version >/dev/null 2>&1; then
  echo "▸ Xcode détecté : XcodeGen + xcodebuild (Release)"
  xcodegen generate --quiet
  xcodebuild -project BetterMusique.xcodeproj -scheme BetterMusique -configuration Release \
    -derivedDataPath build/DerivedData CODE_SIGN_IDENTITY=- build | tail -3
  rm -rf "$APP"
  cp -R build/DerivedData/Build/Products/Release/BetterMusique.app "$APP"
  codesign --force --sign - --timestamp=none "$APP"
else
  echo "▸ Xcode absent : compilation Release avec Swift Package Manager"
  # Le SDK macOS 27 des Command Line Tools exige le plugin de macros SwiftUI fourni par Xcode ;
  # on compile donc avec le SDK macOS 26.x (API Liquid Glass incluses).
  SDK="$(ls -d /Library/Developer/CommandLineTools/SDKs/MacOSX26.*.sdk 2>/dev/null | sort -V | tail -1)"
  [ -n "$SDK" ] || SDK="$(xcrun --show-sdk-path)"
  export SDKROOT="$SDK"
  BIN="$(swift build -c release --arch arm64 --show-bin-path)/BetterMusique"
  rm -f "$BIN"   # jamais d'installation d'un ancien binaire si la compilation échoue
  if ! swift build -c release --arch arm64 2>&1 | { grep -v "search path .* not found" || true; }; then
    echo "❌ Échec de compilation : rien n'a été installé."; exit 1
  fi
  [ -x "$BIN" ] || { echo "❌ Binaire introuvable après compilation : rien n'a été installé."; exit 1; }
  rm -rf "$APP"
  mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
  cp "$BIN" "$APP/Contents/MacOS/BetterMusique"
  cp Resources/Info.plist "$APP/Contents/Info.plist"
  cp Resources/AppIcon.icns "$APP/Contents/Resources/AppIcon.icns"
  printf 'APPL????' > "$APP/Contents/PkgInfo"
fi

# Économiseur d'écran embarqué (installé depuis Réglages ▸ Écran verrouillé)
echo "▸ Économiseur d'écran"
./scripts/build_saver.sh "$APP/Contents/Resources" "${SAVER_ARCHS:-arm64}" | tail -1
codesign --force --sign - --timestamp=none "$APP"

if [ "$INSTALL" = 0 ]; then echo "✅ Compilé : $APP"; exit 0; fi

echo "▸ Installation dans /Applications"
# Quitte proprement l'ancienne version (elle sauvegarde son état), puis force si besoin.
if pgrep -x BetterMusique >/dev/null; then
  osascript -e 'tell application id "io.github.overclocker972.BetterMusique" to quit' >/dev/null 2>&1 || true
  for _ in 1 2 3 4 5 6 7 8 9 10; do pgrep -x BetterMusique >/dev/null || break; sleep 0.5; done
  pkill -x BetterMusique 2>/dev/null && sleep 1 || true
fi
rm -rf /Applications/BetterMusique.app
ditto "$APP" /Applications/BetterMusique.app
touch /Applications/BetterMusique.app
LSREG=/System/Library/Frameworks/CoreServices.framework/Frameworks/LaunchServices.framework/Support/lsregister
"$LSREG" -f /Applications/BetterMusique.app >/dev/null 2>&1 || true
# Une seule BetterMusique sur le Mac : la copie de compilation est supprimée une fois installée.
"$LSREG" -u "$APP" >/dev/null 2>&1 || true
rm -rf "$APP"
echo "✅ BetterMusique installée : /Applications/BetterMusique.app"
