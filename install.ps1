$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

$repo = 'yoshintame/telefon'
$dir = Join-Path $env:LOCALAPPDATA 'telefon'
$exe = Join-Path $dir 'telefon.exe'
$src = Join-Path $dir 'src'
$config = Join-Path $env:APPDATA 'telefon'

$isOurs = {
    param($File)
    try {
        if ((Get-Item $File -ErrorAction Stop).Length -gt 20MB) { return $false }
        $body = [IO.File]::ReadAllText($File, [Text.Encoding]::ASCII)
        -not ('AppConfig', 'HoldMin', 'StaggerMin', 'GapMin' | Where-Object { -not $body.Contains($_) })
    }
    catch { $false }
}
$previous = @(@(
    Get-ChildItem $env:LOCALAPPDATA -Directory -ErrorAction SilentlyContinue | Where-Object { & $isOurs (Join-Path $_.FullName "$($_.Name).exe") }
    Get-ChildItem $env:APPDATA -Directory -ErrorAction SilentlyContinue | Where-Object { & $isOurs (Join-Path $_.FullName 'settings.xml') }
) | ForEach-Object { $_.Name } | Where-Object { $_ -ne 'telefon' } | Sort-Object -Unique)

$isOpen = {
    if (Get-Process -Name (@('telefon') + $previous) -ErrorAction SilentlyContinue) {
        Write-Host 'Программа сейчас открыта. Закройте её и запустите команду ещё раз.' -ForegroundColor Yellow
        $true
    }
}
if (& $isOpen) { return }

$ref = if ($env:TELEFON_REF) { $env:TELEFON_REF } else { 'main' }
$sha = (Invoke-RestMethod "https://api.github.com/repos/$repo/commits/$ref" -Headers @{ 'User-Agent' = 'installer' }).sha
$short = $sha.Substring(0, 7)
Write-Host "Скачиваю версию $short..."
New-Item -ItemType Directory -Force $src | Out-Null
foreach ($file in 'telefon.ps1', 'src/App.cs', 'src/Lock.cs', 'src/Skin.cs', 'src/Music.cs', 'src/Game.cs', 'src/Power.cs', 'src/Alarm.cs', 'src/Remote.cs', 'src/Pin.cs', 'src/app.manifest', 'assets/scream.png', 'assets/music.mp3', 'assets/tension.mp3', 'assets/happy.mp3') {
    for ($try = 1; ; $try++) {
        try {
            Invoke-WebRequest "https://raw.githubusercontent.com/$repo/$sha/$file" -OutFile (Join-Path $src (Split-Path $file -Leaf)) -UseBasicParsing
            break
        }
        catch {
            if ($try -ge 4) { throw "Не удалось скачать ${file}: $($_.Exception.Message)" }
            Start-Sleep -Seconds (2 * $try)
        }
    }
}

