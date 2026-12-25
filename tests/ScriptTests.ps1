param([string]$Script, [string]$Assembly)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
$script:passed = 0
$script:failed = 0

function Test-Case([string]$Name, [scriptblock]$Body) {
    try { & $Body; $script:passed++; Write-Host "PASS  $Name" }
    catch { $script:failed++; Write-Host "FAIL  ${Name}: $($_.Exception.Message)" }
}
function Assert-True($Condition, [string]$Text) { if (-not $Condition) { throw $Text } }
function Assert-Throws([scriptblock]$Body, [string]$Pattern) {
    try { & $Body | Out-Null } catch { Assert-True ($_.Exception.Message -match $Pattern) "unexpected error: $($_.Exception.Message)"; return }
    throw "no error, expected: $Pattern"
}

[void][Reflection.Assembly]::LoadFrom($Assembly)
$guard = [TelefonV1.CloseGuard].GetField('_handler', [Reflection.BindingFlags]'NonPublic,Static')
$guard.SetValue($null, [Management.Automation.LanguagePrimitives]::ConvertTo({ param($t) $false }, $guard.FieldType))

$text = [IO.File]::ReadAllText($Script)
$tokens = $null; $parseErrors = $null
$ast = [Management.Automation.Language.Parser]::ParseInput($text, [ref]$tokens, [ref]$parseErrors)
$functions = $ast.FindAll({ param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] }, $false)
foreach ($f in $functions) {
    . ([scriptblock]::Create($f.Extent.Text.Replace('[TelefonV1.Native]::ForegroundProcess()', "'stub'")))
}

$KeyCode = 0x39; $HoldMinMs = 100; $HoldMaxMs = 200
$global:answers = New-Object System.Collections.Queue
$global:output = New-Object System.Collections.ArrayList
function Read-Host { if ($global:answers.Count -eq 0) { throw 'no more answers' }; $global:answers.Dequeue() }
function Write-Host($Object, $ForegroundColor) {
    if ("$Object" -match '^(PASS|FAIL|script:)') { [Console]::WriteLine($Object) } else { [void]$global:output.Add("$Object") }
}
function Set-Answers { $global:answers.Clear(); foreach ($a in $args) { $global:answers.Enqueue($a) } }
function Get-Output { $global:output -join "`n" }

function New-Machine([string]$Name, [bool]$Running = $true) {
    $id = [guid]::NewGuid().ToString().ToUpperInvariant()
    [pscustomobject]@{ Name = $Name; Id = $id; Running = $Running; Fake = [FakeHyperV.HostState]::Add($id) }
}
$vm1 = New-Machine 'vm1'; $vm2 = New-Machine 'vm2'; $vm3 = New-Machine 'vm3'; $off = New-Machine 'off' $false
$all = @($vm1, $off, $vm2, $vm3)
function Join-Name($Items) { @($Items | ForEach-Object { $_.Name }) -join ',' }

Test-Case 'script parses without errors' { Assert-True ($parseErrors.Count -eq 0) ($parseErrors -join '; ') }
Test-Case 'file has BOM and only CRLF line endings' {
    $bytes = [IO.File]::ReadAllBytes($Script)
    Assert-True ($bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF) 'no BOM'
    Assert-True (-not [regex]::IsMatch($text, "(?<!`r)`n")) 'bare LF found'
}

