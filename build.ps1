[CmdletBinding()]
param([switch]$Test)
$ErrorActionPreference = "Stop"
Push-Location $PSScriptRoot
try {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    if (!(Test-Path -LiteralPath $compiler)) {
        throw "The 64-bit .NET Framework C# compiler was not found."
    }
    New-Item -ItemType Directory -Force build | Out-Null
    $sources = @("src\Pad.cs", "src\Studio.cs")
    & $compiler /nologo /platform:x64 /target:winexe /win32icon:src\gamepad.ico /out:build\USBMacroPad.exe @sources
    if ($LASTEXITCODE -ne 0) { throw "Build failed" }
    Write-Output "Built build\USBMacroPad.exe"
    if ($Test) {
        New-Item -ItemType Directory -Force build\test | Out-Null
        & $compiler /nologo /platform:x64 /define:TEST /out:build\test\Tests.exe @sources tests\PreviewTests.cs
        if ($LASTEXITCODE -ne 0) { throw "Test build failed" }
        & .\build\test\Tests.exe
        if ($LASTEXITCODE -ne 0) { throw "Tests failed" }
    }
}
finally {
    Pop-Location
}
