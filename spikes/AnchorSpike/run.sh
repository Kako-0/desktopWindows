#!/usr/bin/env bash
# Compila o spike com o csc.exe do .NET Framework (Windows) e executa a partir do WSL.
# Uso: ./run.sh [--hold SEGUNDOS] [--shots]  (--shots salva capturas da tela inteira, só para diagnóstico)
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
win_tmp="$(cmd.exe /c 'echo %TEMP%' 2>/dev/null | tr -d '\r')\\depthclock-spike"
out_dir="$(wslpath "$win_tmp")"
mkdir -p "$out_dir"
cp "$here/AnchorSpike.cs" "$here/app.manifest" "$out_dir/"
cd "$out_dir"
/mnt/c/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe -nologo -target:exe -platform:x64 \
  -win32manifest:app.manifest -r:System.Drawing.dll -out:AnchorSpike.exe AnchorSpike.cs
./AnchorSpike.exe "$@"