Test-Case 'Select-Machine: names in different case give one VM' {
    Assert-True ((Join-Name (Select-Machine $all 'vm1,VM1' $false)) -eq 'vm1') 'duplicate worker'
    Assert-True ((Join-Name (Select-Machine $all @('vm2', 'VM1,vm1', 'Vm2') $false)) -eq 'vm2,vm1') 'order or duplicates'
}
Test-Case 'Select-Machine: duplicate names count as one VM for -Test' {
    Assert-True ((Join-Name (Select-Machine $all 'vm1,VM1' $true)) -eq 'vm1') 'rejected'
    Assert-Throws { Select-Machine $all 'vm1,vm2' $true } 'ровно одну'
}
Test-Case 'Select-Machine: menu input 1,01 gives one VM' {
    Set-Answers '1,01'
    Assert-True ((Join-Name (Select-Machine $all $null $false)) -eq 'vm1') 'duplicate worker'
    Set-Answers '2 02,1,002'
    Assert-True ((Join-Name (Select-Machine $all $null $false)) -eq 'vm2,vm1') 'order or duplicates'
}
Test-Case 'Select-Machine: menu for -Test accepts 1,01 and asks again on 1,2' {
    Set-Answers '1,2' '1,01'
    Assert-True ((Join-Name (Select-Machine $all $null $true)) -eq 'vm1') 'wrong pick'
    Assert-True ($global:answers.Count -eq 0) 'first answer was accepted'
}
Test-Case 'Select-Machine: unknown and stopped VMs still stop a normal start' {
    Assert-Throws { Select-Machine $all 'vm1,nope' $false } 'не найдена'
    Assert-Throws { Select-Machine $all 'vm1,off' $false } 'не запущена'
}

function Get-CimInstance {
    foreach ($m in $all) { [pscustomobject]@{ Name = $m.Id; ElementName = $m.Name; EnabledState = $(if ($m.Running) { 2 } else { 3 }) } }
}
$patched = $text.Replace("if (`$PSVersionTable.PSEdition -ne 'Desktop') {", 'if ($false) {')
$patched = [regex]::Replace($patched, '(?m)^\s+\$identity = New-Object .*$', '')
$patched = $patched.Replace('if (-not $identity.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {', 'if ($false) {')
$copy = Join-Path ([IO.Path]::GetDirectoryName($Assembly)) 'patched.ps1'
[IO.File]::WriteAllText($copy, $patched, (New-Object Text.UTF8Encoding($true)))

function Invoke-Release([string]$Names, [scriptblock]$Setup) {
    foreach ($m in $all) {
        $m.Fake.Releases = 0; $m.Fake.ReleaseCode = 0; $m.Fake.Down = $true
        $m.Fake.NoKeyboard = $false; $m.Fake.ReleaseThrows = $false
    }
    if ($Setup) { & $Setup }
    $global:output.Clear()
    $global:LASTEXITCODE = 0
    if ($Names) { & $copy -ReleaseOnly -VMName $Names | Out-Null } else { & $copy -ReleaseOnly | Out-Null }
    $LASTEXITCODE
}

Test-Case '-ReleaseOnly: all released, exit 0' {
    $code = Invoke-Release 'vm1,vm2,VM1' {}
    Assert-True ($code -eq 0) "exit $code"
    Assert-True ($vm1.Fake.Releases -eq 1 -and $vm2.Fake.Releases -eq 1 -and $vm3.Fake.Releases -eq 0) 'wrong targets'
}
Test-Case '-ReleaseOnly: stopped VM is reported and skipped, exit 0' {
    $code = Invoke-Release 'off,vm1' {}
    Assert-True ($vm1.Fake.Releases -eq 1 -and $off.Fake.Releases -eq 0) 'vm1 was not released'
    Assert-True ($code -eq 0) "exit $code"
    Assert-True ((Get-Output) -match 'off: ВМ не запущена') 'not reported'
}
Test-Case '-ReleaseOnly: unknown name does not block the others, exit 1' {
    $code = Invoke-Release 'nope,vm1' {}
    Assert-True ($vm1.Fake.Releases -eq 1) 'vm1 was not released'
    Assert-True ($code -eq 1) "exit $code"
    Assert-True ((Get-Output) -match 'не найдены: nope') 'not reported'
}
Test-Case '-ReleaseOnly: keyboard query failure does not block the others, exit 1' {
    $code = Invoke-Release 'vm1,vm2,vm3' { $vm1.Fake.NoKeyboard = $true; $vm2.Fake.ReleaseThrows = $true }
    Assert-True ($vm3.Fake.Releases -eq 1) 'vm3 was not released'
    Assert-True ($code -eq 1) "exit $code"
    Assert-True ((Get-Output) -match 'Не подтверждено отпускание клавиши: vm1, vm2\.') 'failures are not listed'
}
Test-Case '-ReleaseOnly: nonzero ReleaseKey code gives exit 1' {
    $code = Invoke-Release 'vm1,vm2' { $vm1.Fake.ReleaseCode = 32775 }
    Assert-True ($code -eq 1) "exit $code"
    Assert-True ($vm2.Fake.Releases -eq 1) 'vm2 was not released'
    Assert-True ((Get-Output) -match 'vm1: .*32775') 'code is not shown'
}
Test-Case '-ReleaseOnly: menu selection works' {
    Set-Answers '1,01,3'
    $code = Invoke-Release '' {}
    Assert-True ($code -eq 0) "exit $code"
    Assert-True ($vm1.Fake.Releases -eq 1 -and $vm2.Fake.Releases -eq 0 -and $vm3.Fake.Releases -eq 1) 'wrong targets'
}

