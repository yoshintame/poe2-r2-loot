$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$app = "$env:LOCALAPPDATA\telefon"
$data = "$env:APPDATA\telefon"
$exe = "$app\telefon.exe"
$wasApp = "$env:LOCALAPPDATA\former-name"
$wasData = "$env:APPDATA\former-name"
$wasExe = "$wasApp\former-name.exe"
$otherApp = "$env:LOCALAPPDATA\other-app"
$otherData = "$env:APPDATA\other-app"
$desk = [Environment]::GetFolderPath('Desktop')
$link = "$desk\telefon.lnk"
$wasLink = "$desk\Former Name.lnk"
$otherLink = "$desk\Other.lnk"
$house = '0,100 0,250 200,250 200,100 0,100|0,100 100,0 200,100'
$star = '100,0 160,190 0,70 200,70 40,190 100,0'

$seed = Join-Path $env:TEMP "$([guid]::NewGuid()).exe"
Copy-Item $exe $seed
[void][Reflection.Assembly]::LoadFrom($seed)
$houseCode = [TelefonApp.SketchKey]::ToCode([TelefonApp.Sketch[]]@([TelefonApp.Sketch]::Parse($house)))
$starCode = [TelefonApp.SketchKey]::ToCode([TelefonApp.Sketch[]]@([TelefonApp.Sketch]::Parse($star)))

$script:onDownload = $null
function Invoke-RestMethod($Uri, $Headers) { [pscustomobject]@{ sha = '0' * 40 } }
function Invoke-WebRequest($Uri, $OutFile, [switch]$UseBasicParsing) {
    Copy-Item (Join-Path $root ($Uri -replace '^.*?0{40}/', '')) $OutFile
    if ($script:onDownload) { & $script:onDownload $OutFile }
}

function Assert($Condition, [string]$Text) { if (-not $Condition) { throw $Text } }

function Install { Get-Content -Raw -Encoding UTF8 "$root\install.ps1" | Invoke-Expression }

function Stop-App {
    Get-Process telefon, former-name -ErrorAction SilentlyContinue | ForEach-Object { Stop-Process $_ -Force; $_.WaitForExit() }
    Start-Sleep -Milliseconds 500
}

function Save-Settings([string]$Folder, [int]$Best) {
    $config = New-Object TelefonApp.AppConfig
    $config.GameBest = $Best
    $config.Save("$Folder\settings.xml")
}

function Test-Embedded([string]$Drawing) {
    $result = powershell -NoProfile -Command "[void][Reflection.Assembly]::LoadFrom('$exe'); [TelefonApp.SketchKey]::Match([TelefonApp.SketchKey]::Embedded(), [TelefonApp.Sketch]::Parse('$Drawing')) -ge 0.85"
    Assert ($result -in 'True', 'False') "The embedded drawing was not read: $result"
    $result -eq 'True'
}

function New-Shortcut([string]$Path, [string]$Target) {
    $shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut($Path)
    $shortcut.TargetPath = $Target
    $shortcut.Save()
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
    New-Shortcut $wasLink $wasExe
    Save-Settings $wasData 7
    [TelefonApp.SketchKey]::Save("$wasData\key.bin", [TelefonApp.Sketch[]]@([TelefonApp.Sketch]::Parse($house)))
    Set-Content "$wasData\alarm.wav" 'my alarm'
}

function Assert-OldIsIntact([string]$When) {
    foreach ($path in $wasExe, "$wasApp\music.mp3", "$wasApp\tension.mp3", "$wasApp\happy.mp3", "$wasApp\shared.key", $wasLink) { Assert (Test-Path $path) "${When}: $path is gone." }
    Assert ((Get-Hashes $wasData) -eq $before) "${When}: the old settings have changed."
    foreach ($path in $exe, "$app\new.exe", $data, $link) { Assert (-not (Test-Path $path)) "${When}: $path must not exist." }
}

