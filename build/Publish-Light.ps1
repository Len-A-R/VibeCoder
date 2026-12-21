#requires -Version 7.0
param(
    [string]$Output='dist\0.40.0\Windows-Light',
    [string]$ToolsRoot,
    [switch]$NoPublish
)
$ErrorActionPreference='Stop'
if(!$IsWindows -or ![Environment]::Is64BitProcess){throw 'Нужна Windows x64 и 64-разрядный PowerShell.'}
$root=Split-Path -Parent $PSScriptRoot
$dest=[IO.Path]::GetFullPath($Output,$root)
$work=Join-Path $root 'bin\WindowsLight'
$stage=Join-Path $work 'files'
$native=Join-Path $PSScriptRoot 'Windows'
if(!$ToolsRoot){
    $vswhere=Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft Visual Studio\Installer\vswhere.exe'
    $ToolsRoot=& $vswhere -products '*' -all -property installationPath |
        Where-Object {Test-Path "$_\VC\Tools\MSVC\*\bin\Hostx64\x64\cl.exe"}|Select-Object -First 1
}
$vc=Get-ChildItem (Join-Path $ToolsRoot 'VC\Tools\MSVC') -Directory | Sort-Object Name -Descending |
    Where-Object {Test-Path -LiteralPath (Join-Path $_.FullName 'bin\Hostx64\x64\cl.exe')} | Select-Object -First 1 -ExpandProperty FullName