function New-Monitor([int]$EmergencyAfterMs = -1) {
    $m = [pscustomobject]@{ Clock = [Diagnostics.Stopwatch]::StartNew(); After = $EmergencyAfterMs }
    $m | Add-Member ScriptProperty Emergency { $this.After -ge 0 -and $this.Clock.ElapsedMilliseconds -ge $this.After }
    $m
}
function Reset-Vm($Machine) {
    $f = $Machine.Fake
    $f.Down = $false; $f.Presses = 0; $f.Releases = 0; $f.ReleaseCode = 0; $f.StateCode = 0; $f.NoKeyState = $false; $f.NoKeyboard = $false; $f.ReleaseThrows = $false
    $f.ReleaseFailures = 0; $f.ReleaseIgnored = 0; $f.PressIgnored = 0
}

Test-Case '-Test: five confirmed presses' {
    Reset-Vm $vm1
    Set-Answers '' 'д'
    Test-KeyboardApi $vm1 (New-Monitor)
    Assert-True ($vm1.Fake.Presses -eq 5 -and -not $vm1.Fake.Down) "presses $($vm1.Fake.Presses)"
}
Test-Case '-Test: emergency stop ends the hold at once' {
    Reset-Vm $vm1
    Set-Answers ''
    $HoldMinMs = 2000; $HoldMaxMs = 2000
    $sw = [Diagnostics.Stopwatch]::StartNew()
    Assert-Throws { Test-KeyboardApi $vm1 (New-Monitor 300) } 'Аварийная остановка'
    Assert-True ($sw.ElapsedMilliseconds -lt 700) "took $($sw.ElapsedMilliseconds) ms"
    Assert-True ($vm1.Fake.Presses -eq 1 -and -not $vm1.Fake.Down) 'key stayed down'
}
Test-Case '-Test: missing keyState is not a confirmation' {
    Reset-Vm $vm1
    $vm1.Fake.NoKeyState = $true
    Set-Answers '' 'д'
    Assert-Throws { Test-KeyboardApi $vm1 (New-Monitor) } 'keyState'
    Assert-True (-not $vm1.Fake.Down) 'key stayed down'
}
Test-Case '-Test: ReleaseKey that never succeeds stops the test after one press' {
    Reset-Vm $vm1
    $vm1.Fake.ReleaseCode = 32775
    Set-Answers '' 'д'
    Assert-Throws { Test-KeyboardApi $vm1 (New-Monitor) } "vm1.*32775.*-ReleaseOnly"
    Assert-True ($vm1.Fake.Presses -eq 1) "presses $($vm1.Fake.Presses)"
    Assert-True ($vm1.Fake.Releases -ge 3) "releases $($vm1.Fake.Releases)"
}
Test-Case '-Test: ReleaseKey that throws names the VM and -ReleaseOnly' {
    Reset-Vm $vm1
    $vm1.Fake.ReleaseThrows = $true
    Set-Answers '' 'д'
    Assert-Throws { Test-KeyboardApi $vm1 (New-Monitor) } "vm1.*fake release failure.*-ReleaseOnly"
    Assert-True ($vm1.Fake.Presses -eq 1) "presses $($vm1.Fake.Presses)"
    Assert-True ($vm1.Fake.Releases -ge 3) "releases $($vm1.Fake.Releases)"
}
Test-Case '-Test: key reported down after ReleaseKey=0 stops the test' {
    Reset-Vm $vm1
    $vm1.Fake.ReleaseIgnored = 1000
    Set-Answers '' 'д'
    Assert-Throws { Test-KeyboardApi $vm1 (New-Monitor) } "vm1.*-ReleaseOnly"
    Assert-True ($vm1.Fake.Presses -eq 1) "presses $($vm1.Fake.Presses)"
}
Test-Case '-Test: one failed release is retried and nothing is pressed after it' {
    foreach ($field in 'ReleaseFailures', 'ReleaseIgnored') {
        Reset-Vm $vm1
        $vm1.Fake.$field = 1
        Set-Answers '' 'д'
        $message = ''
        try { Test-KeyboardApi $vm1 (New-Monitor) } catch { $message = $_.Exception.Message }
        Assert-True ($message -match 'тест остановлен' -and $message -notmatch 'ReleaseOnly') "${field}: message '$message'"
        Assert-True ($vm1.Fake.Presses -eq 1 -and -not $vm1.Fake.Down) "${field}: presses $($vm1.Fake.Presses), down $($vm1.Fake.Down)"
    }
}
Test-Case '-Test: emergency stop retries a failing release' {
    Reset-Vm $vm1
    $vm1.Fake.ReleaseFailures = 2
    Set-Answers ''
    $HoldMinMs = 2000; $HoldMaxMs = 2000
    Assert-Throws { Test-KeyboardApi $vm1 (New-Monitor 300) } '^Аварийная остановка\.$'
    Assert-True ($vm1.Fake.Presses -eq 1 -and -not $vm1.Fake.Down) 'key stayed down'
}
Test-Case '-Test: emergency stop with a stuck key names the VM and -ReleaseOnly' {
    Reset-Vm $vm1
    $vm1.Fake.ReleaseCode = 32775
    Set-Answers ''
    Assert-Throws { Test-KeyboardApi $vm1 (New-Monitor 50) } 'Аварийная остановка.*vm1.*-ReleaseOnly'
}
Test-Case '-Test: unobserved press with a confirmed key-up does not stop the test' {
    Reset-Vm $vm1
    $vm1.Fake.PressIgnored = 1
    Set-Answers '' 'д'
    Assert-Throws { Test-KeyboardApi $vm1 (New-Monitor) } 'только 4 нажатий из 5'
    Assert-True ($vm1.Fake.Presses -eq 5) "presses $($vm1.Fake.Presses)"
}
Test-Case '-Test: Ctrl+C retries the release and reports a stuck key' {
    foreach ($failures in 2, 1000) {
        Reset-Vm $vm1
        $vm1.Fake.ReleaseFailures = $failures
        $lines = [Collections.ArrayList]::Synchronized((New-Object Collections.ArrayList))
        $shell = [PowerShell]::Create()
        try {
            [void]$shell.AddScript({
                param($Source, $Machine, $Lines)
                $ErrorActionPreference = 'Stop'
                Set-StrictMode -Version 2.0
                . ([scriptblock]::Create($Source))
                function Read-Host { '' }
                function Write-Host($Object, $ForegroundColor) { [void]$Lines.Add("$Object") }
                $KeyCode = 0x39; $HoldMinMs = 2000; $HoldMaxMs = 2000
                Test-KeyboardApi $Machine ([pscustomobject]@{ Emergency = $false })
            }).AddArgument((@($functions | ForEach-Object { $_.Extent.Text }) -join "`n").Replace('[TelefonV1.Native]::ForegroundProcess()', "'stub'")).AddArgument($vm1).AddArgument($lines)
            [void]$shell.BeginInvoke()
            $sw = [Diagnostics.Stopwatch]::StartNew()
            while (-not $vm1.Fake.Down -and $sw.ElapsedMilliseconds -lt 5000) { Start-Sleep -Milliseconds 10 }
            Assert-True $vm1.Fake.Down 'no press'
            $shell.Stop()
        }
        finally { $shell.Dispose() }
        $reported = ($lines -join "`n") -match "vm1.*-ReleaseOnly"
        Assert-True ($vm1.Fake.Presses -eq 1) "presses $($vm1.Fake.Presses)"
        Assert-True ($vm1.Fake.Down -eq ($failures -eq 1000)) "failures ${failures}: down $($vm1.Fake.Down)"
        Assert-True ($reported -eq ($failures -eq 1000)) "failures ${failures}: reported $reported"
    }
}

