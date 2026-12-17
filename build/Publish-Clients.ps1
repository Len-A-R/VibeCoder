param(
    [ValidateSet('Windows','WindowsOffline','WindowsFolder','Linux','Android','iOS','macOS','All')][string]$Target='All',
    [string]$Output,
    [string]$AndroidSdk=$env:ANDROID_HOME,
    [string]$Jdk=$env:JAVA_HOME
)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
Push-Location -LiteralPath $root
try {
    if(!$Output){
        $project=if($Target -like 'Windows*' -or ($Target -eq 'All' -and $IsWindows)){'VibeCoder.csproj'}else{'src/Directory.Build.props'}
        $version=([xml](Get-Content -LiteralPath $project -Raw)).SelectSingleNode('//Version').InnerText
        $Output=Join-Path 'dist' $version
    }
    $out=[IO.Path]::GetFullPath($Output,$root)
    function Invoke-VibeDotNet([string[]]$Arguments){
        & dotnet @Arguments
        if($LASTEXITCODE -ne 0){throw "Ошибка dotnet ($LASTEXITCODE)"}
    }
    function Publish-VibeServer([string]$Rid,[string]$Path) {
        Invoke-VibeDotNet @('publish','src/VibeCoder.Server','-c','Release','-r',$Rid,'--self-contained','true','-o',$Path)
    }
    if($Target -in 'Windows','WindowsOffline','WindowsFolder' -and !$IsWindows){throw 'Для сборки Windows нужна Windows x64.'}
    if($Target -in 'Windows','All' -and $IsWindows){
        & (Join-Path $PSScriptRoot 'Publish-Light.ps1') -Output (Join-Path $out 'Windows-Light')
    }
    if($Target -in 'WindowsOffline','All' -and $IsWindows){
        & (Join-Path $PSScriptRoot 'Publish-Portable.ps1') -Output (Join-Path $out 'Windows-Portable')
    }
    if($Target -eq 'WindowsFolder'){
        $dest=Join-Path $out 'win-x64'
        Invoke-VibeDotNet @('publish','VibeCoder.csproj','-c','Release','--self-contained','false','-o',$dest)
        Publish-VibeServer 'win-x64' (Join-Path $dest 'Server')
        Copy-Item -LiteralPath 'README.md','DEVICES.md' -Destination $dest -Force
    }
    if($Target -in 'Linux','All'){
        $dest=Join-Path $out 'linux-x64'
        Invoke-VibeDotNet @('publish','src/VibeCoder.Desktop','-c','Release','-r','linux-x64','--self-contained','true','-o',$dest)
        Publish-VibeServer 'linux-x64' (Join-Path $dest 'Server')
        Copy-Item -LiteralPath 'DEVICES.md' -Destination $dest -Force
        if($IsLinux){chmod +x (Join-Path $dest 'VibeCoder.Desktop') (Join-Path $dest 'Server/VibeCoder.Server')}
    }
    if($Target -in 'Android','All'){
        $arguments=@('build','src/VibeCoder.Android','-c','Release')
        if($AndroidSdk){$arguments+="-p:AndroidSdkDirectory=$AndroidSdk"}
        if($Jdk){$arguments+="-p:JavaSdkDirectory=$Jdk"}
        Invoke-VibeDotNet $arguments
        $null=New-Item -ItemType Directory -Force -Path $out
        Copy-Item -LiteralPath 'src/VibeCoder.Android/bin/Release/net10.0-android/app.vibecoder.mobile-Signed.apk' -Destination (Join-Path $out 'VibeCoder-Android.apk') -Force
    }
    if($Target -eq 'macOS' -or ($Target -eq 'All' -and $IsMacOS)){
        $python=if($IsWindows){'python'}else{'python3'}
        foreach($arch in 'arm64','x64'){
            & $python build/apple-desktop.py $arch --out $out
            if($LASTEXITCODE -ne 0){throw "Ошибка сборки macOS $arch"}
        }
    }
    if($Target -eq 'iOS' -or ($Target -eq 'All' -and $IsMacOS)){
        if(!$IsMacOS){throw 'Для нативной сборки iOS запустите этот шаг на Mac с Xcode.'}
        & bash build/apple.sh simulator
        if($LASTEXITCODE -ne 0){throw "Ошибка сборки iOS"}
    }
}
finally {Pop-Location}
