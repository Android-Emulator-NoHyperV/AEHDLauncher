[CmdletBinding()]
param([string]$Emulator = "$PSScriptRoot\..\emulator\emulator.exe")
$ErrorActionPreference = 'Stop'
if (!$env:ANDROID_HOME) { throw 'Set ANDROID_HOME to your Android SDK directory.' }
$oldUser = $env:ANDROID_USER_HOME
$oldAvd = $env:ANDROID_AVD_HOME
try {
    $env:ANDROID_USER_HOME = "$PSScriptRoot\..\runtime"
    $env:ANDROID_AVD_HOME = "$PSScriptRoot\..\avd"
    New-Item -ItemType Directory -Force $env:ANDROID_USER_HOME,$env:ANDROID_AVD_HOME | Out-Null
    if (!(Test-Path "$env:ANDROID_AVD_HOME\AEHD_Test.ini")) {
        $manager = "$env:ANDROID_HOME\cmdline-tools\latest\bin\avdmanager.bat"
        'no' | & $manager create avd -n AEHD_Test -k 'system-images;android-36.1;google_apis;x86_64' --device pixel_6
        if ($LASTEXITCODE) { throw 'Could not create the Android 36.1 Google APIs x86_64 test device.' }
    }
    & "$PSScriptRoot\Start-AEHD.ps1" -Avd AEHD_Test -Emulator $Emulator -SmokeTest
} finally {
    $env:ANDROID_USER_HOME = $oldUser
    $env:ANDROID_AVD_HOME = $oldAvd
}