Reset-ToOld
$before = Get-Hashes $wasData
Set-Content "$wasApp\notes.txt" 'not ours'
New-Item -ItemType Directory $otherApp, $otherData | Out-Null
Copy-Item "$env:WINDIR\System32\where.exe" "$otherApp\other-app.exe"
Set-Content "$otherData\settings.xml" '<AppConfig><HoldMin>1</HoldMin></AppConfig>'
New-Shortcut $otherLink "$otherApp\other-app.exe"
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
Assert (-not (Test-Path $wasData)) 'The old settings were left behind.'
Assert (Test-Embedded $house) 'The shared drawing was not moved.'
Assert (Test-Path $link) 'No new shortcut.'
Assert (-not (Test-Path $wasLink)) 'The old shortcut was left behind.'
Assert (((Get-ChildItem $wasApp -Force).Name -join ' ') -eq 'notes.txt') 'Only the file that is not ours must stay in the old folder.'
foreach ($path in "$otherApp\other-app.exe", "$otherData\settings.xml", $otherLink) { Assert (Test-Path $path) "$path belongs to another program and must stay." }
Write-Host 'PASS  everything is moved, the old version is removed, other files stay'

Remove-Item $data -Recurse -Force
Install
Stop-App
foreach ($name in 'key.bin', 'alarm.wav') { Assert (-not (Test-Path "$data\$name")) "The next update brought $name back." }
Write-Host 'PASS  deleted settings do not come back'

Reset-ToOld
Save-Settings $data 3
New-Item -ItemType Directory $app | Out-Null
[IO.File]::WriteAllText("$app\shared.key", $starCode)
Set-Content "$data\alarm.mp3" 'new alarm'
$mine = (Get-FileHash "$data\settings.xml").Hash
Install
Stop-App
Assert ((Get-FileHash "$data\settings.xml").Hash -eq $mine) 'New settings were overwritten.'
Assert (Test-Path "$data\key.bin") 'The missing drawing was not moved.'
Assert (((Get-ChildItem $data -Filter 'alarm.*').Name -join ' ') -eq 'alarm.mp3') 'The new alarm sound must win over the old one.'
Assert (-not ((Test-Path $wasApp) -or (Test-Path $wasData))) 'The old folders were left behind.'
Assert ((Test-Embedded $star) -and -not (Test-Embedded $house)) 'The new shared drawing was overwritten.'
Write-Host 'PASS  new data is not overwritten, missing data is added'

Reset-ToOld
$before = Get-Hashes $wasData
Remove-Item $wasApp, $wasLink -Recurse -Force
Install
Stop-App
Assert ((Get-Hashes $data) -eq $before) 'Settings without a program were not moved.'
Assert (-not (Test-Path $wasData)) 'Settings without a program were left behind.'
Write-Host 'PASS  settings left without a program are moved and removed'

Reset-ToOld
$before = Get-Hashes $wasData
$script:onDownload = { param($File) if ($File -like '*App.cs') { Add-Content $File 'broken' } }
$failed = $false
try { Install } catch { $failed = $true }
Assert $failed 'A broken build must fail.'
Assert-OldIsIntact 'The build failed'
Write-Host 'PASS  the old version survives a failed build'

$script:onDownload = { param($File) if ($File -like '*app.manifest') { Start-Process $wasExe; Start-Sleep -Seconds 1 } }
Install
Assert (Get-Process former-name -ErrorAction SilentlyContinue) 'The old version was not open.'
Assert-OldIsIntact 'The old version was opened during the update'
Write-Host 'PASS  the old version survives being opened during the update'

Stop-App
$script:onDownload = $null
$env:TELEFON_KEY = $starCode
Install
Stop-App
Assert ((Get-Hashes $data) -eq $before) 'The settings were not moved after the retries.'
Assert ((Test-Embedded $star) -and -not (Test-Embedded $house)) 'The given drawing must win over the old one.'
Assert (-not ((Test-Path $wasApp) -or (Test-Path $wasData) -or (Test-Path $wasLink))) 'The old version was left behind after the retries.'
Write-Host 'PASS  the retry works and the given drawing wins'