function New-Pad([string]$Name, [bool]$Sony, [int]$PressAfterMs, [bool]$Fallback = $false, [int]$ReleaseAfterMs = 2500) {
    $p = [pscustomobject]@{ Name = $Name; IsPhysicalSony = $Sony; IsFallback = $Fallback; PressAfter = $PressAfterMs; ReleaseAfter = $ReleaseAfterMs }
    $p | Add-Member ScriptMethod Read {
        $t = $global:padClock.ElapsedMilliseconds - 1100
        if ($t -ge $this.PressAfter -and $t -lt $this.ReleaseAfter) { 255 } else { 0 }
    }
    $p
}
function Get-Pick($Pads, [string]$Button = 'R2') {
    Set-Answers ''
    $global:output.Clear()
    $global:padClock = [Diagnostics.Stopwatch]::StartNew()
    (Invoke-Calibration $Pads (New-Monitor) $Button).Pad.Name
}
Test-Case 'calibration: Sony pad wins when the emulated pad reports first' {
    $pick = Get-Pick @((New-Pad 'xbox' $false 100), (New-Pad 'sony' $true 180))
    Assert-True ($pick -eq 'sony') "picked $pick"
}
Test-Case 'calibration: Xbox pad is used when Sony stays idle' {
    $pick = Get-Pick @((New-Pad 'xbox' $false 100), (New-Pad 'sony' $true 100000))
    Assert-True ($pick -eq 'xbox') "picked $pick"
}

