#!/usr/bin/env bash
# Устанавливает Lithium Launcher для текущего пользователя (sudo не нужен):
#   ~/.local/opt/LithiumLauncher   — программа
#   ~/.local/bin/lithium-launcher  — команда для терминала
#   ярлык в меню приложений и иконка
# Данные (аккаунты, инстансы, журналы) лежат отдельно в ~/.local/share/LithiumLauncher и не затрагиваются.
set -euo pipefail

SRC="$(cd "$(dirname "$(readlink -f "${BASH_SOURCE[0]}")")" && pwd)"
DATA="${XDG_DATA_HOME:-$HOME/.local/share}"
DEST="$HOME/.local/opt/LithiumLauncher"
BIN="$HOME/.local/bin"
APPS="$DATA/applications"
ICONS="$DATA/icons/hicolor/512x512/apps"

[[ -f "$SRC/LithiumLauncher" ]] || { echo "Не найден файл LithiumLauncher рядом со скриптом." >&2; exit 1; }

mkdir -p "$DEST" "$BIN" "$APPS" "$ICONS"

# Старый файл удаляем перед копированием: работающую программу перезаписать нельзя («Text file busy»)
rm -f "$DEST/LithiumLauncher"
install -m 755 "$SRC/LithiumLauncher" "$DEST/LithiumLauncher"
ln -sf "$DEST/LithiumLauncher" "$BIN/lithium-launcher"
install -m 644 "$SRC/lithium-launcher.png" "$ICONS/lithium-launcher.png"

# В ярлыке нужен полный путь: меню приложений не всегда видит ~/.local/bin
while IFS= read -r line; do
  case "$line" in
    Exec=*) printf 'Exec="%s"\n' "$DEST/LithiumLauncher" ;;
    *) printf '%s\n' "$line" ;;
  esac
done < "$SRC/lithium-launcher.desktop" > "$APPS/lithium-launcher.desktop"
chmod 644 "$APPS/lithium-launcher.desktop"

command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database "$APPS" >/dev/null 2>&1 || true
command -v gtk-update-icon-cache >/dev/null 2>&1 && gtk-update-icon-cache -q -t "$DATA/icons/hicolor" >/dev/null 2>&1 || true

echo "Lithium Launcher установлен: $DEST"
echo "Запуск: найдите «Lithium Launcher» в меню приложений или выполните lithium-launcher"
case ":$PATH:" in
  *":$BIN:"*) ;;
  *) echo "Подсказка: $BIN нет в PATH, поэтому команда lithium-launcher в терминале может не находиться." ;;
esac
echo "Если лаунчер не запускается, не хватает системных библиотек. Для Debian/Ubuntu:"
echo "  sudo apt install libfontconfig1 libx11-6 libice6 libsm6"
