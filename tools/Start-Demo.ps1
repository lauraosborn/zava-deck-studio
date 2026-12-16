<#
.SYNOPSIS
    Starts Zava Deck Studio, building it first if needed.
.DESCRIPTION
    Zava Deck Studio - Built by Surface AI Factory.
.EXAMPLE
    .\tools\Start-Demo.ps1
    .\tools\Start-Demo.ps1 -Rebuild
    .\tools\Start-Demo.ps1 -Template "C:\Brand\Brand.pptx"
#>
param(
    [switch]$Rebuild,
    [string]$Template
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$arch = if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') { 'ARM64' } else { 'x64' }
$rid = "win-$($arch.ToLowerInvariant())"
$exe = Join-Path $root "src\ZavaDeckStudio\bin\$arch\Release\net9.0-windows10.0.26100.0\$rid\ZavaDeckStudio.exe"

if ($Rebuild -or -not (Test-Path $exe)) {
    Write-Host "Building Zava Deck Studio ($arch)..."
    dotnet build (Join-Path $root 'src\ZavaDeckStudio\ZavaDeckStudio.csproj') -c Release -p:Platform=$arch -nologo -v q
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
}

$arguments = @()
if ($Template) { $arguments += "`"$((Resolve-Path $Template).Path)`"" }
if ($arguments.Count -gt 0) { Start-Process $exe -ArgumentList $arguments } else { Start-Process $exe }
Write-Host 'Zava Deck Studio started. Built by Surface AI Factory.'
