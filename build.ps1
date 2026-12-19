<#
.SYNOPSIS
    Restaura, compila e testa a solução WithK.
.EXAMPLE
    .\build.ps1                 # Debug: restore + build + test
    .\build.ps1 -Configuration Release
    .\build.ps1 -SkipTests
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Debug',
    [switch] $SkipTests
)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

# SDK e caches fora de C: (ver docs/fase-02-plano.md). Ignorado se WITHK_SKIP_DEV_ENV estiver definido.
if (-not $env:WITHK_SKIP_DEV_ENV) {
    . (Join-Path $PSScriptRoot 'tools\dev-env.ps1')
}

function Invoke-Step([string] $Name, [scriptblock] $Action) {
    Write-Host "==> $Name" -ForegroundColor Cyan
    & $Action
    if ($LASTEXITCODE -ne 0) { throw "$Name falhou (código $LASTEXITCODE)." }
}

Invoke-Step 'restore' { dotnet restore WithK.slnx --nologo }
Invoke-Step 'build'   { dotnet build WithK.slnx -c $Configuration --no-restore --nologo }
if (-not $SkipTests) {
    Invoke-Step 'test' { dotnet test WithK.slnx -c $Configuration --no-build --nologo }
}

Write-Host "OK ($Configuration)" -ForegroundColor Green
