#!/bin/bash
# Builds Sleeper.app + the `sleeper` CLI into macos/dist.
# Usage: ./scripts/build-app.sh [debug|release]
set -euo pipefail

cd "$(dirname "$0")/.."
CONFIG="${1:-release}"
DIST="dist"
APP="$DIST/Sleeper.app"

echo "==> swift build ($CONFIG)"
swift build -c "$CONFIG" --product SleeperApp
swift build -c "$CONFIG" --product sleeper

BIN_DIR="$(swift build -c "$CONFIG" --show-bin-path)"

echo "==> assembling $APP"
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp "$BIN_DIR/SleeperApp" "$APP/Contents/MacOS/SleeperApp"
cp "$BIN_DIR/sleeper" "$APP/Contents/MacOS/sleeper"
cp resources/Info.plist "$APP/Contents/Info.plist"
printf "APPL????" > "$APP/Contents/PkgInfo"

echo "==> codesign (ad-hoc)"
codesign --force --sign - --timestamp=none "$APP/Contents/MacOS/SleeperApp" >/dev/null
codesign --force --sign - --timestamp=none "$APP/Contents/MacOS/sleeper" >/dev/null
codesign --force --sign - --timestamp=none "$APP" >/dev/null

echo "==> done"
echo "    app: $APP"
echo "    cli: $APP/Contents/MacOS/sleeper"
echo "    install: ./scripts/install.sh"
