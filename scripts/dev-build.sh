#!/bin/bash
# Compilation rapide (debug ou release) avec le SDK macOS 26.x des Command Line Tools.
set -euo pipefail
cd "$(dirname "$0")/.."
SDK="$(ls -d /Library/Developer/CommandLineTools/SDKs/MacOSX26.*.sdk 2>/dev/null | sort -V | tail -1)"
export SDKROOT="${SDK:-$(xcrun --show-sdk-path)}"
swift build "$@" 2>&1 | grep -v "search path .* not found"
exit "${PIPESTATUS[0]}"