Test-Case 'calibration: R2 prompts are unchanged' {
    $global:prompts = @()
    function Read-Host($Prompt) { $global:prompts += "$Prompt"; '' }
    [void](Get-Pick @((New-Pad 'xbox' $false 100), (New-Pad 'sony' $true 100000)))
    Assert-True ($global:prompts -contains '  Отпустите R2 и нажмите Enter') "prompt '$global:prompts'"
    foreach ($line in 'Калибровка R2 (RT)', '  Нажмите R2 до упора и держите...', '  Отпустите R2...') {
        Assert-True ($global:output -contains $line) "no line '$line'"
    }
}
Test-Case 'calibration: DPadUp through XInput only' {
    $global:prompts = @()
    function Read-Host($Prompt) { $global:prompts += "$Prompt"; '' }
    $pick = Get-Pick @((New-Pad 'xinput' $false 100), (New-Pad 'winmm' $false 100000 $true)) 'DPadUp'
    Assert-True ($pick -eq 'xinput') "picked $pick"
    Assert-True ($global:prompts -contains '  Отпустите стрелку вверх и нажмите Enter') "prompt '$global:prompts'"
    Assert-True ($global:output -contains '  Нажмите стрелку вверх и держите...') 'press prompt'
    Assert-True ((Get-Output) -notmatch 'R2|до упора') 'R2 wording is left'
}
Test-Case 'calibration: DPadUp through winmm only' {
    $pick = Get-Pick @((New-Pad 'xinput' $false 100000), (New-Pad 'winmm' $false 100 $true)) 'DPadUp'
    Assert-True ($pick -eq 'winmm') "picked $pick"
}
Test-Case 'calibration: XInput wins over winmm when both react' {
    foreach ($late in 100, 180) {
        $pick = Get-Pick @((New-Pad 'winmm' $false 100 $true), (New-Pad 'xinput' $false $late)) 'DPadUp'
        Assert-True ($pick -eq 'xinput') "XInput at ${late}: picked $pick"
    }
}
Test-Case 'calibration: XInput wins even when polling the winmm devices is slow' {
    $slow = New-Pad 'absent' $false 100000 $true
    $slow | Add-Member ScriptMethod Read { Start-Sleep -Milliseconds 200; -1 } -Force
    $xinput = New-Pad 'xinput' $false 100
    $xinput | Add-Member ScriptMethod Read { if ($global:winmmSeen -and $global:padClock.ElapsedMilliseconds -lt 3600) { 255 } else { 0 } } -Force
    $winmm = New-Pad 'winmm' $false 100 $true
    $winmm | Add-Member ScriptMethod Read {
        $t = $global:padClock.ElapsedMilliseconds
        if ($t -ge 1500 -and $t -lt 3600) { $global:winmmSeen = $true; 255 } else { 0 }
    } -Force
    $global:winmmSeen = $false
    $pick = Get-Pick @($xinput, $winmm, $slow) 'DPadUp'
    Assert-True ($pick -eq 'xinput') "picked $pick"
}

