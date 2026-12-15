[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^[a-zA-Z0-9_.-]+$')][string]$Avd,
    [string]$Emulator = "$PSScriptRoot\..\emulator\emulator.exe",
    [switch]$SmokeTest,
    [ValidateRange(5554,5682)][int]$Port = 5584,
    [ValidateRange(30,900)][int]$TimeoutSeconds = 240
)
$ErrorActionPreference = 'Stop'
if (!$env:ANDROID_HOME) { throw 'Set ANDROID_HOME to your Android SDK directory.' }
if (!(Test-Path -LiteralPath $Emulator -PathType Leaf)) {
    throw 'Run Save-Emulator.ps1 first or specify -Emulator with a path to emulator.exe.'
}
$oldUser = $env:ANDROID_USER_HOME
$oldAvd = $env:ANDROID_AVD_HOME
try {
    $homeDir = Split-Path $PSScriptRoot
    $env:ANDROID_USER_HOME = "$homeDir\runtime"
    $env:ANDROID_AVD_HOME = "$homeDir\avd"
    New-Item -ItemType Directory -Force $env:ANDROID_USER_HOME,$env:ANDROID_AVD_HOME | Out-Null
    $check = & $Emulator -accel-check
    if ($LASTEXITCODE -ne 0 -or ($check -join "`n") -notmatch 'AEHD \(version 2\.2\) is installed and usable') {
        throw "Expected AEHD 2.2. Emulator reported: $check"
    }
    $options = @('-avd', $Avd, '-feature', '-WindowsHypervisorPlatform', '-accel', 'on')
    if (!$SmokeTest) {
        & $Emulator @options
        if ($LASTEXITCODE) { throw "Emulator exited with $LASTEXITCODE" }
        return
    }

    if ($Port % 2) { throw 'Use an even console port.' }
    $adb = Join-Path $env:ANDROID_HOME 'platform-tools\adb.exe'
    $serial = "emulator-$Port"
    $devices = & $adb devices
    if ($LASTEXITCODE -or ($devices -match "^$serial\s")) { throw "Cannot reserve $serial" }
    $busy = [Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners().Port
    if ($Port -in $busy -or ($Port + 1) -in $busy) { throw 'Emulator port pair already in use.' }
    $log = Join-Path $PSScriptRoot "..\logs\boot-$([guid]::NewGuid()).log"
    New-Item -ItemType Directory -Force (Split-Path $log) | Out-Null
    Write-Host "Boot log: $log"
    $options += @('-port', $Port, '-no-window', '-no-snapshot', '-read-only', '-no-audio', '-gpu', 'software', '-verbose')
    $process = Start-Process -FilePath $Emulator -ArgumentList $options -WindowStyle Hidden -PassThru -RedirectStandardOutput $log -RedirectStandardError "$log.err"
    $timer = [Diagnostics.Stopwatch]::StartNew()
    try {
        while ($timer.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
            Start-Sleep -Seconds 2
            if ($process.HasExited) { throw "Emulator exited early. See $log and $log.err" }
            $state = & $adb -s $serial get-state 2>$null
            if ($state -ne 'device') { continue }
            $boot = & $adb -s $serial shell getprop sys.boot_completed
            if ($boot -ne '1') { continue }
            if (!(Select-String -Path $log,"$log.err" -SimpleMatch 'AEHD is operational' -Quiet)) {
                throw 'Guest booted without proof of AEHD activation.'
            }
            $abi = & $adb -s $serial shell getprop ro.product.cpu.abi
            if ($abi -ne 'x86_64') { throw "Unexpected guest ABI: $abi" }
            Write-Host "PASS: $Avd ($abi), AEHD is operational, sys.boot_completed=1"
            return
        }
        throw "Boot timed out after $TimeoutSeconds seconds."
    } finally {
        if (!$process.HasExited) {
            & $adb -s $serial emu kill
            if (!$process.WaitForExit(15000)) { taskkill.exe /PID $process.Id /T /F }
        }
    }
} finally {
    $env:ANDROID_USER_HOME = $oldUser
    $env:ANDROID_AVD_HOME = $oldAvd
}
