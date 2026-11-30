param([string]$OutputDirectory = (Join-Path $PSScriptRoot 'dist'))

$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw 'The 64-bit .NET Framework 4.8 C# compiler is required.'
}

$sourceDirectory = Join-Path $PSScriptRoot 'src'
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$exe = Join-Path $OutputDirectory 'ScreenShareEchoFix.exe'
$manifest = Join-Path $sourceDirectory 'ScreenShareEchoFix.manifest'
$sources = Get-ChildItem -LiteralPath $sourceDirectory -File -Filter '*.cs' |
    Sort-Object Name | ForEach-Object FullName

& $compiler /nologo /langversion:5 /target:winexe /platform:x64 /optimize+ /warnaserror+ `
    "/out:$exe" "/win32manifest:$manifest" `
    /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Runtime.Serialization.dll `
    $sources
if ($LASTEXITCODE -ne 0) {
    throw "Screen Share Echo Fix compilation failed with exit code $LASTEXITCODE."
}
Get-Item -LiteralPath $exe
