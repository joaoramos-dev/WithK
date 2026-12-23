# Testa o WithK.exe publicado, como o usuário o abriria. Não inicia nenhuma análise.
# Abre e fecha janelas do WithK. O log de diagnóstico de cada abertura vai para %LOCALAPPDATA%\WithK\logs.
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Exe,
    [Parameter(Mandatory)] [string] $Version,
    # Limite da melhor abertura, em segundos.
    [double] $MaxStart = 3
)

$ErrorActionPreference = 'Stop'
$failures = @()
function Assert-That([bool] $Ok, [string] $What) {
    Write-Host ("  {0} {1}" -f $(if ($Ok) { 'ok   ' } else { 'FALHA' }), $What) -ForegroundColor $(if ($Ok) { 'Gray' } else { 'Red' })
    if (-not $Ok) { $script:failures += $What }
}
if (Get-Process WithK -ErrorAction SilentlyContinue) { throw 'Feche o WithK antes de testar.' }

# --- O arquivo
$info = (Get-Item $Exe).VersionInfo
Assert-That ($info.ProductVersion -like "$Version*" -and $info.ProductName -eq 'WithK') "versão $Version ($($info.ProductVersion))"
Add-Type -AssemblyName System.Drawing
Add-Type -Namespace WithKRelease -Name Icons -MemberDefinition '[DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern uint ExtractIconEx(string file, int index, System.IntPtr[] large, System.IntPtr[] small, uint count);'
Assert-That ([WithKRelease.Icons]::ExtractIconEx($Exe, -1, $null, $null, 0) -eq 1) 'ícone próprio'

$scanner = Join-Path $env:ProgramFiles 'Windows Defender\MpCmdRun.exe'
if (Test-Path $scanner) {
    # Só relata: não coloca em quarentena nem apaga.
    $result = & $scanner -Scan -ScanType 3 -File (Resolve-Path $Exe).Path -DisableRemediation
    Assert-That ($LASTEXITCODE -eq 0) "antivírus do Windows: $("$($result | Select-Object -Last 1)".Trim())"
} else {
    Write-Host '  --    antivírus do Windows não encontrado; não conferido' -ForegroundColor Yellow
}

# --- Abrir, sem o .NET da máquina, em uma pasta com espaço e acento
$folder = Join-Path ([IO.Path]::GetTempPath()) "WithK teste ação $([guid]::NewGuid().ToString('N').Substring(0, 6))"
New-Item -ItemType Directory $folder | Out-Null
$copy = Join-Path $folder 'WithK.exe'
Copy-Item $Exe $copy
$saved = @{}
foreach ($name in 'DOTNET_ROOT', 'DOTNET_ROOT_X64', 'DOTNET_MULTILEVEL_LOOKUP', 'PATH', 'DOTNET_BUNDLE_EXTRACT_BASE_DIR') { $saved[$name] = [Environment]::GetEnvironmentVariable($name) }
$started = @()

function Wait-Window([Diagnostics.Process] $Process) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while ($watch.Elapsed.TotalSeconds -lt 60 -and -not $Process.HasExited) {
        $Process.Refresh()
        if ($Process.MainWindowHandle -ne [IntPtr]::Zero) { return $true }
        Start-Sleep -Milliseconds 20
    }
    $false
}
function Close-Window([Diagnostics.Process] $Process) {
    $Process.Refresh()
    [void]$Process.CloseMainWindow()
    $Process.WaitForExit(20000)
}

