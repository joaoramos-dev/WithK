<#
.SYNOPSIS
    Monta o pacote MSIX da Microsoft Store com um WithK.exe já gerado.
.DESCRIPTION
    Não assina, não instala e não envia nada: quem assina é a Microsoft, depois de aprovar. Recusa um manifesto que faria
    o Windows desviar as gravações do WithK. A identidade vem de store\identity.json, preenchido depois de reservar o nome.
.EXAMPLE
    .\tools\package-store.ps1 -Exe artifacts\release\WithK.exe -Output artifacts\store
.EXAMPLE
    .\tools\package-store.ps1 -Exe artifacts\preview\WithK.exe -Output artifacts\store-test -Test
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Exe,
    [Parameter(Mandatory)] [string] $Output,
    # Identidade fictícia, que a loja recusa. Só para conferir e para a prova.
    [switch] $Test,
    # Pasta do WithK.StoreProbe publicado, que entra no pacote da prova. Exige -Test.
    [string] $Probe
)

$ErrorActionPreference = 'Stop'
if ($Probe -and -not $Test) { throw 'O programa da prova só pode entrar em um pacote de teste.' }
$root = Split-Path $PSScriptRoot
$Exe = (Resolve-Path $Exe).Path
$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)

$identity = if ($Test) {
    [pscustomobject]@{ reserved = $true; name = 'WithK.Teste'; publisher = 'CN=WithK teste descartavel'; publisherDisplayName = 'Teste' }
} else {
    Get-Content "$root\store\identity.json" -Raw -Encoding UTF8 | ConvertFrom-Json
}
if (-not $identity.reserved -or -not $identity.name -or -not $identity.publisher -or -not $identity.publisherDisplayName) {
    throw 'O nome ainda não foi reservado na loja. Preencha store\identity.json (docs\loja.md) ou use -Test.'
}

$tools = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64\makeappx.exe" -ErrorAction SilentlyContinue |
    Where-Object { [version]$_.Directory.Parent.Name -ge [version]'10.0.26100.0' } |
    Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -Last 1 -ExpandProperty DirectoryName
# Os anteriores aplicam ao win32App as regras do Windows 10 e recusam o pacote.
if (-not $tools) { throw 'É preciso o SDK do Windows 10.0.26100 ou mais novo, com o makeappx.exe. As máquinas do GitHub já o têm.' }
function Invoke-Tool([string] $Name, [string[]] $Arguments) {
    $text = & "$tools\$Name.exe" @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Name falhou:`n$($text -join "`n")" }
}

$layout = Join-Path $Output 'layout'
if (Test-Path $layout) { Remove-Item $layout -Recurse -Force }
New-Item -ItemType Directory -Force "$layout\Assets" | Out-Null

