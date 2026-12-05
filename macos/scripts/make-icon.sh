#!/bin/bash
# Builds resources/AppIcon.icns from a square PNG (1024x1024 is ideal).
# Usage: ./scripts/make-icon.sh ~/Downloads/icon.png
set -euo pipefail

cd "$(dirname "$0")/.."
SRC="${1:?использование: ./scripts/make-icon.sh путь/к/иконке.png}"
[ -f "$SRC" ] || { echo "файл не найден: $SRC" >&2; exit 1; }

WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT
BASE="$WORK/base.png"
ICONSET="$WORK/AppIcon.iconset"

sips -s format png -z 1024 1024 "$SRC" --out "$BASE" >/dev/null
mkdir -p "$ICONSET"
for size in 16 32 128 256 512; do
    sips -z "$size" "$size" "$BASE" --out "$ICONSET/icon_${size}x${size}.png" >/dev/null
    double=$((size * 2))
    sips -z "$double" "$double" "$BASE" --out "$ICONSET/icon_${size}x${size}@2x.png" >/dev/null
done
iconutil -c icns "$ICONSET" -o resources/AppIcon.icns
echo "готово: resources/AppIcon.icns"
echo "дальше: ./scripts/build-app.sh release && ./scripts/install.sh"
