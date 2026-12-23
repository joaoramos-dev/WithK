<#
.SYNOPSIS
    Gera o WithK.exe de uma versão, com o SHA-256.
.DESCRIPTION
    Confere o Git e os pacotes, roda todos os testes em Release, publica um arquivo só, com o .NET dentro, e testa esse
    arquivo. Se algo falhar, artifacts\release fica vazio. Não publica nem envia nada.
.EXAMPLE
    .\release.ps1
    .\release.ps1 -Preview      # sem os testes e com mudanças pendentes; sai em artifacts\preview
#>
[CmdletBinding()]
param([switch] $Preview)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
if (-not $env:WITHK_SKIP_DEV_ENV) { . (Join-Path $PSScriptRoot 'tools\dev-env.ps1') }

function Invoke-Step([string] $Name, [scriptblock] $Action) {
    Write-Host "==> $Name" -ForegroundColor Cyan
    $global:LASTEXITCODE = 0
    & $Action
    if ($LASTEXITCODE -ne 0) { throw "$Name falhou (código $LASTEXITCODE)." }
}

$kind = if ($Preview) { 'preview' } else { 'release' }
$output = Join-Path $PSScriptRoot "artifacts\$kind"
$work = Join-Path $PSScriptRoot 'artifacts\publish'
$version = ([xml](Get-Content Directory.Build.props -Raw -Encoding UTF8)).SelectSingleNode('//Version').InnerText
New-Item -ItemType Directory -Force $output, $work | Out-Null
# Só os arquivos que este script gera.
foreach ($name in 'WithK.exe', 'WithK.exe.sha256', 'THIRD-PARTY-NOTICES.txt') {
    foreach ($folder in $output, $work) {
        $old = Join-Path $folder $name
        if (Test-Path $old) { Remove-Item $old }
    }
}

if (-not $Preview) {
    $pending = git status --porcelain
    if ($LASTEXITCODE -ne 0 -or $pending) { throw "Há mudanças sem commit:`n$($pending -join "`n")" }
}
Invoke-Step 'pacotes (versões travadas)' { dotnet restore WithK.slnx --locked-mode --nologo -v q }
if (-not $Preview) {
    & (Join-Path $PSScriptRoot 'build.ps1') -Configuration Release
}
Invoke-Step 'publicar' {
    dotnet publish src\WithK.App\WithK.App.csproj -c Release -r win-x64 --self-contained true -o $work --nologo -v q -m:2 `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
        -p:PublishReadyToRun=true -p:DebugType=none -p:RestoreLockedMode=true
}
$extra = Get-ChildItem $work -Recurse -File | Where-Object Name -ne 'WithK.exe'
if ($extra) { throw "A publicação deveria ter só o WithK.exe, mas também trouxe: $($extra.Name -join ', ')" }

# O .exe é comprimido: a conferência é nas partes do WithK que entraram nele.
Write-Host '==> conferir dados desta máquina' -ForegroundColor Cyan
$parts = @(Get-ChildItem src\*\obj\Release\*\win-x64\WithK*.dll)
if ($parts.Count -ne 4) { throw "Esperadas 4 partes do WithK, encontradas $($parts.Count)." }
foreach ($part in $parts) {
    $bytes = [IO.File]::ReadAllBytes($part.FullName)
    $texts = [Text.Encoding]::UTF8.GetString($bytes), [Text.Encoding]::Unicode.GetString($bytes), [Text.Encoding]::Unicode.GetString($bytes, 1, $bytes.Length - 1)
    foreach ($private in $PSScriptRoot, $env:USERPROFILE, $env:USERNAME, $env:COMPUTERNAME) {
        if ($texts | Where-Object { $_.IndexOf($private, [StringComparison]::OrdinalIgnoreCase) -ge 0 }) { throw "$($part.Name) contém um dado desta máquina: $private" }
    }
}

Invoke-Step 'testar o arquivo publicado' { & (Join-Path $PSScriptRoot 'tools\test-release.ps1') -Exe (Join-Path $work 'WithK.exe') -Version $version }

if (-not $Preview -and ($changed = git status --porcelain)) { throw "A geração alterou arquivos do repositório:`n$($changed -join "`n")" }

Copy-Item (Join-Path $work 'WithK.exe'), THIRD-PARTY-NOTICES.txt $output
$hash = (Get-FileHash (Join-Path $output 'WithK.exe') -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText((Join-Path $output 'WithK.exe.sha256'), "$hash  WithK.exe`n")
Write-Host ("WithK {0}: {1:0.0} MB, SHA-256 {2}" -f $version, ((Get-Item (Join-Path $output 'WithK.exe')).Length / 1MB), $hash) -ForegroundColor Green
Write-Host $output