# --- Ícones, todos a partir de store\Icone.png
Add-Type -AssemblyName System.Drawing
$master = [Drawing.Image]::FromFile("$root\store\Icone.png")
function Save-Icon([string] $Path, [int] $Size, [double] $Part = 1) {
    $bitmap = [Drawing.Bitmap]::new($Size, $Size, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    $graphics.InterpolationMode = 'HighQualityBicubic'
    $graphics.PixelOffsetMode = 'HighQuality'
    $inner = [int]($Size * $Part)
    $graphics.DrawImage($master, [int](($Size - $inner) / 2), [int](($Size - $inner) / 2), $inner, $inner)
    $graphics.Dispose()
    $bitmap.Save($Path, [Drawing.Imaging.ImageFormat]::Png)
    $bitmap.Dispose()
}
# A certificação recusa imagens de 200 KB ou mais. Acima de 200%, o Windows amplia.
foreach ($scale in 100, 125, 150, 200) {
    Save-Icon "$layout\Assets\StoreLogo.scale-$scale.png" ([int][Math]::Ceiling(50 * $scale / 100))
    Save-Icon "$layout\Assets\Square44x44Logo.scale-$scale.png" (44 * $scale / 100)
    Save-Icon "$layout\Assets\Square150x150Logo.scale-$scale.png" ([int][Math]::Ceiling(150 * $scale / 100)) 0.67
}
foreach ($size in 16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 256) {
    foreach ($form in '', '_altform-unplated', '_altform-lightunplated') { Save-Icon "$layout\Assets\Square44x44Logo.targetsize-$size$form.png" $size }
}
$large = Get-ChildItem "$layout\Assets" | Where-Object Length -ge 200KB
if ($large) { throw "Imagens grandes demais para a loja: $($large.Name -join ', ')" }
# O ícone da página da loja é enviado à parte.
Save-Icon (Join-Path $Output 'icone-da-loja-300.png') 300
$master.Dispose()

# --- Manifesto
[xml]$manifest = Get-Content "$root\store\AppxManifest.xml" -Raw -Encoding UTF8
$version = ([xml](Get-Content "$root\Directory.Build.props" -Raw -Encoding UTF8)).SelectSingleNode('//Version').InnerText
if ((Get-Item $Exe).VersionInfo.ProductVersion -notmatch "^$([regex]::Escape($version))(\+|$)") { throw "O WithK.exe não é da versão $version." }
$node = $manifest.Package.Identity
$node.SetAttribute('Name', $identity.name)
$node.SetAttribute('Publisher', $identity.publisher)
$node.SetAttribute('Version', "$version.0") # a loja reserva o quarto número
$manifest.Package.Properties.PublisherDisplayName = $identity.publisherDisplayName
if ($Probe) {
    # O mesmo manifesto, com mais um programa: a prova vale para o tipo de pacote que vai para a loja.
    $uap5 = 'http://schemas.microsoft.com/appx/manifest/uap/windows10/5'
    $uap10 = 'http://schemas.microsoft.com/appx/manifest/uap/windows10/10'
    $app = $manifest.Package.Applications.Application.CloneNode($true)
    $behavior = $app.GetAttribute('RuntimeBehavior', $uap10)
    $app.SetAttribute('Id', 'Probe')
    $app.SetAttribute('Executable', 'probe\WithK.StoreProbe.exe')
    $extensions = $manifest.CreateElement('Extensions', $app.NamespaceURI)
    $extensions.InnerXml = "<uap5:Extension xmlns:uap5=`"$uap5`" xmlns:uap10=`"$uap10`" Category=`"windows.appExecutionAlias`" Executable=`"probe\WithK.StoreProbe.exe`" uap10:RuntimeBehavior=`"$behavior`" uap10:TrustLevel=`"mediumIL`"><uap5:AppExecutionAlias><uap5:ExecutionAlias Alias=`"withk-storeprobe.exe`" /></uap5:AppExecutionAlias></uap5:Extension>"
    [void]$app.AppendChild($extensions)
    [void]$manifest.Package.Applications.AppendChild($app)
}
$manifest.Save("$layout\AppxManifest.xml")

Invoke-Tool makepri @('createconfig', '/cf', "$Output\priconfig.xml", '/dq', 'pt-BR', '/pv', '10.0.0', '/o')
[xml]$config = Get-Content "$Output\priconfig.xml" -Raw
# Sem isto, o makepri separaria os ícones em pacotes de recursos que não existem.
if ($config.resources.packaging) { [void]$config.resources.RemoveChild($config.resources.SelectSingleNode('packaging')) }
$config.Save("$Output\priconfig.xml")
Invoke-Tool makepri @('new', '/pr', $layout, '/cf', "$Output\priconfig.xml", '/of', "$layout\resources.pri", '/mn', "$layout\AppxManifest.xml", '/o')
Remove-Item "$Output\priconfig.xml"

Copy-Item $Exe "$layout\WithK.exe"
if ($Probe) { Copy-Item $Probe "$layout\probe" -Recurse }
$package = Join-Path $Output "WithK-$version$(if ($Test) { '-teste' }).msix"
Invoke-Tool makeappx @('pack', '/o', '/h', 'SHA256', '/d', $layout, '/p', $package)
Remove-Item $layout -Recurse -Force

# --- Conferir o que ficou dentro do pacote, e não o que se quis pôr
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead($package)
try {
    $reader = [IO.StreamReader]::new($zip.GetEntry('AppxManifest.xml').Open())
    [xml]$packed = $reader.ReadToEnd()
    $reader.Dispose()
    $expected = 1 + [int][bool]$Probe
    $activations = @($packed.SelectNodes("//*[@*[local-name()='RuntimeBehavior']]"))
    $wrong = @($activations | Where-Object { $_.GetAttribute('RuntimeBehavior', 'http://schemas.microsoft.com/appx/manifest/uap/windows10/10') -cne 'win32App' })
    if (@($packed.Package.Applications.Application).Count -ne $expected -or $activations.Count -lt $expected -or $wrong) { throw 'Todo programa do pacote precisa ser win32App: os outros tipos desviam gravações em AppData.' }
    if ((@($packed.Package.Capabilities.ChildNodes | Where-Object NodeType -eq 'Element' | ForEach-Object { $_.GetAttribute('Name') }) -join ',') -cne 'runFullTrust') { throw 'O pacote só pode pedir runFullTrust.' }
    $stream = $zip.GetEntry('WithK.exe').Open()
    $sha = [Security.Cryptography.SHA256]::Create()
    $inside = [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '')
    $stream.Dispose()
    if ($inside -ne (Get-FileHash $Exe -Algorithm SHA256).Hash) { throw 'O WithK.exe do pacote difere do original.' }
} catch {
    $zip.Dispose()
    Remove-Item $package
    throw
}
$zip.Dispose()
Write-Host ("{0}: {1:0.0} MB, {2}, sem assinatura" -f (Split-Path $package -Leaf), ((Get-Item $package).Length / 1MB), $packed.Package.Identity.Name) -ForegroundColor Green
$package
