#!/usr/bin/env bash
# Lithium Launcher — сборка под Linux (self-contained, один файл) и упаковка в tar.gz.
#
#   ./build.sh                  linux-x64
#   ./build.sh linux-arm64      ARM64 (собирать можно и на x64)
#   ./build.sh --help
#
# Результат: dist/LithiumLauncher-<rid>.tar.gz (+ .sha256). Внутри — программа, install.sh, uninstall.sh,
# ярлык и иконка. Для сборки нужен .NET 8 SDK (на Linux можно и в ~/dotnet).
set -Eeuo pipefail
cd "$(dirname "$(readlink -f "${BASH_SOURCE[0]}")")"

# ---------- цвета (только в терминале) ----------
if [[ -t 1 ]]; then
  C_RST=$'\e[0m'; C_DIM=$'\e[90m'; C_CYN=$'\e[96m'; C_GRN=$'\e[92m'; C_YLW=$'\e[93m'; C_RED=$'\e[91m'; C_BLD=$'\e[1m'
else
  C_RST=''; C_DIM=''; C_CYN=''; C_GRN=''; C_YLW=''; C_RED=''; C_BLD=''
fi

usage() {
  sed -n '2,10p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//'
}

RID="linux-x64"
case "${1:-}" in
  "" ) ;;
  -h|--help) usage; exit 0 ;;
  linux-x64|linux-arm64) RID="$1" ;;
  *) echo "${C_RED}Неизвестный аргумент: $1${C_RST}"; echo; usage; exit 2 ;;
esac

fail() {
  echo
  echo "${C_RED}  +--------------------------------------------------+${C_RST}"
  echo "${C_RED}  |   BUILD FAILED${C_RST}"
  echo "${C_RED}  +--------------------------------------------------+${C_RST}"
  echo
  echo "  See the error above. If it is a bug, please open an issue: https://github.com/stakllzz/Lithium/issues"
  exit 1
}
trap fail ERR

echo
echo "${C_CYN}  +--------------------------------------------------+${C_RST}"
echo "${C_CYN}  |${C_RST}   ${C_BLD}LITHIUM LAUNCHER${C_RST}  ${C_DIM}-${C_RST}  Linux build ${C_DIM}($RID)${C_RST}"
echo "${C_CYN}  +--------------------------------------------------+${C_RST}"
echo

# ---------- 1. SDK ----------
echo " ${C_CYN}[1/4]${C_RST} Checking .NET SDK..."
if [[ -x "$HOME/dotnet/dotnet" ]]; then
  export DOTNET_ROOT="$HOME/dotnet"
  export PATH="$HOME/dotnet:$PATH"
  echo "       ${C_DIM}using user-local SDK: $HOME/dotnet${C_RST}"
fi
if ! command -v dotnet >/dev/null 2>&1; then
  trap - ERR
  echo "       ${C_RED}FAILED${C_RST}  .NET 8 SDK was not found."
  echo
  echo "  Install it with one of:"
  echo "    ${C_YLW}sudo apt install dotnet-sdk-8.0${C_RST}      ${C_DIM}# Debian / Ubuntu${C_RST}"
  echo "    ${C_YLW}sudo dnf install dotnet-sdk-8.0${C_RST}      ${C_DIM}# Fedora${C_RST}"
  echo "    ${C_YLW}sudo pacman -S dotnet-sdk-8.0${C_RST}        ${C_DIM}# Arch${C_RST}"
  echo "    ${C_YLW}curl -sSL https://dot.net/v1/dotnet-install.sh | bash -s -- --channel 8.0 --install-dir ~/dotnet${C_RST}"
  echo
  exit 1
fi
SDKVER="$(dotnet --version)"
if (( ${SDKVER%%.*} < 8 )); then
  trap - ERR
  echo "       ${C_RED}FAILED${C_RST}  .NET SDK $SDKVER is too old, version 8 or newer is required."
  exit 1
fi
echo "       ${C_GRN}OK${C_RST}  .NET SDK $SDKVER"
echo

# ---------- 2. publish ----------
OUT="dist/$RID/LithiumLauncher"
echo " ${C_CYN}[2/4]${C_RST} Compiling and publishing ${C_DIM}(self-contained, single file)${C_RST}..."
echo "       ${C_DIM}this can take a minute on the first run${C_RST}"
echo
rm -rf "dist/$RID"
dotnet publish src/Lithium.Launcher -c Release -r "$RID" --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:DebugType=none -p:DebugSymbols=false \
  -o "$OUT" --nologo -v q
[[ -f "$OUT/LithiumLauncher" ]] || { echo "${C_RED}Не найден результат публикации: $OUT/LithiumLauncher${C_RST}"; false; }
echo "       ${C_GRN}OK${C_RST}  published to $OUT"
echo

# ---------- 3. packaging ----------
echo " ${C_CYN}[3/4]${C_RST} Adding installer, desktop entry and icon..."
cp packaging/install.sh packaging/uninstall.sh packaging/lithium-launcher.desktop "$OUT/"
cp src/Lithium.Launcher/Assets/lithium.png "$OUT/lithium-launcher.png"
if [[ -f LICENSE ]]; then cp LICENSE "$OUT/LICENSE"
else echo "       ${C_YLW}WARNING${C_RST}  LICENSE not found, the archive will be built without it"; fi
chmod +x "$OUT/LithiumLauncher" "$OUT/install.sh" "$OUT/uninstall.sh"
echo "       ${C_GRN}OK${C_RST}"
echo

# ---------- 4. archive ----------
echo " ${C_CYN}[4/4]${C_RST} Packing tar.gz..."
ARCHIVE="dist/LithiumLauncher-$RID.tar.gz"
tar -C "dist/$RID" -czf "$ARCHIVE" LithiumLauncher
if command -v sha256sum >/dev/null 2>&1; then
  (cd dist && sha256sum "LithiumLauncher-$RID.tar.gz" > "LithiumLauncher-$RID.tar.gz.sha256")
elif command -v shasum >/dev/null 2>&1; then
  (cd dist && shasum -a 256 "LithiumLauncher-$RID.tar.gz" > "LithiumLauncher-$RID.tar.gz.sha256")
fi
SIZE="$(du -h "$ARCHIVE" | cut -f1)"
echo "       ${C_GRN}OK${C_RST}  archive created ${C_DIM}($SIZE)${C_RST}"
echo

ELAPSED="$((SECONDS / 60))m $((SECONDS % 60))s"
(( SECONDS < 60 )) && ELAPSED="${SECONDS}s"
echo "${C_GRN}  +--------------------------------------------------+${C_RST}"
echo "${C_GRN}  |   BUILD SUCCEEDED${C_RST}  ${C_DIM}($ELAPSED)${C_RST}"
echo "${C_GRN}  +--------------------------------------------------+${C_RST}"
echo
echo "  ${C_BLD}Run:${C_RST}      $OUT/LithiumLauncher"
echo "  ${C_BLD}Archive:${C_RST}  $ARCHIVE"
echo "  ${C_BLD}Install:${C_RST}  tar xzf $ARCHIVE && cd LithiumLauncher && ./install.sh"
echo
