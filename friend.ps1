$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

$repo = 'yoshintame/telefon'
$ref = if ($env:TELEFON_REF) { $env:TELEFON_REF } else { 'main' }
$sha = (Invoke-RestMethod "https://api.github.com/repos/$repo/commits/$ref" -Headers @{ 'User-Agent' = 'installer' }).sha
try { $key = Invoke-RestMethod "https://raw.githubusercontent.com/$repo/$sha/friend.key" }
catch { throw 'Рисунок для друзей ещё не добавлен.' }

Write-Host 'При запуске программа спросит секретный рисунок. Узнайте его у того, кто дал вам команду.' -ForegroundColor Yellow
Write-Host 'Программа нарушает правила Path of Exile 2, за неё могут заблокировать аккаунт.' -ForegroundColor Yellow
$env:TELEFON_KEY = "$key".Trim()
Invoke-RestMethod "https://raw.githubusercontent.com/$repo/$sha/install.ps1" | Invoke-Expression
