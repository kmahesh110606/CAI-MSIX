param([Parameter(Mandatory = $true)][string]$Container)

$ErrorActionPreference = 'Stop'
$store = $env:CAI_MODEL_DIR
if (!$store) { $store = $env:OLLAMA_MODELS }
if (!$store) { $store = Join-Path $env:USERPROFILE '.ollama\models' }
$store = (New-Item -ItemType Directory -Force -Path $store).FullName
$stage = Join-Path $store ('.cai-import-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage | Out-Null
try {
    docker cp "${Container}:/root/.ollama/models/." $stage
    if ($LASTEXITCODE -ne 0) { throw 'Could not copy the Docker model library. Verify the models container in Docker Desktop.' }
    foreach ($kind in @('blobs', 'manifests')) {
        $source = Join-Path $stage $kind
        if (!(Test-Path -LiteralPath $source -PathType Container)) { continue }
        Get-ChildItem -LiteralPath $source -File -Recurse | Where-Object { $_.Name -notmatch '-partial(?:-|$)' } | ForEach-Object {
            $target = Join-Path (Join-Path $store $kind) $_.FullName.Substring($source.Length + 1)
            if (!(Test-Path -LiteralPath $target)) {
                New-Item -ItemType Directory -Force -Path (Split-Path $target -Parent) | Out-Null
                Move-Item -LiteralPath $_.FullName -Destination $target
            }
        }
    }
    Write-Host "Docker models copied to $store. They will appear in CAI's model picker."
} finally {
    $resolved = [IO.Path]::GetFullPath($stage)
    if ([IO.Path]::GetDirectoryName($resolved) -eq $store -and (Split-Path $resolved -Leaf) -match '^\.cai-import-[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
