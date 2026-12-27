<#
.SYNOPSIS
    Prova, em uma máquina descartável, que o WithK move e devolve arquivos de dentro do pacote da loja.
.DESCRIPTION
    Só roda no GitHub Actions: cria e aceita um certificado de teste, instala o pacote e usa a quarentena de verdade, com
    arquivos artificiais. Este script fica sempre fora do pacote e confere caminho, conteúdo, datas e permissões.
    A mesma rodada sem pacote serve de controle.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Exe,
    [Parameter(Mandatory)] [string] $Probe
)

$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') { throw 'Esta prova só roda em uma máquina descartável do GitHub.' }
$base = 'C:\withk-store-test'
New-Item -ItemType Directory $base | Out-Null
Set-Content "$base\maquina-descartavel" 'sim'
$loose = Join-Path (Resolve-Path $Probe).Path 'WithK.StoreProbe.exe'
Write-Host "Windows $([Environment]::OSVersion.Version), $((Get-CimInstance Win32_OperatingSystem).Caption), $env:PROCESSOR_ARCHITECTURE"

$script:failures = 0
$script:checks = 0
function Assert-That([bool] $Ok, [string] $What) {
    $script:checks++
    if ($Ok) { return }
    $script:failures++
    Write-Host "  FALHA $What" -ForegroundColor Red
}
function Get-Mark([string] $Path) {
    if (-not (Test-Path -LiteralPath $Path)) { return 'ausente' }
    $file = Get-Item -LiteralPath $Path -Force
    '{0}|{1:o}|{2:o}|{3}' -f (Get-FileHash -LiteralPath $Path).Hash, $file.CreationTimeUtc, $file.LastWriteTimeUtc, (Get-Acl -LiteralPath $Path).Sddl
}
function Invoke-Probe([string] $Program, [string] $Mode, [string[]] $Paths) {
    $answer = "$base\resposta.json"
    if (Test-Path $answer) { Remove-Item $answer }
    $arguments = @($Mode, $answer)
    if ($Paths) { [IO.File]::WriteAllLines("$base\caminhos.txt", $Paths); $arguments += "$base\caminhos.txt" }
    & $Program @arguments | Out-Null
    if (-not (Test-Path $answer)) { throw "O programa da prova não respondeu a '$Mode' (código $LASTEXITCODE)." }
    $result = [IO.File]::ReadAllText($answer) | ConvertFrom-Json
    if ($result.error) { throw "'$Mode' falhou: $($result.error)" }
    $result
}
function Test-Windows([string] $Family) {
    # Abre duas vezes, como quem clica no Iniciar.
    foreach ($i in 1, 2) {
        Start-Process "shell:AppsFolder\$Family!WithK"
        $watch = [Diagnostics.Stopwatch]::StartNew()
        while ($watch.Elapsed.TotalSeconds -lt 60 -and -not (Get-Process WithK -ErrorAction SilentlyContinue | Where-Object MainWindowHandle -ne 0)) { Start-Sleep -Milliseconds 200 }
        Start-Sleep 4
    }
    $all = @(Get-Process WithK -ErrorAction SilentlyContinue)
    Assert-That ($all.Count -eq 1 -and $all[0].MainWindowHandle -ne 0) "abrir duas vezes deixa uma janela (processos: $($all.Count))"
    foreach ($process in $all) { [void]$process.CloseMainWindow(); [void]$process.WaitForExit(20000) }
    Assert-That (-not (Get-Process WithK -ErrorAction SilentlyContinue)) 'o WithK fecha normalmente'
}

$areas = [ordered]@{
    'Local' = "$env:LOCALAPPDATA\WithKProva"; 'Local\Microsoft' = "$env:LOCALAPPDATA\Microsoft\WithKProva"; 'Local\Temp' = "$env:LOCALAPPDATA\Temp\WithKProva"
    'Roaming' = "$env:APPDATA\WithKProva"; 'LocalLow' = "$env:USERPROFILE\AppData\LocalLow\WithKProva"
    'Documentos' = "$([Environment]::GetFolderPath('MyDocuments'))\WithKProva"; 'C:' = 'C:\WithKProva'
}
if ((Test-Path D:\) -and (Get-Volume D).DriveType -eq 'Fixed') { $areas['D:'] = 'D:\WithKProva' }

