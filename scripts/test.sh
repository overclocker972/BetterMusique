#!/bin/bash
# Lance les tests unitaires (Swift Testing) avec des données isolées dans un dossier temporaire.
set -euo pipefail
cd "$(dirname "$0")/.."
SDK="$(ls -d /Library/Developer/CommandLineTools/SDKs/MacOSX26.*.sdk 2>/dev/null | sort -V | tail -1)"
export SDKROOT="${SDK:-$(xcrun --show-sdk-path)}"
BM_SUPPORT_DIR="$(mktemp -d -t bettermusique-tests)"
export BM_SUPPORT_DIR
export BM_MUTE=1   # jamais de son pendant les tests
trap 'rm -rf "$BM_SUPPORT_DIR"' EXIT
PLUGINS=/Library/Developer/CommandLineTools/usr/lib/swift/host/plugins/testing
EXTRA=()
[ -d "$PLUGINS" ] && EXTRA=(-Xswiftc -plugin-path -Xswiftc "$PLUGINS")
swift test "${EXTRA[@]}" "$@" 2>&1 | grep -v "search path .* not found"
exit "${PIPESTATUS[0]}"
