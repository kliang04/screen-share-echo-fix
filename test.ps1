$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$outputDirectory = Join-Path $PSScriptRoot 'out'
New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
$testExe = Join-Path $outputDirectory 'ScreenShareEchoFix.Tests.exe'
$files = @('src\CoreAudio.cs', 'src\SettingsStore.cs', 'src\AudioPolicy.cs', 'src\SonarEchoFix.cs', 'tests\PolicyTests.cs') |
    ForEach-Object { Join-Path $PSScriptRoot $_ }
& $compiler /nologo /langversion:5 /target:exe /platform:x64 /warnaserror+ `
    "/out:$testExe" /reference:System.Runtime.Serialization.dll $files
if ($LASTEXITCODE -ne 0) { throw 'Test compilation failed.' }
& $testExe
if ($LASTEXITCODE -ne 0) { throw 'Screen Share Echo Fix tests failed.' }
