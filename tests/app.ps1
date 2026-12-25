param([string]$Exe, [string]$Out)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$assembly = [Reflection.Assembly]::LoadFrom($Exe)
$temp = Join-Path $env:TEMP ([guid]::NewGuid())

function Save-Form($Form, [string]$Name, [int]$Seconds) {
    $Form.Show()
    $end = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $end) { [Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 20 }
    $bitmap = New-Object Drawing.Bitmap $Form.Width, $Form.Height
    $Form.DrawToBitmap($bitmap, (New-Object Drawing.Rectangle 0, 0, $Form.Width, $Form.Height))
    $bitmap.Save((Join-Path $Out "$Name.png"))
}

$sketch = [TelefonApp.Sketch]::Parse('0,100 0,250 200,250 200,100 0,100|0,100 100,0 200,100')
$other = [TelefonApp.Sketch]::Parse('100,0 160,190 0,70 200,70 40,190 100,0')
$key = "$temp\key.bin"
[TelefonApp.SketchKey]::Save($key, [TelefonApp.Sketch[]]@($sketch))
$samples = [TelefonApp.SketchKey]::Load($key)
if ([TelefonApp.SketchKey]::Match($samples, $sketch) -lt 0.85) { throw 'The right drawing is rejected.' }
if ([TelefonApp.SketchKey]::Match($samples, $other) -ge 0.85) { throw 'A wrong drawing is accepted.' }

$lock = New-Object TelefonApp.LockForm($key, $samples)
Save-Form $lock 'lock' 1
$scream = New-Object TelefonApp.Scream(, [Drawing.Rectangle[]]@([Windows.Forms.Screen]::PrimaryScreen.Bounds))
$watch = [Diagnostics.Stopwatch]::StartNew()
$scream.Play($lock)
if ($watch.Elapsed.TotalSeconds -lt 2 -or $watch.Elapsed.TotalSeconds -gt 8) { throw "The scream took $($watch.Elapsed.TotalSeconds) s." }
$lock.Close()
$plant = New-Object TelefonApp.PlantForm(40)
[void]$plant.GetType().GetMethod('Pull', [Reflection.BindingFlags]'NonPublic,Instance').Invoke($plant, @())
Save-Form $plant 'plant' 1
[void]$plant.GetType().GetMethod('Pull', [Reflection.BindingFlags]'NonPublic,Instance').Invoke($plant, @())
if ($plant.Value -ne 44) { throw "One cycle gave $($plant.Value - 40)%." }
$plant.Close()
$game = New-Object TelefonApp.GameForm($true, $false, 0)
Save-Form $game 'game' 2
[void]$game.GetType().GetMethod('Begin', [Reflection.BindingFlags]'NonPublic,Instance').Invoke($game, @())
Save-Form $game 'play' 1
$game.Close()

try { Set-DisplayResolution -Width 1920 -Height 1080 -Force } catch { Write-Host "Resolution: $($_.Exception.Message)" }
Start-Sleep -Seconds 1
Write-Host "Screen: $([Windows.Forms.Screen]::PrimaryScreen.WorkingArea)"
foreach ($scale in 1, 1.5) {
    $main = New-Object TelefonApp.MainForm("$temp\settings.xml")
    if ($scale -ne 1) {
        $main.Font = New-Object Drawing.Font('Segoe UI', (9.75 * $scale))
        $main.AutoScaleDimensions = New-Object Drawing.SizeF((96 / $scale), (96 / $scale))
    }
    Save-Form $main "main-$scale" 2
    $list = $main.GetType().GetField('_list', [Reflection.BindingFlags]'NonPublic,Instance').GetValue($main)
    Write-Host "Scale ${scale}: form $($main.Size), list height $($list.Height)"
    if ($list.Height -lt 90 * $scale) { throw 'The VM list is too small.' }
    $main.Close()
}
if (-not (Test-Path "$temp\settings.xml")) { throw 'Settings were not saved.' }
Remove-Item $temp -Recurse
$music = [TelefonApp.Music]::Play((Join-Path (Split-Path $Exe) 'music.mp3'))
Write-Host "Music: $(if ($music) { $music } else { 'playing' })"
[TelefonApp.Music]::Stop()
Write-Host 'app: all checks passed'