function Test-Round([string] $Name, [string] $Program, $Package) {
    $before = $script:failures
    Write-Host "==> $Name" -ForegroundColor Cyan
    $system = Invoke-Probe $Program system
    Assert-That ([bool]$system.package -eq [bool]$Package) "o programa roda $(if ($Package) { 'dentro' } else { 'fora' }) do pacote ($($system.package))"
    Assert-That ($system.apps -gt 0 -and $system.appsComplete) 'a lista de programas instalados é lida inteira'
    foreach ($folder in $env:LOCALAPPDATA, $env:APPDATA) { Assert-That (Test-Path "$folder\WithKStoreProbe\novo.txt") "o Windows não desvia gravações em $(Split-Path $folder -Leaf)" }

    # Metade volta pelo próprio programa e metade pelo comum, depois de desinstalar. Em cada caso, a pasta continua ou foi apagada.
    $files = foreach ($area in $areas.Keys) { foreach ($state in 'pasta mantida', 'pasta apagada') { foreach ($by in 'mesmo', 'comum') {
        $folder = "$($areas[$area])\$state $by"
        New-Item -ItemType Directory -Force "$folder\sub" | Out-Null
        if ($state -eq 'pasta mantida') { Set-Content "$folder\sub\vizinho.txt" 'fica' }
        $path = "$folder\sub\dado.bin"
        [IO.File]::WriteAllText($path, "$Name $area $state $by")
        [IO.File]::SetCreationTimeUtc($path, [datetime]'2024-01-02T03:04:05')
        [IO.File]::SetLastWriteTimeUtc($path, [datetime]'2024-02-03T04:05:06')
        [pscustomobject]@{ What = "$area, $state"; State = $state; By = $by; Folder = $folder; Path = $path; Mark = Get-Mark $path }
    } } }
    $moved = Invoke-Probe $Program move $files.Path
    foreach ($file in $files) { Assert-That ($moved.states.($file.Path) -eq 'Moved' -and -not (Test-Path -LiteralPath $file.Path)) "mover ($($file.What)): $($moved.states.($file.Path))" }
    $files | Where-Object State -eq 'pasta apagada' | ForEach-Object { Remove-Item -LiteralPath $_.Folder -Recurse -Force }

    $own = @($files | Where-Object By -eq 'mesmo')
    $back = Invoke-Probe $Program restore $own.Path
    foreach ($file in $own) { Assert-That ((Get-Mark $file.Path) -eq $file.Mark) "devolver ($($file.What)): $($back.states.($file.Path))" }
    if ($Package) {
        Test-Windows $Package.PackageFamilyName
        Remove-AppxPackage $Package.PackageFullName
        Assert-That (-not (Get-AppxPackage $Package.Name)) 'o pacote é desinstalado'
        foreach ($file in $own) { Assert-That ((Get-Mark $file.Path) -eq $file.Mark) "continuar no lugar depois de desinstalar ($($file.What))" }
    }
    $rest = @($files | Where-Object By -eq 'comum')
    $late = Invoke-Probe $loose restore $rest.Path
    foreach ($file in $rest) { Assert-That ((Get-Mark $file.Path) -eq $file.Mark) "devolver pelo programa comum ($($file.What)): $($late.states.($file.Path))" }
    Assert-That ((Invoke-Probe $loose secret).secret) 'a chave gravada por um é lida pelo outro'
    foreach ($folder in @($areas.Values) + "$env:LOCALAPPDATA\WithKStoreProbe", "$env:APPDATA\WithKStoreProbe") { if (Test-Path $folder) { Remove-Item $folder -Recurse -Force } }
    Write-Host "  $($files.Count) arquivos em $($areas.Count) lugares: $($script:failures - $before) falhas"
}

Test-Round 'sem pacote (controle)' $loose $null

$package = & (Join-Path $PSScriptRoot 'package-store.ps1') -Exe $Exe -Output "$base\pacote" -Test -Probe $Probe
$signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64\signtool.exe" | Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -Last 1
$certificate = New-SelfSignedCertificate -Type Custom -Subject 'CN=WithK teste descartavel' -KeyUsage DigitalSignature -CertStoreLocation Cert:\CurrentUser\My -NotAfter (Get-Date).AddDays(1) -TextExtension '2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}'
Export-Certificate -Cert $certificate -FilePath "$base\teste.cer" | Out-Null
Import-Certificate -FilePath "$base\teste.cer" -CertStoreLocation Cert:\LocalMachine\TrustedPeople | Out-Null
& $signtool.FullName sign /q /fd SHA256 /sha1 $certificate.Thumbprint $package
if ($LASTEXITCODE -ne 0) { throw 'A assinatura de teste falhou.' }
Add-AppxPackage $package
Test-Round 'pacote da loja' "$env:LOCALAPPDATA\Microsoft\WindowsApps\withk-storeprobe.exe" (Get-AppxPackage WithK.Teste)

if ($script:failures) { throw "$script:failures de $script:checks conferências falharam: este pacote não pode ir para a loja." }
Write-Host "OK: $script:checks conferências" -ForegroundColor Green
