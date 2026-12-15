# AEHD Launcher

AEHD Launcher is a WinUI 3 desktop app for Windows x64 targeting .NET 10.
It uses Android SDK Manager to download x86_64 images, creates Pixel 6 virtual
devices and launches them with hardware acceleration required and WHPX off.

## Run the launcher

Install the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10),
Android SDK Command-line Tools (latest), platform-tools, an AEHD-capable emulator
and Java. Set ANDROID_HOME to the SDK directory. Use Google's signed
[AEHD 2.2 release](https://github.com/google/android-emulator-hypervisor-driver/releases/tag/v2.2).
The launcher checks driver availability before starting a device.

Build with a .NET SDK supporting .NET 10 on Windows. Publish to a directory
named app in the checkout and keep the output files together.

```powershell
dotnet publish Launcher -c Release -o ".\app"
& ".\app\AEHD.Launcher.exe"
```

1. Open **System images** and choose an image type.
   - **Google Play (GMS)** includes Play Store and Play services.
   - **Pure AOSP** uses the SDK's default images without Google services.
   - **Google APIs** provides Play services without Play Store.
2. Select **Download** and confirm the installation. If a license is missing,
   review it in Android Studio's SDK Manager and retry.
3. Select **Create device**, choose a unique name, then select **Start** under
   **Virtual devices**. The launcher uses the local avd directory. SDK images remain in ANDROID_HOME.

The launcher prefers the saved emulator under `emulator`
and otherwise uses the SDK emulator. Set AEHD_EMULATOR to the full path of a
custom emulator.exe to override this selection. Android Studio keeps its own
emulator configuration.

## Optional PowerShell 7 tools

Set ANDROID_HOME to an Android SDK with an AEHD-capable emulator, platform-tools
and an x86_64 AVD. Install the signed driver separately following Google's
release instructions. The scripts require AEHD 2.2 to be usable and leave
Windows features, driver configuration and the SDK installation alone.

```powershell
.\scripts\Save-Emulator.ps1
$env:ANDROID_AVD_HOME = "$PWD\avd"
& ".\emulator\emulator.exe" -list-avds
.\scripts\Start-AEHD.ps1 -Avd Pixel_6
```

Replace Pixel_6 with a device from the local avd directory. Save once before an SDK upgrade.
The local copy in `emulator` stays independent of SDK Manager updates.
The launcher disables WHPX and requires acceleration. Android Studio continues
to use its own SDK emulator. Keep the SDK and system images installed.

For an isolated smoke test, install Android SDK Command-line Tools (latest)
and the `system-images;android-36.1;google_apis;x86_64` package. Ensure Java
is on PATH and ports 5584 and 5585 are free.

```powershell
.\scripts\Test-AEHD.ps1
```

This creates or reuses AEHD_Test under `avd`, boots it headlessly
with a read-only data overlay, verifies the backend, guest ABI and completed
boot, then shuts down the test instance. Logs stay in `logs`.