$text = [IO.File]::ReadAllText((Join-Path $src 'telefon.ps1'))
$match = [regex]::Match($text, "(?s)\`$source = @'\r?\n(.*?)\r?\n'@")
if (-not $match.Success) { throw 'Не найден код движка в telefon.ps1.' }
$utf8 = New-Object Text.UTF8Encoding($true)
[IO.File]::WriteAllText((Join-Path $src 'Engine.cs'), $match.Groups[1].Value, $utf8)
[IO.File]::WriteAllText((Join-Path $src 'Version.cs'), "[assembly: System.Reflection.AssemblyInformationalVersion(`"$short`")]", $utf8)

$shared = Join-Path $dir 'shared.key'
foreach ($name in $previous) {
    $from = Join-Path $env:LOCALAPPDATA "$name\shared.key"
    if ((Test-Path $from) -and -not (Test-Path $shared)) { Copy-Item $from $shared }
}
if ($env:TELEFON_KEY) {
    if ($env:TELEFON_KEY -notmatch '^[A-Za-z0-9+/]+=*$') { throw 'Команда скопирована не полностью. Попросите прислать её ещё раз.' }
    [IO.File]::WriteAllText($shared, $env:TELEFON_KEY)
    $env:TELEFON_KEY = $null
}
$extra = @()
if (Test-Path $shared) { $extra += "/resource:$shared,shared.key" }

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw 'Не найден .NET Framework 4.' }
$cim = Get-ChildItem (Join-Path $env:WINDIR 'Microsoft.NET\assembly\GAC_MSIL\Microsoft.Management.Infrastructure') -Recurse -Filter 'Microsoft.Management.Infrastructure.dll' | Select-Object -First 1
if (-not $cim) { throw 'Не найдена библиотека Microsoft.Management.Infrastructure.' }

Write-Host 'Собираю...'
$new = Join-Path $dir 'new.exe'
$out = & $csc /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 $extra "/out:$new" "/win32manifest:$(Join-Path $src 'app.manifest')" `
    /r:System.dll /r:System.Core.dll /r:System.Xml.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Security.dll "/resource:$(Join-Path $src 'scream.png'),scream.png" "/r:$($cim.FullName)" `
    (Join-Path $src 'Engine.cs') (Join-Path $src 'App.cs') (Join-Path $src 'Lock.cs') (Join-Path $src 'Skin.cs') (Join-Path $src 'Music.cs') (Join-Path $src 'Game.cs') (Join-Path $src 'Power.cs') (Join-Path $src 'Alarm.cs') (Join-Path $src 'Remote.cs') (Join-Path $src 'Pin.cs') (Join-Path $src 'Version.cs')
if ($LASTEXITCODE -ne 0) { $out | Write-Host; throw 'Сборка не удалась. Пришлите текст выше.' }
if (& $isOpen) {
    Remove-Item $new, $src -Recurse -Force
    return
}
Move-Item $new $exe -Force
foreach ($track in 'music.mp3', 'tension.mp3', 'happy.mp3') { Move-Item (Join-Path $src $track) (Join-Path $dir $track) -Force }
Remove-Item $src -Recurse -Force

foreach ($name in $previous) {
    $from = Join-Path $env:APPDATA $name
    if (-not (Test-Path $from)) { continue }
    New-Item -ItemType Directory -Force $config | Out-Null
    $files = @('settings.xml', 'key.bin')
    if (-not (Get-ChildItem $config -Filter 'alarm.*')) { $files += 'alarm.mp3', 'alarm.wav' }
    foreach ($file in $files) {
        if ((Test-Path (Join-Path $from $file)) -and -not (Test-Path (Join-Path $config $file))) { Copy-Item (Join-Path $from $file) $config }
    }
    Write-Host 'Настройки прежней версии перенесены.'
}

$desktop = [Environment]::GetFolderPath('Desktop')
$shell = New-Object -ComObject WScript.Shell
$link = $shell.CreateShortcut((Join-Path $desktop 'telefon.lnk'))
$link.TargetPath = $exe
$link.WorkingDirectory = $dir
$link.Save()

foreach ($name in $previous) {
    $oldDir = Join-Path $env:LOCALAPPDATA $name
    $oldConfig = Join-Path $env:APPDATA $name
    $oldExe = Join-Path $oldDir "$name.exe"
    $old = @(Get-ChildItem $desktop -Filter '*.lnk' | Where-Object { $shell.CreateShortcut($_.FullName).TargetPath -eq $oldExe } | ForEach-Object { $_.FullName })
    $old += "$name.exe", 'new.exe', 'music.mp3', 'tension.mp3', 'happy.mp3', 'shared.key', 'src' | ForEach-Object { Join-Path $oldDir $_ }
    $old += 'settings.xml', 'settings.xml.tmp', 'key.bin', 'alarm.mp3', 'alarm.wav', 'alarm.new', 'remote' | ForEach-Object { Join-Path $oldConfig $_ }
    $old | Where-Object { Test-Path $_ } | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
    foreach ($folder in $oldDir, $oldConfig) {
        if (-not (Test-Path $folder)) { continue }
        if (Get-ChildItem $folder -Force) { Write-Host "В старой папке остались файлы: $folder" -ForegroundColor Yellow }
        else { Remove-Item $folder }
    }
}

Write-Host "Готово, версия $short. Ярлык «telefon» на рабочем столе." -ForegroundColor Green
Start-Process $exe
