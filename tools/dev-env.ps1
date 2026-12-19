# Configura a sessão atual do PowerShell para usar o .NET SDK e os caches fora de C:.
# Uso (na raiz do repositório):   . .\tools\dev-env.ps1
# Altera apenas variáveis desta sessão; nada é gravado no registro nem no perfil do usuário.
# Para outro local, defina antes: $env:WITHK_DOTNET_ROOT e/ou $env:WITHK_DEV_CACHE

$dotnetRoot = if ($env:WITHK_DOTNET_ROOT) { $env:WITHK_DOTNET_ROOT } else { 'E:\dotnet' }
$cache      = if ($env:WITHK_DEV_CACHE)   { $env:WITHK_DEV_CACHE }   else { 'E:\.devcache' }

if (-not (Test-Path (Join-Path $dotnetRoot 'dotnet.exe'))) {
    throw "dotnet.exe não encontrado em $dotnetRoot. Instale com: dotnet-install.ps1 -Version 10.0.405 -InstallDir $dotnetRoot -NoPath"
}

foreach ($d in 'nuget', 'nuget-http', 'temp', 'dotnet-home') {
    New-Item -ItemType Directory -Force (Join-Path $cache $d) | Out-Null
}

$env:DOTNET_ROOT                 = $dotnetRoot
$env:DOTNET_MULTILEVEL_LOOKUP    = '0'                          # não procurar SDKs em C:\Program Files\dotnet
$env:DOTNET_CLI_HOME             = Join-Path $cache 'dotnet-home' # substitui %USERPROFILE%\.dotnet
$env:DOTNET_NOLOGO               = '1'
$env:NUGET_PACKAGES              = Join-Path $cache 'nuget'
$env:NUGET_HTTP_CACHE_PATH       = Join-Path $cache 'nuget-http'
$env:TEMP                        = Join-Path $cache 'temp'
$env:TMP                         = $env:TEMP

if (-not ($env:PATH -split ';' | Where-Object { $_ -eq $dotnetRoot })) {
    $env:PATH = "$dotnetRoot;$env:PATH"
}

Write-Host "WithK dev env: dotnet $(& (Join-Path $dotnetRoot 'dotnet.exe') --version) em $dotnetRoot; caches em $cache"