$source = ($functions | Where-Object { $_.Name -eq 'Invoke-Calibration' }).Extent.Text
$quick = $source.Replace('TotalSeconds -gt 30', 'TotalSeconds -gt 2')
Test-Case 'calibration: a button that is held at rest or never pressed is not accepted' {
    Assert-True ($quick -ne $source) 'the time limit was not found'
    . ([scriptblock]::Create($quick))
    foreach ($after in -100000, 100000) {
        $pads = @((New-Pad 'xinput' $false $after $false 200000), (New-Pad 'winmm' $false $after $true 200000))
        Assert-Throws { Get-Pick $pads 'DPadUp' } '^Стрелка вверх не обнаружена за 30 секунд\..*режим геймпада \(XInput или DInput\)'
        Assert-Throws { Get-Pick $pads 'R2' } '^R2 не обнаружена за 30 секунд\..*режим геймпада \(XInput или DInput\)'
    }
}

$parameter = $ast.ParamBlock.Parameters | Where-Object { $_.Name.VariablePath.UserPath -eq 'Button' }
$allowed = @(($parameter.Attributes | Where-Object { $_.TypeName.Name -eq 'ValidateSet' }).PositionalArguments | ForEach-Object { $_.Value })
Test-Case '-Button: every allowed value has a source mapping and a Russian name' {
    Assert-True ($allowed.Count -eq 15) "values $($allowed.Count)"
    Assert-True (-not (Compare-Object $allowed ([Enum]::GetNames([TelefonV1.PadButton])))) 'ValidateSet and PadButton differ'
    $names = @($allowed | ForEach-Object { (Get-ButtonText $_).Name })
    Assert-True (@($names | Where-Object { $_ } | Select-Object -Unique).Count -eq 15) "names $names"
    Assert-True ((Get-ButtonText 'dpadleft').Object -ceq 'стрелку влево') 'case or grammar'
    Assert-True ((Get-ButtonText 'a').Title -ceq 'Кнопка A') 'case or grammar'
}
Test-Case '-Button: an invalid value is rejected' {
    foreach ($bad in 'L2', 'Up', '', '1') { Assert-Throws { & $copy -ListVM -Button $bad } "'Button'" }
}

