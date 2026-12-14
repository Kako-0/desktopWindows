#!/usr/bin/env bash
# NF-40: publica o DepthClockWin como pasta portátil (self-contained x64, sem instalador) em dist/DepthClockWin.
# A pasta leva o exe, o runtime do .NET e o Windows App SDK (NF-42) e os modelos em models\ (NF-20).
# Uso: scripts/publish.sh [pasta de saída]
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
export PATH="$HOME/.dotnet:$PATH"
out="${1:-$root/dist/DepthClockWin}"

for model in depth_anything_v2_small.onnx subject_segmentation.onnx; do
  if [[ ! -f "$root/models/$model" ]]; then
    echo "falta models/$model: rode scripts/fetch-models.ps1 no Windows antes de publicar" >&2
    exit 1
  fi
done

rm -rf "$out"
dotnet publish "$root/src/DepthClockWin/DepthClockWin.csproj" -c Release -nologo -v q -o "$out"

# Conferência do que a spec 06 pede da pasta publicada.
missing=0
for f in DepthClockWin.exe coreclr.dll hostfxr.dll Microsoft.WindowsAppRuntime.dll Microsoft.WinUI.dll resources.pri \
         onnxruntime.dll models/depth_anything_v2_small.onnx models/subject_segmentation.onnx; do
  if [[ ! -f "$out/$f" ]]; then
    echo "faltando na publicação: $f" >&2
    missing=1
  fi
done
if ! grep -aq 'asInvoker' "$out/DepthClockWin.exe"; then
  echo "o manifesto do exe não declara asInvoker (NF-41)" >&2
  missing=1
fi
if [[ $missing -ne 0 ]]; then
  exit 1
fi

echo "publicado em $out ($(du -sh "$out" | cut -f1), modelos $(du -sh "$out/models" | cut -f1))"
