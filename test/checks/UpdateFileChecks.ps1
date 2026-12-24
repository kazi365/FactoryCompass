#requires -Version 7.0
# Run after the manual public build. Only uses files in build/update-check.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$source = Join-Path $root 'build\public\FactoryCompass.dll'
$asm = [Reflection.Assembly]::LoadFrom($source)
$vers = $asm.GetName().Version.ToString(3)
$flags = [Reflection.BindingFlags]'Static,NonPublic'
$files = $asm.GetType('FactoryCompass.UpdateFiles',$true)
$manifest = $asm.GetType('FactoryCompass.UpdateManifest',$true)
$parse = $manifest.GetMethod('Parse',$flags)
$stage = $files.GetMethod('Stage',$flags)
$recover = $files.GetMethod('Recover',$flags)
$launch = $files.GetMethod('LaunchSwap',$flags)
$next = (Get-FileHash -LiteralPath $source).Hash.ToLowerInvariant()
$meta = $parse.Invoke($null,@(('{"version":"v'+$vers+'","dll_sha256":"'+$next+'"}')))
$data = [IO.File]::ReadAllBytes($source)
$dir = Join-Path $root ('build\update-check\space & 中文 '+[guid]::NewGuid().ToString('N'))
$null = [IO.Directory]::CreateDirectory($dir)
$target = [IO.Path]::Combine($dir,'FactoryCompass.dll')
$pending = "$target.pending"
[IO.File]::WriteAllText($target,'old test payload')
$old = (Get-FileHash -LiteralPath $target).Hash.ToLowerInvariant()
function Save-TestUpdate {
    if ($stage.Invoke($null,@($target,$meta,$data)) -ne $old) { throw 'Base hash not recorded' }
}
function Read-TestUpdate {
    $recover.Invoke($null,@($target,'0.0.0',$null))
}
function Test-UpdateRejection {
    $caught = $false
    try { $null = Read-TestUpdate } catch { $caught = $true }
    if (!$caught) { throw 'Expected rejected pending update' }
}
function Start-TestSwap([int]$parentId) {
    $launch.Invoke($null,@($parentId,$target,$old,$next))
}
function Wait-TestSwap($process,[int]$expected) {
    if (!$process.WaitForExit(20000) -or $process.ExitCode -ne $expected) {
        throw "Swap exit $($process.ExitCode) expected $expected"
    }
    $process.Dispose()
}
Save-TestUpdate
if ($null -eq (Read-TestUpdate)) { throw 'Lost pending update' }
[IO.File]::AppendAllText($pending,'bad payload')
Test-UpdateRejection
Wait-TestSwap (Start-TestSwap 2147483647) 4
Save-TestUpdate
[IO.File]::AppendAllText($target,'changed')
Test-UpdateRejection
Wait-TestSwap (Start-TestSwap 2147483647) 3
[IO.File]::WriteAllText($target,'old test payload')
'Changed payload and changed installation both rejected'
$lock = [IO.File]::Open($target,'Open','Read','Read')
try {
    Wait-TestSwap (Start-TestSwap 2147483647) 5
} finally { $lock.Dispose() }
if ((Get-FileHash -LiteralPath $target).Hash -ne $old -or $null -eq (Read-TestUpdate)) { throw 'Failed swap not recoverable' }
'Persistent lock leaves the old DLL intact and the pending update recoverable'
$parent = Start-Process -FilePath (Get-Process -Id $PID).Path -ArgumentList '-NoProfile','-NonInteractive','-Command','Start-Sleep -Seconds 3' -WindowStyle Hidden -PassThru
$process = Start-TestSwap $parent.Id
Start-Sleep -Milliseconds 1600
if ($parent.HasExited -or $process.HasExited -or (Get-FileHash -LiteralPath $target).Hash -ne $old) { throw 'Parent not awaited' }
$lock = [IO.File]::Open($target,'Open','Read','Read')
try {
    $parent.WaitForExit()
    Start-Sleep -Milliseconds 1100
} finally { $lock.Dispose(); $parent.Dispose() }
Wait-TestSwap $process 0
if ((Get-FileHash -LiteralPath $target).Hash -ne $next -or (Get-FileHash -LiteralPath "$target.previous").Hash -ne $old) { throw 'New or backup hash mismatch' }
if ($null -ne (Read-TestUpdate) -or (Test-Path -LiteralPath "$pending.info")) { throw 'Completed record not cleared' }
'Parent exit, temporary lock, retry, verified replacement, backup and restart cleanup OK'
foreach ($path in $target,"$target.previous") { [IO.File]::Delete($path) }
[IO.Directory]::Delete($dir)
