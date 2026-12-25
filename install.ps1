$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

$repo = 'yoshintame/telefon'
$dir = Join-Path $env:LOCALAPPDATA 'telefon'
$exe = Join-Path $dir 'telefon.exe'
$src = Join-Path $dir 'src'
$config = Join-Path $env:APPDATA 'telefon'
$oldDir = Join-Path $env:LOCALAPPDATA 'PoE2-VM-Loot'
$oldConfig = Join-Path $env:APPDATA 'PoE2-VM-Loot'

$isOpen = {
    if (Get-Process -Name 'telefon', 'PoE2-VM-Loot' -ErrorAction SilentlyContinue) {
        Write-Host 'Программа сейчас открыта. Закройте её и запустите команду ещё раз.' -ForegroundColor Yellow
        $true
    }
}
if (& $isOpen) { return }

$ref = if ($env:LOOT_REF) { $env:LOOT_REF } else { 'main' }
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
$oldShared = Join-Path $oldDir 'shared.key'
if ((Test-Path $oldShared) -and -not (Test-Path $shared)) { Copy-Item $oldShared $shared }
if ($env:LOOT_KEY) {
    if ($env:LOOT_KEY -notmatch '^[A-Za-z0-9+/]+=*$') { throw 'Команда скопирована не полностью. Попросите прислать её ещё раз.' }
    [IO.File]::WriteAllText($shared, $env:LOOT_KEY)
    $env:LOOT_KEY = $null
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

$moved = Join-Path $oldConfig 'moved-to-telefon'
if ((Test-Path $oldConfig) -and -not (Test-Path $moved)) {
    if (-not (Test-Path $config)) {
        $copy = "$config.new"
        if (Test-Path $copy) { Remove-Item $copy -Recurse -Force }
        Copy-Item $oldConfig $copy -Recurse
        Move-Item $copy $config
        Write-Host 'Настройки перенесены из PoE2 VM Loot.'
    }
    New-Item -ItemType File $moved | Out-Null
}

$desktop = [Environment]::GetFolderPath('Desktop')
$link = (New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path $desktop 'telefon.lnk'))
$link.TargetPath = $exe
$link.WorkingDirectory = $dir
$link.Save()

$old = @('PoE2-VM-Loot.exe', 'new.exe', 'music.mp3', 'tension.mp3', 'happy.mp3', 'shared.key', 'src' | ForEach-Object { Join-Path $oldDir $_ }) + (Join-Path $desktop 'PoE2 VM Loot.lnk')
$old | Where-Object { Test-Path $_ } | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
if ((Test-Path $oldDir) -and -not (Get-ChildItem $oldDir -Force)) { Remove-Item $oldDir }
if ($old | Where-Object { Test-Path $_ }) { Write-Host "Старая версия удалена не полностью: $oldDir" -ForegroundColor Yellow }

Write-Host "Готово, версия $short. Ярлык «telefon» на рабочем столе." -ForegroundColor Green
Start-Process $exe
