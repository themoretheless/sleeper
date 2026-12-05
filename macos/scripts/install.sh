#!/bin/bash
# Installs Sleeper.app into ~/Applications and puts `sleeper` on PATH.
set -euo pipefail

cd "$(dirname "$0")/.."
APP="dist/Sleeper.app"

if [ ! -d "$APP" ]; then
    echo "Сначала соберите приложение: ./scripts/build-app.sh" >&2
    exit 1
fi

TARGET="$HOME/Applications"
mkdir -p "$TARGET"
rm -rf "$TARGET/Sleeper.app"
cp -R "$APP" "$TARGET/Sleeper.app"
echo "Приложение: $TARGET/Sleeper.app"

CLI="$TARGET/Sleeper.app/Contents/MacOS/sleeper"
LINK=""

for candidate in /usr/local/bin ~/.local/bin; do
    if [ -d "$candidate" ] && [ -w "$candidate" ]; then
        LINK="$candidate/sleeper"
        break
    fi
done

if [ -z "$LINK" ]; then
    mkdir -p "$HOME/.local/bin"
    LINK="$HOME/.local/bin/sleeper"
fi

ln -sf "$CLI" "$LINK"
echo "CLI: $LINK"

case ":$PATH:" in
    *":$(dirname "$LINK"):"*) ;;
    *)
        echo
        echo "Добавьте в ~/.zshrc:"
        echo "  export PATH=\"$(dirname "$LINK"):\$PATH\""
        ;;
esac

echo
echo "Проверка: sleeper doctor"
echo "Запуск приложения: open \"$TARGET/Sleeper.app\""
