$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$app = "$env:LOCALAPPDATA\telefon"
$data = "$env:APPDATA\telefon"
$exe = "$app\telefon.exe"
$wasApp = "$env:LOCALAPPDATA\PoE2-VM-Loot"
$wasData = "$env:APPDATA\PoE2-VM-Loot"
$wasExe = "$wasApp\PoE2-VM-Loot.exe"
$desk = [Environment]::GetFolderPath('Desktop')
$link = "$desk\telefon.lnk"
$wasLink = "$desk\PoE2 VM Loot.lnk"
$house = '0,100 0,250 200,250 200,100 0,100|0,100 100,0 200,100'
$star = '100,0 160,190 0,70 200,70 40,190 100,0'

$seed = Join-Path $env:TEMP "$([guid]::NewGuid()).exe"
Copy-Item $exe $seed
[void][Reflection.Assembly]::LoadFrom($seed)
$houseCode = [VmLootApp.SketchKey]::ToCode([VmLootApp.Sketch[]]@([VmLootApp.Sketch]::Parse($house)))
$starCode = [VmLootApp.SketchKey]::ToCode([VmLootApp.Sketch[]]@([VmLootApp.Sketch]::Parse($star)))

$script:onDownload = $null
function Invoke-RestMethod($Uri, $Headers) { [pscustomobject]@{ sha = '0' * 40 } }
function Invoke-WebRequest($Uri, $OutFile, [switch]$UseBasicParsing) {
    Copy-Item (Join-Path $root ($Uri -replace '^.*?0{40}/', '')) $OutFile
    if ($script:onDownload) { & $script:onDownload $OutFile }
}

function Assert($Condition, [string]$Text) { if (-not $Condition) { throw $Text } }

function Install { Get-Content -Raw -Encoding UTF8 "$root\install.ps1" | Invoke-Expression }

function Stop-App {
    Get-Process telefon, PoE2-VM-Loot -ErrorAction SilentlyContinue | ForEach-Object { Stop-Process $_ -Force; $_.WaitForExit() }
    Start-Sleep -Milliseconds 500
}

function Save-Settings([string]$Folder, [int]$Best) {
    $config = New-Object VmLootApp.AppConfig
    $config.GameBest = $Best
    $config.Save("$Folder\settings.xml")
}

function Test-Embedded([string]$Drawing) {
    $result = powershell -NoProfile -Command "[void][Reflection.Assembly]::LoadFrom('$exe'); [VmLootApp.SketchKey]::Match([VmLootApp.SketchKey]::Embedded(), [VmLootApp.Sketch]::Parse('$Drawing')) -ge 0.85"
    Assert ($result -in 'True', 'False') "The embedded drawing was not read: $result"
    $result -eq 'True'
}

function Get-Hashes([string]$Folder) {
    ('settings.xml', 'key.bin', 'alarm.wav' | ForEach-Object { (Get-FileHash "$Folder\$_").Hash }) -join ' '
}

function Reset-ToOld {
    Stop-App
    $app, $data, $wasApp, $wasData, $link, $wasLink | Where-Object { Test-Path $_ } | Remove-Item -Recurse -Force
    New-Item -ItemType Directory $wasApp, $wasData | Out-Null
    Copy-Item $seed $wasExe
    foreach ($track in 'music.mp3', 'tension.mp3', 'happy.mp3') { Set-Content "$wasApp\$track" 'old track' }
    [IO.File]::WriteAllText("$wasApp\shared.key", $houseCode)
    Set-Content $wasLink 'old shortcut'
    Save-Settings $wasData 7
    [VmLootApp.SketchKey]::Save("$wasData\key.bin", [VmLootApp.Sketch[]]@([VmLootApp.Sketch]::Parse($house)))
    Set-Content "$wasData\alarm.wav" 'my alarm'
}

