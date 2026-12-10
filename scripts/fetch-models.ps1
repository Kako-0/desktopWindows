<#
.SYNOPSIS
    Baixa os modelos ONNX para desenvolvimento em <raiz>\models (fora do git).

.DESCRIPTION
    O app nunca baixa nada em tempo de execução (NF-20): os .onnx são copiados para models\ no build/publish.
    Os dois candidatos a modelo de recorte de sujeito são baixados; o escolhido em -Subject é copiado
    como subject_segmentation.onnx, que é o arquivo que o app usa. Trocar o modelo muda a versão do
    pipeline (tamanho do arquivo) e invalida o cache de máscaras.

.PARAMETER Subject
    Candidato copiado como subject_segmentation.onnx: rmbg (RMBG-1.4, padrão; decidido na calibração da Fase 2) ou birefnet (BiRefNet-lite).

.PARAMETER Force
    Baixa de novo mesmo se o arquivo já existir.
#>
[CmdletBinding()]
param(
    [ValidateSet('birefnet', 'rmbg')]
    [string] $Subject = 'rmbg',
    [switch] $Force
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'   # Invoke-WebRequest fica muito lento com a barra de progresso

$models = @(
    @{ File = 'depth_anything_v2_small.onnx'; Url = 'https://huggingface.co/onnx-community/depth-anything-v2-small/resolve/main/onnx/model.onnx' }
    # Candidatos a subject_segmentation.onnx (decisão na Fase 2):
    @{ File = 'candidate_rmbg_1.4.onnx';      Url = 'https://huggingface.co/briaai/RMBG-1.4/resolve/main/onnx/model.onnx' }
    @{ File = 'candidate_birefnet_lite.onnx'; Url = 'https://huggingface.co/onnx-community/BiRefNet_lite-ONNX/resolve/main/onnx/model.onnx' }
)

$dest = Join-Path (Split-Path $PSScriptRoot -Parent) 'models'
New-Item -ItemType Directory -Force -Path $dest | Out-Null

foreach ($m in $models) {
    $target = Join-Path $dest $m.File
    if ((Test-Path $target) -and -not $Force) {
        Write-Host "ok      $($m.File) (já existe)"
        continue
    }

    Write-Host "baixando $($m.File) ..."
    $tmp = "$target.part"
    Invoke-WebRequest -Uri $m.Url -OutFile $tmp -UseBasicParsing
    Move-Item -Force $tmp $target
    $mb = [math]::Round((Get-Item $target).Length / 1MB, 1)
    $sha = (Get-FileHash -Algorithm SHA256 $target).Hash.ToLowerInvariant()
    Write-Host "ok      $($m.File) ($mb MB, sha256 $sha)"
}

$chosen = if ($Subject -eq 'rmbg') { 'candidate_rmbg_1.4.onnx' } else { 'candidate_birefnet_lite.onnx' }
Copy-Item -Force (Join-Path $dest $chosen) (Join-Path $dest 'subject_segmentation.onnx')
Write-Host "ok      subject_segmentation.onnx <- $chosen"