$kits=(Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows Kits\Installed Roots').KitsRoot10
$sdk=Get-ChildItem (Join-Path $kits 'Include') -Directory | Where-Object {Test-Path (Join-Path $_.FullName 'um\windows.h')} |
    Sort-Object {[version]$_.Name} -Descending |Select-Object -First 1 -ExpandProperty Name
$dotnet=Split-Path -Parent (Get-Command dotnet.exe).Source
$hostKit=Get-ChildItem "$dotnet\packs\Microsoft.NETCore.App.Host.win-x64\10.*\runtimes\win-x64\native" -Directory |
    Sort-Object LastWriteTime -Descending|Select-Object -First 1 -ExpandProperty FullName
$cpp=Join-Path $vc 'include'
$lib=Join-Path $vc 'lib\x64'
if(!(Test-Path "$cpp\vcruntime.h")){$cpp=Join-Path $ToolsRoot 'SDK\ScopeCppSDK\vc15\VC\include'}
if(!(Test-Path "$lib\libcmt.lib")){$lib=Join-Path $vc 'lib\onecore\x64'}
if(!(Test-Path "$cpp\vcruntime.h") -or !(Test-Path "$lib\libcmt.lib") -or !$sdk -or !$hostKit){
    throw 'Установите инструменты MSVC x64, Windows SDK и .NET SDK 10.'
}
function Publish-VibeLight([string]$Project,[string]$To,[string[]]$Extra){
    & dotnet publish $Project -c Release -r win-x64 --self-contained false --artifacts-path (Join-Path $work 'obj') -o $To -p:DebugType=none -p:DebugSymbols=false @Extra
    if($LASTEXITCODE -ne 0){throw "Ошибка публикации $Project"}
}
$oldPath,$oldLib,$oldInclude=$env:PATH,$env:LIB,$env:INCLUDE
$null=New-Item -ItemType Directory -Force -Path $work
Push-Location -LiteralPath $root
try {
    if(!$NoPublish){
        if(Test-Path -LiteralPath $stage){
            if((Resolve-Path -LiteralPath $stage).Path -ne (Join-Path $root 'bin\WindowsLight\files') -or
                (Get-Item -LiteralPath $stage).Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)){throw 'Неверный каталог сборки.'}
            Remove-Item -LiteralPath $stage -Recurse -Force
        }
        Publish-VibeLight 'VibeCoder.csproj' $stage @('-p:VibeLight=true','-p:UseAppHost=false')
        Publish-VibeLight 'src/VibeCoder.Server' (Join-Path $stage 'Server') @()
        Copy-Item -LiteralPath 'README.md','DEVICES.md','MAP-AGENTS.md' -Destination $stage
    }
    foreach($part in 'VibeCoder.dll','VibeCoder.runtimeconfig.json','Server\VibeCoder.Server.exe','WebView2Loader.dll','e_sqlite3.dll'){
        if(!(Test-Path -LiteralPath (Join-Path $stage $part))){throw "Нет компонента $part"}
    }
    # Use the Windows Compression API for both packing and unpacking. No archiver is needed at runtime.
    if(!('VibePack' -as [type])){
        Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class VibePack {
    [DllImport("cabinet.dll",SetLastError=true)] static extern bool CreateCompressor(uint algorithm,IntPtr options,out IntPtr handle);
    [DllImport("cabinet.dll",SetLastError=true)] static extern bool Compress(IntPtr h,byte[] source,nuint length,byte[] destination,nuint capacity,out nuint written);
    [DllImport("cabinet.dll")] static extern bool CloseCompressor(IntPtr h);
    public static byte[] Pack(byte[] data){
        IntPtr h;
        if(!CreateCompressor(5,IntPtr.Zero,out h))throw new System.ComponentModel.Win32Exception();
        try{
            nuint n;
            Compress(h,data,(nuint)data.Length,null,0,out n);
            byte[] output=new byte[n];
            if(!Compress(h,data,(nuint)data.Length,output,n,out n))throw new System.ComponentModel.Win32Exception();
            Array.Resize(ref output,(int)n);
            return output;
        }finally{ CloseCompressor(h); }
    }
}
'@
    }
    Set-Location -LiteralPath $work
    $env:INCLUDE="$cpp;$kits\Include\$sdk\ucrt;$kits\Include\$sdk\um;$kits\Include\$sdk\shared;$hostKit"
    $env:LIB="$lib;$kits\Lib\$sdk\ucrt\x64;$kits\Lib\$sdk\um\x64;$hostKit"
    $env:PATH="$vc\bin\Hostx64\x64;$kits\bin\$sdk\x64;$env:PATH"
    $rc=[Collections.Generic.List[string]]::new()
    $rows=[Collections.Generic.List[string]]::new()
    $id=200
    foreach($file in Get-ChildItem -LiteralPath $stage -Recurse -File |Sort-Object FullName){
        if($file.Extension -in '.pdb','.xml' -or $file.Name -in 'web.config','VibeCoder.Server.staticwebassets.endpoints.json'){continue}
        $path=[IO.Path]::GetRelativePath($stage,$file.FullName)
        if($path.Contains('..') -or $path.Contains('"') -or $file.Length -eq 0){throw "Недопустимый ресурс $path"}
        $hash=(Get-FileHash -LiteralPath $file.FullName).Hash.ToLowerInvariant()
        $payload=Join-Path $work "$hash.lzms"
        if(!(Test-Path -LiteralPath $payload)){
            [IO.File]::WriteAllBytes($payload,[VibePack]::Pack([IO.File]::ReadAllBytes($file.FullName)))
        }
        $rc.Add(('{0} RCDATA "{1}.lzms"' -f $id,$hash))
        $rows.Add(('    {{ {0}, L"{1}", {2}, "{3}" }},' -f $id,$path.Replace('\','\\'),$file.Length,$hash))
        $id++
    }
    $digest=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes(($rows -join "`n")))).Substring(0,32)
    $head=@("static const wchar_t packageId[]=L""$digest"";",'static const Asset assets[]={')+$rows.ToArray()+@('};')
    $head | Set-Content -LiteralPath 'Payload.h' -Encoding utf8
    $version=(Get-Item -LiteralPath "$stage\VibeCoder.dll").VersionInfo.FileVersion
    Copy-Item -LiteralPath "$root\Assets\vibe.ico" -Destination 'vibe.ico' -Force
    @"
1 ICON "vibe.ico"
1 VERSIONINFO
FILEVERSION $($version.Replace('.',','))
PRODUCTVERSION $($version.Replace('.',','))
FILEOS 0x40004
FILETYPE 1
BEGIN
 BLOCK "StringFileInfo"
 BEGIN
  BLOCK "041904b0"
  BEGIN
   VALUE "FileDescription", "VibeCoder"
   VALUE "FileVersion", "$version"
   VALUE "OriginalFilename", "VibeCoder.exe"
   VALUE "ProductName", "VibeCoder"
   VALUE "ProductVersion", "$version"
  END
 END
 BLOCK "VarFileInfo"
 BEGIN
  VALUE "Translation", 0x0419, 1200
 END
END
"@ | Set-Content -LiteralPath 'App.rc' -Encoding ascii
    $rc | Add-Content -LiteralPath 'App.rc' -Encoding ascii
    & rc.exe /nologo App.rc
    if($LASTEXITCODE -ne 0){throw 'Ошибка компиляции ресурсов'}
    & cl.exe /nologo /MT /O1 /utf-8 /W3 /I. (Join-Path $native 'Launcher.cpp') App.res /link /MANIFEST:EMBED /out:VibeCoder.exe /subsystem:windows /DYNAMICBASE /NXCOMPAT libnethost.lib kernel32.lib shell32.lib advapi32.lib ole32.lib user32.lib libcpmt.lib winhttp.lib bcrypt.lib cabinet.lib comctl32.lib uuid.lib
    if($LASTEXITCODE -ne 0){throw 'Ошибка компиляции загрузчика'}
    $null=New-Item -ItemType Directory -Force -Path $dest
    Copy-Item -LiteralPath (Join-Path $work 'VibeCoder.exe') -Destination $dest -Force
    "Package $digest · $($rows.Count) files"
    Get-FileHash -LiteralPath (Join-Path $dest 'VibeCoder.exe')
}
finally {
    Pop-Location
    $env:PATH,$env:LIB,$env:INCLUDE=$oldPath,$oldLib,$oldInclude
}
