$kit = 'C:\Program Files (x86)\Windows Kits\10\App Certification Kit\appcert.exe'
if (-not (Test-Path $kit)) { 'sem appcert'; exit 0 }
$p = & .\tools\package-store.ps1 -Exe artifacts\exe\WithK.exe -Output C:\cert -Test
$tool = Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\bin\10.*\x64\signtool.exe' | Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -Last 1
$c = Get-ChildItem Cert:\CurrentUser\My | Where-Object Subject -eq 'CN=WithK teste descartavel' | Select-Object -First 1
& $tool.FullName sign /q /fd SHA256 /sha1 $c.Thumbprint $p
& $kit reset | Out-Null
& $kit test -appxpackagepath $p -reportoutputpath C:\cert\r.xml | Select-Object -Last 5
if (Test-Path C:\cert\r.xml) { [xml]$r = Get-Content C:\cert\r.xml; "GERAL: $($r.REPORT.OVERALL_RESULT)"; $r.SelectNodes('//TEST') | ForEach-Object { "$($_.RESULT.InnerText) | opcional $($_.OPTIONAL) | $($_.NAME) | $(($_.MESSAGES.MESSAGE.TEXT | Select-Object -First 4) -join ' ; ')" } }
exit 0