try {
    [Environment]::SetEnvironmentVariable('DOTNET_ROOT', $null)
    [Environment]::SetEnvironmentVariable('DOTNET_ROOT_X64', $null)
    $env:PATH = "$env:SystemRoot\System32;$env:SystemRoot"
    # A primeira abertura extrai as DLLs nativas: a pasta nova garante que isso seja medido.
    $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR = Join-Path $folder 'extraido'

    $times = @()
    foreach ($round in 1..5) {
        $watch = [Diagnostics.Stopwatch]::StartNew()
        $process = Start-Process $copy -PassThru
        $started += $process
        $open = Wait-Window $process
        $times += [math]::Round($watch.Elapsed.TotalSeconds, 2)
        if (-not $open) { Assert-That $false "abertura $round"; break }
        if ($round -eq 1) {
            $modules = @((Get-Process -Id $process.Id).Modules | ForEach-Object FileName)
            $outside = @($modules | Where-Object { $_ -notlike "$env:SystemRoot\*" -and $_ -notlike "$folder\*" })
            Assert-That (-not ($outside -match '\\dotnet\\')) 'não usa o .NET instalado na máquina'
            if ($outside) { Write-Host "        bibliotecas de outros programas: $($outside -join '; ')" }
            $native = @(Get-ChildItem $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR -Recurse -File)
            Write-Host ("        extraídos: {0} arquivos, {1:0.0} MB ({2})" -f $native.Count, (($native | Measure-Object Length -Sum).Sum / 1MB), ($native.Name -join ', '))
        }
        Assert-That (Close-Window $process) "abrir e fechar, vez $round ($($times[-1]) s)"
        if ($process.ExitCode -ne 0) { Assert-That $false "código de saída $($process.ExitCode)" }
    }
    $best = ($times | Measure-Object -Minimum).Minimum
    Assert-That ($best -le $MaxStart) "melhor abertura: $best s, limite $MaxStart s; primeira: $($times[0]) s"

    # Limpeza de temporários entre um uso e outro: o programa se refaz.
    $lost = Get-ChildItem $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR -Recurse -File -Filter *.dll | Select-Object -First 1
    if ($lost) {
        Remove-Item $lost.FullName
        $process = Start-Process $copy -PassThru
        $started += $process
        Assert-That ((Wait-Window $process) -and (Test-Path $lost.FullName)) "abre de novo sem $($lost.Name), que é refeito"
        [void](Close-Window $process)
    }

    # --- Uma janela só
    $many = 1..10 | ForEach-Object { Start-Process $copy -PassThru }
    $started += $many
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while ($watch.Elapsed.TotalSeconds -lt 60 -and @($many | Where-Object { -not $_.HasExited }).Count -gt 1) { Start-Sleep -Milliseconds 100 }
    $alive = @($many | Where-Object { -not $_.HasExited })
    Assert-That ($alive.Count -eq 1 -and (Wait-Window $alive[0])) "dez aberturas ao mesmo tempo deixam uma janela (ficaram $($alive.Count))"
    if ($alive.Count -eq 1) {
        Add-Type -Namespace WithKRelease -Name Windows -MemberDefinition '[DllImport("user32.dll")] public static extern bool ShowWindow(System.IntPtr window, int command); [DllImport("user32.dll")] public static extern bool IsIconic(System.IntPtr window);'
        $window = $alive[0].MainWindowHandle
        [void][WithKRelease.Windows]::ShowWindow($window, 6)
        Start-Sleep -Milliseconds 500
        $second = Start-Process $copy -PassThru
        $started += $second
        $watch = [Diagnostics.Stopwatch]::StartNew()
        while ($watch.Elapsed.TotalSeconds -lt 15 -and [WithKRelease.Windows]::IsIconic($window)) { Start-Sleep -Milliseconds 10 }
        Assert-That (-not [WithKRelease.Windows]::IsIconic($window)) ("abrir de novo restaura a janela minimizada ({0:0.0} s)" -f $watch.Elapsed.TotalSeconds)
        [void]$second.WaitForExit(10000)
        Assert-That (Close-Window $alive[0]) 'fecha normalmente'
    }
}
finally {
    foreach ($name in $saved.Keys) { [Environment]::SetEnvironmentVariable($name, $saved[$name]) }
    # Só os processos abertos aqui. Nenhum tem operação em andamento.
    foreach ($process in $started) { if (-not $process.HasExited) { $process.Kill(); $process.WaitForExit() } }
    # A pasta foi criada acima e só tem a cópia do programa e o que ele extraiu.
    Remove-Item -LiteralPath $folder -Recurse -Force -ErrorAction SilentlyContinue
}
if ($failures) { throw "O arquivo publicado falhou em: $($failures -join '; ')" }
$global:LASTEXITCODE = 0
