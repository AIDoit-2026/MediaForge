$ErrorActionPreference = 'Stop'
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$vs = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$vs) { throw 'Visual Studio C++ x64 tools are required.' }
$crt = Get-ChildItem "$vs\VC\Redist\MSVC\*\x64\Microsoft.VC*.CRT" -Directory |
    Sort-Object FullName -Descending | Select-Object -First 1
if (!$crt) { throw 'Visual C++ x64 redistributable files were not found.' }
Push-Location $PSScriptRoot
try {
    dotnet publish src/MediaForge.App/MediaForge.App.csproj -c Release -r win-x64 --self-contained true `
        -p:Platform=x64 -p:WindowsAppSDKSelfContained=true -p:PublishSingleFile=true `
        -p:IncludeAllContentForSelfExtract=true -p:EnableCompressionInSingleFile=true `
        -p:DebugType=None -p:DebugSymbols=false -p:EnableMsixTooling=true `
        "-p:MediaForgeCrtDir=$($crt.FullName)" -o artifacts/standalone
    if ($LASTEXITCODE) { throw 'Single-file publish failed.' }
    New-Item -ItemType Directory -Force output | Out-Null
    Copy-Item artifacts/standalone/MediaForge.exe output/MediaForge.exe -Force
} finally {
    Pop-Location
}
