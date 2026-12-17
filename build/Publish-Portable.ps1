#requires -Version 7.0
param(
    [string]$Output='dist\0.15.0\Windows-Portable',
    [string]$Cache='bin\PortableKit095',
    [switch]$Offline
)
$ErrorActionPreference='Stop'
if(!$IsWindows){throw 'Для сборки нужен Windows x64.'}
$root=Split-Path -Parent $PSScriptRoot
$dest=[IO.Path]::GetFullPath($Output,$root)
$cacheRoot=[IO.Path]::GetFullPath($Cache,$root)
$null=New-Item -ItemType Directory -Force -Path $cacheRoot
$run=Join-Path $cacheRoot ('build-'+[guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $run
function Get-VibeDependency([string]$FileName,[string]$Url,[string]$Sha256) {
    $file=Join-Path $cacheRoot $FileName
    if(!(Test-Path -LiteralPath $file)){
        if($Offline){throw "Нет файла $FileName в кэше."}
        $partial=Join-Path $run $FileName
        Invoke-WebRequest -Uri $Url -OutFile $partial -TimeoutSec 600 -MaximumRetryCount 2
        if((Get-FileHash -LiteralPath $partial).Hash -ne $Sha256){throw "Контрольная сумма $FileName не совпала."}
        Copy-Item -LiteralPath $partial -Destination $file
    }
    if((Get-FileHash -LiteralPath $file).Hash -ne $Sha256){throw "Контрольная сумма $FileName не совпала."}
    return $file
}
function Invoke-VibePublish([string]$Project,[string]$Directory,[string[]]$Extra) {
    & dotnet publish $Project -c Release -r win-x64 --self-contained true --artifacts-path (Join-Path $run 'obj') -o $Directory `
        -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:DebugType=none -p:DebugSymbols=false @Extra
    if($LASTEXITCODE -ne 0){throw "Не удалось опубликовать $Project"}
}
Push-Location -LiteralPath $root
try {
    # Microsoft WebView2 Fixed Version x64 and Git for Windows MinGit. Pin the exact archives.
    $cab=Get-VibeDependency 'WebView2.x64.cab' 'https://msedge.sf.dl.delivery.mp.microsoft.com/filestreamingservice/files/23187849-6448-4ddb-a795-f73e2e5381e5/Microsoft.WebView2.FixedVersionRuntime.159.0.4402.55.x64.cab' '959CD7B6A485455E48C4434C8A91D41D35D2F46412AB4C9A75DEF82320BE3FE4'
    $zip=Get-VibeDependency 'MinGit.x64.zip' 'https://github.com/git-for-windows/git/releases/download/v2.56.1.windows.2/MinGit-2.56.1.2-64-bit.zip' 'E9A9CAD9BE796C049D2BF709AADB728D85615011675B8E0C67548BDA66F30D28'
    $web=New-Item -ItemType Directory -Path (Join-Path $run 'browser')
    & "$env:SystemRoot\System32\expand.exe" $cab '-F:*' $web.FullName | Out-Null
    if($LASTEXITCODE -ne 0){throw 'Ошибка распаковки WebView2.'}
    $browser=Join-Path $web.FullName 'Microsoft.WebView2.FixedVersionRuntime.159.0.4402.55.x64'
    $git=Join-Path $run 'git'
    [IO.Compression.ZipFile]::ExtractToDirectory($zip,$git)
    $server=Join-Path $run 'server'
    Invoke-VibePublish 'src/VibeCoder.Server' $server @()
    $app=Join-Path $run 'app'
    Invoke-VibePublish 'VibeCoder.csproj' $app @('-p:VibePortable=true',"-p:VibeWebView=$browser","-p:VibeMinGit=$git","-p:VibeServer=$server")
    $files=@(Get-ChildItem -LiteralPath $app -File -Recurse)
    if($files.Count -ne 1 -or $files[0].Name -ne 'VibeCoder.exe'){throw "В сборке остались внешние файлы. Проверьте $app"}
    $null=New-Item -ItemType Directory -Force -Path $dest
    $exe=Join-Path $dest 'VibeCoder.exe'
    Copy-Item -LiteralPath $files[0].FullName -Destination $exe -Force
    Get-FileHash -LiteralPath $exe
    $parent=[IO.Path]::GetFullPath($cacheRoot).TrimEnd('\')
    $actual=(Resolve-Path -LiteralPath $run).Path
    if([IO.Path]::GetDirectoryName($actual) -eq $parent -and [IO.Path]::GetFileName($actual) -match '^build-[0-9a-f]{32}$' -and !$dest.StartsWith($actual,[StringComparison]::OrdinalIgnoreCase)){
        Remove-Item -LiteralPath $actual -Recurse -Force
    }
}
finally {Pop-Location}
