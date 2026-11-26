<#
.SYNOPSIS
    Download the local embedding model (all-MiniLM-L6-v2, ONNX) used by semantic search.

.DESCRIPTION
    Fetches the ONNX weights + BERT vocabulary into ml-models\all-MiniLM-L6-v2\ (git-ignored).
    Run this once on a machine that can reach huggingface.co (the build machine, or a dev box).
    build-package.ps1 bundles the resulting folder into the deployment zip, so the offline
    production server never needs internet — the model travels inside the package.

.PARAMETER ModelDir
    Target folder. Default: <repo>\ml-models\all-MiniLM-L6-v2.
#>
[CmdletBinding()]
param([string]$ModelDir)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
if (-not $ModelDir) { $ModelDir = Join-Path $repoRoot 'ml-models\all-MiniLM-L6-v2' }
New-Item -ItemType Directory -Path $ModelDir -Force | Out-Null

$base  = 'https://huggingface.co/Xenova/all-MiniLM-L6-v2/resolve/main'
# source path on HF -> local file name
$files = [ordered]@{
    'onnx/model.onnx' = 'model.onnx'
    'vocab.txt'       = 'vocab.txt'
}

foreach ($src in $files.Keys) {
    $dest = Join-Path $ModelDir $files[$src]
    if (Test-Path $dest) { Write-Host "exists: $($files[$src])" -ForegroundColor Yellow; continue }
    Write-Host "downloading $src ..." -ForegroundColor Cyan
    Invoke-WebRequest -Uri "$base/$src" -OutFile $dest -UseBasicParsing
    $mb = [math]::Round((Get-Item $dest).Length / 1MB, 1)
    Write-Host "  -> $($files[$src]) ($mb MB)" -ForegroundColor Green
}

Write-Host "Embedding model ready at $ModelDir" -ForegroundColor Green
