[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Target,
    [string]$Images,
    [string]$Network
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$envFile = Join-Path $root '.env.seed'
if (-not (Test-Path -LiteralPath $envFile -PathType Leaf)) {
    throw 'Missing .env.seed. See docs/FULL_SHOP_SEED.md.'
}
$run = @('run', '--rm', '--env-file', $envFile, '-e', "OCS_SEED_TARGET=$Target")
if ($Network) { $run += @('--network', $Network) }
if ($Images) {
    $folder = (Resolve-Path -LiteralPath $Images).Path
    $run += @('--mount', "type=bind,source=$folder,target=/app/SeedAssets/Images,readonly")
}

# This image and one-shot container are independent of the running Compose API.
$image = 'ocs-full-seed:review'
docker build --file (Join-Path $root 'src/OCS.Api/Dockerfile') --tag $image $root
if ($LASTEXITCODE -ne 0) { throw 'Docker build failed.' }
docker @run $image --seed-full
if ($LASTEXITCODE -ne 0) { throw 'Full shop seed failed. Check the error above.' }
