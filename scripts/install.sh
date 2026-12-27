#!/bin/bash
# Build + install GGCopy to /Applications reliably.
# `cp -R` over a running app bundle can silently leave the old binary in place,
# so we always move the old bundle aside first, then copy a fresh one.
set -euo pipefail
cd "$(dirname "$0")/.."
bash scripts/build-app.sh --release
pkill -f "GGCopy.app/Contents/MacOS/GGCopy" 2>/dev/null || true
sleep 1
if [ -d /Applications/GGCopy.app ]; then
  mkdir -p build/old
  mv /Applications/GGCopy.app "build/old/GGCopy-$(date +%Y%m%d%H%M%S).app"
fi
cp -R build/GGCopy.app /Applications/GGCopy.app
# Verify the installed binary is byte-identical to what we just built.
if ! cmp -s build/GGCopy.app/Contents/MacOS/GGCopy /Applications/GGCopy.app/Contents/MacOS/GGCopy; then
  echo "ERROR: installed binary differs from build" >&2; exit 1
fi
echo "Installed /Applications/GGCopy.app"
