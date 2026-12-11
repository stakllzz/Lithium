#!/usr/bin/env bash
# Устанавливает Lithium Launcher для текущего пользователя (sudo не нужен):
#   ~/.local/opt/LithiumLauncher   — программа
#   ~/.local/bin/lithium-launcher  — команда запуска (небольшой скрипт: если программу удалили или перенесли,
#                                    он покажет понятную ошибку вместо молчаливого отказа)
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

# Команда запуска — отдельный скрипт, а не ссылка на программу: он лежит вне папки программы и переживает её
# удаление или перенос. Старую ссылку сначала убираем, иначе запись пошла бы «сквозь» неё в сам исполняемый файл.
rm -f "$BIN/lithium-launcher"
{
  printf '#!/usr/bin/env bash\n'
  printf '# Запуск Lithium Launcher. Создан install.sh; при переносе программы запустите install.sh из новой папки.\n'
  printf 'APP=%q\n' "$DEST/LithiumLauncher"
  cat <<'WRAPPER'
if [[ -x "$APP" ]]; then exec "$APP" "$@"; fi

# Программы нет на месте: объясняем, что случилось, и выходим с ошибкой
DATA="${XDG_DATA_HOME:-$HOME/.local/share}"
case "${LC_ALL:-${LC_MESSAGES:-${LANG:-}}}" in
  ru*)
    TITLE="Lithium Launcher не запускается"
    printf -v TEXT '%s\n%s\n\n%s\n\n%s' \
      "Файл программы не найден или недоступен:" "$APP" \
      "Его удалили или переместили. Распакуйте архив лаунчера и запустите install.sh из новой папки: путь обновится сам." \
      "Аккаунты и инстансы не затронуты: $DATA/LithiumLauncher" ;;
  *)
    TITLE="Lithium Launcher cannot start"
    printf -v TEXT '%s\n%s\n\n%s\n\n%s' \
      "The program file is missing or not executable:" "$APP" \
      "It was deleted or moved. Unpack the launcher archive and run install.sh from the new folder to update the path." \
      "Your accounts and instances are untouched: $DATA/LithiumLauncher" ;;
esac
printf '%s\n%s\n' "$TITLE" "$TEXT" >&2

# Из меню приложений терминала нет, поэтому показываем окно тем, что есть в системе
if [[ -n "${DISPLAY:-}${WAYLAND_DISPLAY:-}" ]]; then
  if command -v zenity >/dev/null 2>&1; then
    ZTEXT="$(printf '%s' "$TEXT" | sed 's/&/\&amp;/g; s/</\&lt;/g')"
    zenity --error --title="$TITLE" --text="$ZTEXT" >/dev/null 2>&1 || true
  elif command -v kdialog >/dev/null 2>&1; then
    kdialog --title "$TITLE" --error "$TEXT" >/dev/null 2>&1 || true
  elif command -v notify-send >/dev/null 2>&1; then
    notify-send -u critical -a "Lithium Launcher" "$TITLE" "$TEXT" >/dev/null 2>&1 || true
  elif command -v xmessage >/dev/null 2>&1; then
    xmessage -center "$TITLE"$'\n\n'"$TEXT" >/dev/null 2>&1 || true
  fi
fi
exit 127
WRAPPER
} > "$BIN/lithium-launcher"
chmod 755 "$BIN/lithium-launcher"
install -m 644 "$SRC/lithium-launcher.png" "$ICONS/lithium-launcher.png"
[[ -f "$SRC/LICENSE" ]] && install -m 644 "$SRC/LICENSE" "$DEST/LICENSE"

# В ярлыке нужен полный путь: меню приложений не всегда видит ~/.local/bin. Ведёт он на скрипт запуска,
# а не на программу: если программу удалят, пункт меню останется и покажет ошибку (TryExec нарочно не задан)
while IFS= read -r line; do
  case "$line" in
    Exec=*) printf 'Exec="%s"\n' "$BIN/lithium-launcher" ;;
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
