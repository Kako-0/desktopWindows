#!/usr/bin/env bash
# Roda os testes de integração da Fase 1 no Windows real, a partir do WSL.
# Compila app e testes, copia para %TEMP%\depthclock-it (fora do sistema de arquivos do WSL) e executa.
# ATENÇÃO: pressiona Win+D (minimiza e restaura as janelas). Feche o DepthClockWin antes.
# Uso: scripts/run-integration.sh [--explorer]   (--explorer também mata e reinicia o explorer.exe)
# DEPTHCLOCK_SHOTS=1 salva capturas da área do relógio (diagnóstico) na pasta dos testes.
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
export PATH="$HOME/.dotnet:$PATH"

dotnet build "$root/DepthClockWin.sln" -c Debug -nologo -v q

win_tmp="$(cmd.exe /c 'echo %TEMP%' 2>/dev/null | tr -d '\r')\\depthclock-it"
out="$(wslpath "$win_tmp")"
rm -rf "$out" && mkdir -p "$out/app" "$out/tests"
cp -r "$root/src/DepthClockWin/bin/x64/Debug/net10.0-windows10.0.22621.0/win-x64/." "$out/app/"
cp -r "$root/tests/DepthClockWin.IntegrationTests/bin/x64/Debug/net10.0-windows/win-x64/." "$out/tests/"

export DEPTHCLOCK_INTEGRATION=1
export DEPTHCLOCK_EXE="$win_tmp\\app\\DepthClockWin.exe"
export DEPTHCLOCK_INTEGRATION_EXPLORER=0
if [[ "${1:-}" == "--explorer" ]]; then export DEPTHCLOCK_INTEGRATION_EXPLORER=1; fi
export DEPTHCLOCK_SHOTS="${DEPTHCLOCK_SHOTS:-0}"
export WSLENV="DEPTHCLOCK_INTEGRATION:DEPTHCLOCK_EXE:DEPTHCLOCK_INTEGRATION_EXPLORER:DEPTHCLOCK_SHOTS${WSLENV:+:$WSLENV}"

cd "$out/tests"
./DepthClockWin.IntegrationTests.exe