function Assert-OldIsIntact([string]$When) {
    foreach ($path in $wasExe, "$wasApp\music.mp3", "$wasApp\tension.mp3", "$wasApp\happy.mp3", "$wasApp\shared.key", $wasLink) { Assert (Test-Path $path) "${When}: $path is gone." }
    foreach ($path in $exe, "$app\new.exe", $data, $link) { Assert (-not (Test-Path $path)) "${When}: $path must not exist." }
}

Reset-ToOld
$before = Get-Hashes $wasData
Set-Content "$wasApp\notes.txt" 'not ours'
Start-Process $wasExe
Start-Sleep -Seconds 1
Install
Assert-OldIsIntact 'The old version is open'
Assert (-not (Test-Path $app)) 'Nothing may be downloaded while the old version is open.'
Write-Host 'PASS  the update waits until the old version is closed'

Stop-App
Install
Start-Sleep -Seconds 3
$title = (Get-Process telefon).MainWindowTitle
Assert ($title -eq 'telefon') "The updated version must ask for the drawing, its title is '$title'."
$written = (Get-Item $exe).LastWriteTimeUtc
Install
Assert ((Get-Item $exe).LastWriteTimeUtc -eq $written) 'The program was replaced while it was open.'
Write-Host 'PASS  the update waits until the new version is closed'

Stop-App
Assert ((Get-Hashes $data) -eq $before) 'The settings were not moved.'
Assert ((Get-Hashes $wasData) -eq $before) 'The backup of the settings has changed.'
Assert (Test-Embedded $house) 'The shared drawing was not moved.'
Assert (Test-Path $link) 'No new shortcut.'
Assert (-not (Test-Path $wasLink)) 'The old shortcut was left behind.'
Assert (((Get-ChildItem $wasApp -Force).Name -join ' ') -eq 'notes.txt') 'Only the file that is not ours must stay in the old folder.'
Write-Host 'PASS  everything is moved, the old version is removed, other files stay'

Remove-Item $data -Recurse -Force
Remove-Item "$wasApp\notes.txt"
Install
Stop-App
foreach ($name in 'key.bin', 'alarm.wav') { Assert (-not (Test-Path "$data\$name")) "The next update brought $name back." }
Assert (-not (Test-Path $wasApp)) 'The empty old folder was left behind.'
Write-Host 'PASS  deleted settings do not come back'

Reset-ToOld
Save-Settings $data 3
New-Item -ItemType Directory $app | Out-Null
[IO.File]::WriteAllText("$app\shared.key", $starCode)
$mine = (Get-FileHash "$data\settings.xml").Hash
Install
Stop-App
Assert ((Get-FileHash "$data\settings.xml").Hash -eq $mine) 'New settings were overwritten.'
Assert (-not (Test-Path "$data\key.bin")) 'Old data was mixed into the new settings.'
Assert ((Test-Embedded $star) -and -not (Test-Embedded $house)) 'The new shared drawing was overwritten.'
Write-Host 'PASS  new data is not overwritten'

Reset-ToOld
$script:onDownload = { param($File) if ($File -like '*App.cs') { Add-Content $File 'broken' } }
$failed = $false
try { Install } catch { $failed = $true }
Assert $failed 'A broken build must fail.'
Assert-OldIsIntact 'The build failed'
Write-Host 'PASS  the old version survives a failed build'

$script:onDownload = { param($File) if ($File -like '*app.manifest') { Start-Process $wasExe; Start-Sleep -Seconds 1 } }
Install
Assert (Get-Process PoE2-VM-Loot -ErrorAction SilentlyContinue) 'The old version was not open.'
Assert-OldIsIntact 'The old version was opened during the update'
Write-Host 'PASS  the old version survives being opened during the update'

Stop-App
$script:onDownload = $null
$env:LOOT_KEY = $starCode
Install
Stop-App
Assert ((Get-Hashes $data) -eq (Get-Hashes $wasData)) 'The settings were not moved after the retries.'
Assert ((Test-Embedded $star) -and -not (Test-Embedded $house)) 'The given drawing must win over the old one.'
Assert (-not (Test-Path $wasApp)) 'The old version was left behind after the retries.'
Write-Host 'PASS  the retry works and the given drawing wins'