$main = $patched.Replace('New-Object TelefonV1.InputMonitor', 'New-FakeMonitor').Replace('[TelefonV1.Pads]::FindAll($Button)', 'Get-FakePad $Button').Replace('[TelefonV1.AnyPad]::new($pads)', '(Get-FakeAny $pads)')
$main = $main.Replace('$Host.UI.RawUI.WindowTitle = "', '$global:title = "')
$mainCopy = Join-Path ([IO.Path]::GetDirectoryName($Assembly)) 'main.ps1'
[IO.File]::WriteAllText($mainCopy, $main, (New-Object Text.UTF8Encoding($true)))
function Get-FakePad([TelefonV1.PadButton]$Button) {
    $global:asked = $Button
    $global:padClock = [Diagnostics.Stopwatch]::StartNew()
    $p = New-Pad 'pad' $false 100
    $p | Add-Member ScriptMethod Dispose { }
    return , @($p)
}
function Get-FakeAny($Pads) { $global:anyPads = @($Pads).Count; [pscustomobject]@{ Found = $Pads[0] } }
function New-FakeMonitor {
    $m = [pscustomobject]@{ Emergency = $false; HotkeyRegistered = $true; Engine = $null }
    $m | Add-Member ScriptMethod Start { }
    $m | Add-Member ScriptMethod Quit { }
    $m | Add-Member ScriptMethod Watch { param($Pad, $On, $Off) }
    $m | Add-Member ScriptMethod Attach { param($Engine) $this.Engine = $Engine }
    $m | Add-Member ScriptProperty PadLost { $this.Engine.SignalStop(); $false }
    $m
}
Test-Case '-Button: a full start uses DPadUp by default and R2 on request' {
    foreach ($m in $all) { Reset-Vm $m }
    $cases = @(
        @{ Args = @{}; Button = 'DPadUp'; Object = 'стрелку вверх'; Title = 'Стрелка вверх: ожидание | vm1=0' },
        @{ Args = @{ Button = 'R2' }; Button = 'R2'; Object = 'R2'; Title = 'R2: ожидание | vm1=0' }
    )
    foreach ($c in $cases) {
        if ($c.Button -eq 'R2') { Set-Answers '' } else { Set-Answers }
        $global:output.Clear(); $global:asked = $null; $global:title = $null; $global:LASTEXITCODE = 0
        $arguments = $c.Args
        & $mainCopy -VMName 'vm1' @arguments | Out-Null
        Assert-True ($LASTEXITCODE -eq 0) "exit ${LASTEXITCODE}: $(Get-Output)"
        Assert-True ("$global:asked" -eq $c.Button) "asked for $global:asked"
        Assert-True ((Get-Output).Contains("  Удерживайте $($c.Object): идут нажатия.")) "ready message: $(Get-Output)"
        Assert-True ($global:title -ceq $c.Title) "title '$global:title'"
        if ($c.Button -ne 'R2') {
            Assert-True ((Get-Output) -notmatch 'R2|Калибровка') 'R2 wording or calibration is left'
            Assert-True ((Get-Output).Contains('Кнопка сработала: pad')) "no source line: $(Get-Output)"
        }
    }
}
Test-Case '-PadTest: prints changes and needs no VM' {
    function Get-PnpDevice { [CmdletBinding()] param([switch]$PresentOnly) [pscustomobject]@{ FriendlyName = 'Xbox pad'; InstanceId = 'HID\VID_045E&IG_00' } }
    $source = ($functions | Where-Object { $_.Name -eq 'Invoke-PadTest' }).Extent.Text
    $source = $source.Replace('[TelefonV1.Native]::ForegroundProcess()', "'game'").Replace("[TelefonV1.Pads]::FindAll('DPadUp')", '$fakes').Replace('-lt 30 -and', '-lt 1 -and')
    . ([scriptblock]::Create($source))
    $global:padClock = [Diagnostics.Stopwatch]::StartNew()
    $live = [pscustomobject]@{ Name = 'live' }
    $live | Add-Member ScriptMethod Raw { if ($global:padClock.ElapsedMilliseconds -gt 500) { 'кнопки 0x0001' } else { 'кнопки 0x0000' } }
    $absent = [pscustomobject]@{ Name = 'absent' }
    $absent | Add-Member ScriptMethod Raw { $null }
    $fakes = @($live, $absent)
    $global:output.Clear()
    Invoke-PadTest
    Assert-True ((Get-Output) -match 'окно game: live: кнопки 0x0001') (Get-Output)
    Assert-True ((Get-Output) -match 'Изменений: 1\.') (Get-Output)
    Assert-True ((Get-Output) -notmatch 'absent') 'absent source is listed'
}

Write-Host "script: $script:passed passed, $script:failed failed"
if ($script:failed -gt 0) { exit 1 }
