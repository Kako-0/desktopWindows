#!/usr/bin/env bash
# Recompila e executa o DepthClockWin no Windows real, a partir do WSL.
# Fecha a instância aberta, compila em Debug, copia para %TEMP%\depthclock-app (fora do sistema de
# arquivos do WSL) e inicia o exe em background. Argumentos extras vão para o app (ex.: --edit, --probe).
# Uso: scripts/run-app.sh [argumentos do app]
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
export PATH="$HOME/.dotnet:$PATH"

taskkill.exe /IM DepthClockWin.exe /F >/dev/null 2>&1 || true

dotnet build "$root/DepthClockWin.sln" -c Debug -nologo -v q

win_tmp="$(cmd.exe /c 'echo %TEMP%' 2>/dev/null | tr -d '\r')\\depthclock-app"
out="$(wslpath "$win_tmp")"
rm -rf "$out" && mkdir -p "$out"
cp -r "$root/src/DepthClockWin/bin/x64/Debug/net10.0-windows10.0.22621.0/win-x64/." "$out/"

cd "$out"
nohup ./DepthClockWin.exe "$@" >/dev/null 2>&1 &
echo "DepthClockWin iniciado de $win_tmp"
echo "logs: %LOCALAPPDATA%\\DepthClockWin\\logs"
