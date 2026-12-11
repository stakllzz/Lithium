#!/usr/bin/env bash
# Проверка packaging/install.sh и скрипта запуска в изолированной папке (программа и zenity подставные).
# Запуск: bash tests/installer-check.sh
set -u
ROOT="$(cd "$(dirname "$(readlink -f "${BASH_SOURCE[0]}")")/.." && pwd)"
T="$(mktemp -d)"; trap 'rm -rf "$T"' EXIT
export HOME="$T/home" XDG_DATA_HOME="$T/home/.local/share"
mkdir -p "$HOME" "$T/pkg" "$T/fakebin"
fails=0
ok()  { echo "  ok   $1"; }
bad() { echo "  FAIL $1"; fails=$((fails + 1)); }

cp "$ROOT"/packaging/{install.sh,lithium-launcher.desktop} "$T/pkg/"
printf '#!/bin/sh\necho "APP-RUNS args=$*"\n' > "$T/pkg/LithiumLauncher"; chmod +x "$T/pkg/LithiumLauncher"
echo png > "$T/pkg/lithium-launcher.png"
printf '#!/bin/sh\necho "ZENITY: $*" >> %s/zenity.log\n' "$T" > "$T/fakebin/zenity"; chmod +x "$T/fakebin/zenity"
CMD="$HOME/.local/bin/lithium-launcher"; APPDIR="$HOME/.local/opt/LithiumLauncher"

echo "== install.sh: скрипт запуска"
# Старая версия установщика делала симлинку на программу: она не должна «пробить» запись в сам файл
mkdir -p "$APPDIR" "$HOME/.local/bin"
cp "$T/pkg/LithiumLauncher" "$APPDIR/LithiumLauncher"
ln -s "$APPDIR/LithiumLauncher" "$CMD"
bash "$T/pkg/install.sh" >/dev/null 2>&1
[[ -f $CMD && ! -L $CMD ]] && ok "старая симлинка заменена обычным скриптом" || bad "симлинка осталась"
grep -q "APP-RUNS" "$APPDIR/LithiumLauncher" && ok "программа при миграции не перезаписана" || bad "программа повреждена"
[[ "$("$CMD" --foo 2>&1)" == "APP-RUNS args=--foo" ]] && ok "программа на месте: запускается, аргументы переданы" || bad "обычный запуск"
DESK="$XDG_DATA_HOME/applications/lithium-launcher.desktop"
grep -qxF "Exec=\"$CMD\"" "$DESK" && ok "ярлык меню ведёт на скрипт запуска" || bad "Exec в ярлыке"
grep -q TryExec "$DESK" && bad "TryExec спрячет пункт меню при удалении программы" || ok "в ярлыке нет TryExec"

echo "== программа удалена"
rm "$APPDIR/LithiumLauncher"
DISPLAY=:0 LANG=ru_RU.UTF-8 PATH="$T/fakebin:$PATH" "$CMD" >"$T/o" 2>"$T/e"; code=$?
[[ $code -eq 127 ]] && ok "код выхода 127" || bad "код выхода $code"
grep -q "не найден" "$T/e" && grep -q "$APPDIR/LithiumLauncher" "$T/e" && ok "сообщение по-русски, с путём" || bad "текст ошибки: $(cat "$T/e")"
grep -q "ZENITY: --error" "$T/zenity.log" && ok "показано окно ошибки" || bad "окно не показано"
[[ ! -s $T/o ]] && ok "программа не запускалась" || bad "stdout не пуст"

echo "== без экрана, английская локаль"
: > "$T/zenity.log"
env -u DISPLAY -u WAYLAND_DISPLAY LANG=en_US.UTF-8 PATH="$T/fakebin:$PATH" "$CMD" 2>"$T/e2"; code=$?
grep -q "cannot start" "$T/e2" && [[ $code -eq 127 && ! -s $T/zenity.log ]] && ok "текст в stderr, окна нет" || bad "en: код $code"

echo "== перенос и переустановка"
mv "$APPDIR" "$T/moved" 2>/dev/null || true
"$CMD" >/dev/null 2>&1; [[ $? -eq 127 ]] && ok "после переноса папки: ошибка, а не молчание" || bad "перенос"
bash "$T/pkg/install.sh" >/dev/null 2>&1
"$CMD" >/dev/null 2>&1 && ok "повторный install.sh восстанавливает запуск" || bad "переустановка"

echo "== путь с пробелом и апострофом"
H2="$T/home dir's"; mkdir -p "$H2"
HOME="$H2" XDG_DATA_HOME="$H2/.local/share" bash "$T/pkg/install.sh" >/dev/null 2>&1
[[ "$("$H2/.local/bin/lithium-launcher" x 2>&1)" == "APP-RUNS args=x" ]] && ok "кавычки в пути обработаны" || bad "путь с пробелом"

echo "== uninstall.sh"
bash "$ROOT/packaging/uninstall.sh" >/dev/null 2>&1
[[ ! -e $CMD ]] && ok "скрипт запуска удалён" || bad "uninstall не убрал скрипт"

echo; echo "Итог: сбоев $fails"
exit $(( fails > 0 ))
