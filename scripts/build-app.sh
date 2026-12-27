#!/bin/bash
# Build GGCopy.app (unsigned, for local use). Usage: bash scripts/build-app.sh [--release]
set -euo pipefail
cd "$(dirname "$0")/.."
CONFIG="${1:-}"
NAME="GGCopy"
BUNDLE_ID="cn.yoususu.ggcopy"
VERSION="0.1.0"
BUILD="1"

if [ "$CONFIG" = "--release" ]; then
  swift build -c release --package-path . >/dev/null
  BIN=".build/release/GGCopy"
  APP="build/GGCopy.app"
else
  swift build --package-path . >/dev/null
  BIN=".build/debug/GGCopy"
  APP="build/GGCopy-debug.app"
fi
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"

cp "$BIN" "$APP/Contents/MacOS/$NAME"
chmod +x "$APP/Contents/MacOS/$NAME"

cat > "$APP/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>$NAME</string>
  <key>CFBundleDisplayName</key><string>$NAME</string>
  <key>CFBundleIdentifier</key><string>$BUNDLE_ID</string>
  <key>CFBundleVersion</key><string>$BUILD</string>
  <key>CFBundleShortVersionString</key><string>$VERSION</string>
  <key>CFBundleExecutable</key><string>$NAME</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleIconFile</key><string>AppIcon</string>
  <key>LSMinimumSystemVersion</key><string>13.0</string>
  <key>LSUIElement</key><true/>
  <key>LSApplicationCategoryType</key><string>public.app-category.productivity</string>
  <key>NSHumanReadableCopyright</key><string>© 2026 GGCopy</string>
  <key>NSScreenCaptureUsageDescription</key><string>GGCopy 需要屏幕录制权限来截取屏幕区域。</string>
  <key>NSAppleEventsUsageDescription</key><string>GGCopy 使用系统事件监听全局快捷键。</string>
</dict>
</plist>
PLIST

# Icon: generate from a vector template if not present
if [ ! -f "$APP/Contents/Resources/AppIcon.icns" ]; then
  if [ -f Resources/AppIcon.icns ]; then
    cp Resources/AppIcon.icns "$APP/Contents/Resources/AppIcon.icns"
  else
    echo "(no icon yet — using default)"
  fi
fi

# Stable ad-hoc signature with an explicit designated requirement.
# TCC (Screen Recording / Accessibility) matches the *designated requirement*; by default an ad-hoc
# signature uses `cdhash H"..."` which changes on every rebuild and silently invalidates the grant.
# Pinning the requirement to the identifier alone keeps permissions stable across rebuilds.
codesign --force --deep --sign - --identifier "$BUNDLE_ID" \
  -r="designated => identifier \"$BUNDLE_ID\"" "$APP" >/dev/null 2>&1 \
  && echo "Signed (ad-hoc, identifier-pinned $BUNDLE_ID)"

echo "Built $APP"
