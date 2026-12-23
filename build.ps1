<#
.SYNOPSIS
    Restaura, compila e testa a solução WithK.
.DESCRIPTION
    Os testes rodam em partes paralelas, com prioridade baixa e no máximo -MaxParts de cada vez. Os que medem tempo
    (Category=Timing) rodam no fim, um projeto de cada vez, para não medir os outros.
.EXAMPLE
    .\build.ps1                 # Debug: restore + build + test
    .\build.ps1 -Configuration Release
    .\build.ps1 -SkipTests
    .\build.ps1 -Heavy          # inclui os testes de volume: 1 milhão de itens, 240 encerramentos e 1.000 sequências
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Debug',
    [switch] $SkipTests,
    [switch] $NoBuild,
    [switch] $Heavy,
    [ValidateRange(1, 16)]
    [int] $MaxParts = 4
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

# Roda as partes e devolve as que falharam. Cada parte grava a saída em um arquivo próprio.
function Invoke-Parts([object[]] $Parts, [int] $AtOnce, [string] $Priority) {
    $logs = Join-Path $PSScriptRoot 'artifacts\test-logs'
    New-Item -ItemType Directory -Force $logs | Out-Null
    $waiting = [Collections.Generic.Queue[object]]::new($Parts)
    $running = @()
    $failed = @()
    while ($waiting.Count -gt 0 -or $running.Count -gt 0) {
        while ($waiting.Count -gt 0 -and $running.Count -lt $AtOnce) {
            $part = $waiting.Dequeue()
            $log = Join-Path $logs "$($part.Name).txt"
            $arguments = "test tests\WithK.$($part.Project) -c $Configuration --no-build --nologo --filter `"$($part.Filter)`""
            $process = Start-Process dotnet $arguments -PassThru -WindowStyle Hidden -RedirectStandardOutput $log -RedirectStandardError "$log.err"
            $null = $process.Handle # sem isto, o código de saída se perde
            try { $process.PriorityClass = $Priority } catch { Write-Verbose "Prioridade não alterada: $_" }
            $running += [pscustomobject]@{ Part = $part; Process = $process; Log = $log; Watch = [Diagnostics.Stopwatch]::StartNew() }
        }
        Start-Sleep -Milliseconds 200
        foreach ($done in @($running | Where-Object { $_.Process.HasExited })) {
            $running = @($running | Where-Object { $_ -ne $done })
            $text = Get-Content $done.Log -Encoding UTF8
            $summary = $text | Where-Object { $_ -match '^\s*(Aprovado|Com falha|Passed|Failed)!' } | Select-Object -Last 1
            $ok = $done.Process.ExitCode -eq 0 -and $summary
            Write-Host ("  {0,-16} {1,4:0} s  {2}" -f $done.Part.Name, $done.Watch.Elapsed.TotalSeconds, $(if ($summary) { "$summary".Trim() } else { 'sem resultado' })) -ForegroundColor $(if ($ok) { 'Gray' } else { 'Red' })
            if (-not $ok) {
                $text | Select-Object -Last 60 | Write-Host
                Get-Content "$($done.Log).err" -Encoding UTF8 | Write-Host
                $failed += $done.Part.Name
            }
        }
    }
    $failed
}

if (-not $NoBuild) {
    Invoke-Step 'restore' { dotnet restore WithK.slnx --nologo }
    Invoke-Step 'build'   { dotnet build WithK.slnx -c $Configuration --no-restore --nologo -m:2 }
}
if (-not $SkipTests) {
    if ($Heavy) { $env:WITHK_PERF = '1' }
    function New-Part([string] $Name, [string] $Project, [string] $Filter) { [pscustomobject]@{ Name = $Name; Project = $Project; Filter = $Filter } }
    $cleanup = 'FullyQualifiedName~.Cleanup.'
    # As mais demoradas primeiro. Juntas, cobrem tudo: o que não é de tempo é "Category!=Timing".
    $parts = @(
        New-Part 'app' 'App.Tests' 'Category!=Timing'
        New-Part 'quedas' 'Infrastructure.Tests' 'Category!=Timing&FullyQualifiedName~.Cleanup.CrashTests'
        New-Part 'sequencias' 'Infrastructure.Tests' 'Category!=Timing&FullyQualifiedName~.Cleanup.RandomSequenceTests'
        New-Part 'remocao' 'Infrastructure.Tests' "Category!=Timing&$cleanup&FullyQualifiedName!~CrashTests&FullyQualifiedName!~RandomSequenceTests"
        New-Part 'arquivos' 'Infrastructure.Tests' 'Category!=Timing&FullyQualifiedName~.FileSystem.'
        New-Part 'infraestrutura' 'Infrastructure.Tests' 'Category!=Timing&FullyQualifiedName!~.FileSystem.&FullyQualifiedName!~.Cleanup.'
        New-Part 'application' 'Application.Tests' 'Category!=Timing'
        New-Part 'ia' 'Assistant.Tests' 'Category!=Timing'
        New-Part 'domain' 'Domain.Tests' 'Category!=Timing'
        New-Part 'arquitetura' 'Architecture.Tests' 'Category!=Timing'
    )
    $timing = @(
        New-Part 'tempo-app' 'App.Tests' 'Category=Timing'
        New-Part 'tempo-infra' 'Infrastructure.Tests' 'Category=Timing'
    )
    Write-Host '==> test' -ForegroundColor Cyan
    $failed = @(Invoke-Parts $parts $MaxParts 'BelowNormal') + @(Invoke-Parts $timing 1 'Normal')
    if ($failed) { throw "Testes com falha em: $($failed -join ', '). Saída completa em artifacts\test-logs." }
}

Write-Host "OK ($Configuration)" -ForegroundColor Green
