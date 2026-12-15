# Preserve an SDK installation locally before SDK Manager updates it.
$ErrorActionPreference = 'Stop'
if (!$env:ANDROID_HOME) { throw 'Set ANDROID_HOME to your Android SDK directory.' }
$source = Join-Path $env:ANDROID_HOME 'emulator'
$target = "$PSScriptRoot\..\emulator"
if (Test-Path -LiteralPath $target) { throw "Keeping existing copy at $target" }
$version = Get-Content "$source\source.properties" | Select-String '^Pkg.Revision='
$check = & "$source\emulator.exe" -accel-check
if ($LASTEXITCODE -ne 0 -or ($check -join "`n") -notmatch 'AEHD \(version 2\.2\) is installed and usable') {
    throw "Expected AEHD 2.2. Emulator reported: $check"
}
Copy-Item -LiteralPath $source -Destination $target -Recurse
Write-Host "Saved $version in $target"
