#!/usr/bin/env bash
# Удаляет Lithium Launcher, установленный install.sh. Ваши данные не трогает.
set -euo pipefail

DATA="${XDG_DATA_HOME:-$HOME/.local/share}"
rm -rf "$HOME/.local/opt/LithiumLauncher"
rm -f "$HOME/.local/bin/lithium-launcher" \
      "$DATA/applications/lithium-launcher.desktop" \
      "$DATA/icons/hicolor/512x512/apps/lithium-launcher.png"
command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database "$DATA/applications" >/dev/null 2>&1 || true
command -v gtk-update-icon-cache >/dev/null 2>&1 && gtk-update-icon-cache -q -t "$DATA/icons/hicolor" >/dev/null 2>&1 || true

echo "Lithium Launcher удалён."
echo "Аккаунты, инстансы и журналы остались в $DATA/LithiumLauncher"
echo "Чтобы удалить и их:  rm -rf \"$DATA/LithiumLauncher\""
