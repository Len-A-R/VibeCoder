$ErrorActionPreference = 'Stop'
$folder = Join-Path $env:LOCALAPPDATA 'VibeCoder\Tools\Kimi\2.10.0'
$node = Get-Command node.exe -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -First 1
if (-not $node -or [version]((& $node -v).TrimStart('v')) -lt [version]'24.15.0') { $node = "$HOME\.cache\codex-runtimes\codex-primary-runtime\dependencies\node\bin\node.exe" }
if (-not (Test-Path -LiteralPath $node) -or [version]((& $node -v).TrimStart('v')) -lt [version]'24.15.0') { throw 'Requires Node.js 24.15.0 or later.' }
$entry = Join-Path $folder 'package\dist\main.mjs'
if (-not (Test-Path -LiteralPath $entry)) {
    New-Item -ItemType Directory -Force -Path $folder | Out-Null
    $info = Invoke-RestMethod -Uri 'https://registry.npmjs.org/@moonshot-ai%2Fkimi-code/2.10.0'
    $archive = Join-Path $folder 'kimi-code.tgz'
    Invoke-WebRequest -UseBasicParsing -Uri 'https://registry.npmjs.org/@moonshot-ai/kimi-code/-/kimi-code-2.10.0.tgz' -OutFile $archive
    $sha = [System.Security.Cryptography.SHA512]::Create()
    try { $hash = [Convert]::ToBase64String($sha.ComputeHash([IO.File]::ReadAllBytes($archive))) } finally { $sha.Dispose() }
    if ($info.dist.integrity -cne "sha512-$hash") { throw 'Kimi Code SHA-512 mismatch' }
    tar.exe -xf $archive -C $folder
    if ($LASTEXITCODE -ne 0) { throw 'Kimi Code extraction failed' }
    Remove-Item -LiteralPath $archive
}
& $node $entry --version
