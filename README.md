# AEHD Launcher

WinUI 3 launcher for Windows x64, with AEHD acceleration for modern x86
guests and software emulation for classic Android devices.

## Run

The launcher is framework-dependent. Install the x64 [.NET 10 runtime](https://dotnet.microsoft.com/download/dotnet/10)
and [Windows App Runtime 2.7.2](https://learn.microsoft.com/windows/apps/windows-app-sdk/downloads).
Set ANDROID_HOME to your Android SDK. SDK image management requires Java,
Command-line Tools (latest) and platform-tools. Hardware mode requires
[Google's signed AEHD 2.2](https://github.com/google/android-emulator-hypervisor-driver/releases/tag/v2.2).

Build with a .NET SDK supporting .NET 10. Publish to a clean app folder
to avoid retaining old self-contained runtime files.

```powershell
dotnet publish Launcher -c Release --no-self-contained -o .\app
.\app\AEHD.Launcher.exe
```

## Emulators

Open **Emulators** to manage installed versions and search the [Google archive](https://developer.android.com/studio/emulator_archive)
by version, channel, architecture or build number. The [bundled Windows catalog](Launcher/Emulators.csv)
contains 302 distinct ZIPs with SHA-256 checksums. Refresh retrieves current
entries. Classic [SDK Tools 25.2.5](https://dl.google.com/android/repository/tools_r25.2.5-windows.zip)
appears in the same list. Select **Installed only** to hide downloads. Archive availability and AEHD compatibility vary.

The System images list includes a bundled index of 231 SDK packages from Google's
AOSP, Google APIs, Play Store, Wear, Android TV, Google TV and Automotive feeds.
SDK Manager adds current and obsolete packages. The index is available offline,
but installation requires network access and availability can change.
Search for `API 2` to isolate Android 1.1. Classic downloads include Android 1.0
r1 and r2 and every API through 14, plus the API 17 MIPS package. API 20 was
absent from these feeds. Archive verification does not establish boot compatibility.

Choose a download parent folder. The app checks SHA-256 before extracting to
a new version-specific folder. Confirm activation separately. Windows ARM64
packages are download-only on this x64 launcher. **Import emulator folder**
accepts a trusted directory containing emulator.exe and its supporting files.
Modern and classic folders are remembered separately in runtime. **Use saved
emulator** switches back to the local emulator folder. AEHD_EMULATOR overrides
the modern executable at startup.

## Library management

**Android SDK...** selects a trusted SDK containing platform-tools and
cmdline-tools/latest. The launcher remembers this in runtime/sdk.txt.
Switching folders changes how relative image paths resolve. It leaves
Android Studio settings and SDK files unchanged.

**System images** combines SDK and classic images. Use the architecture
dropdown alongside the image type, installed-only and text filters.
Select all applies to the filtered results. **Actions** offers bulk
downloads, updates, start/stop, backups, moves and removals according to
the selected items. The three-dot menu includes device settings, duplicate
profile, cold boot, wipe, storage details and online snapshot commands.
Refresh to update online status. Unregister keeps the original folder.

Stop devices before storage changes. Backups are unencrypted .aehd.zip files.
Back up images separately. Restore trusted image backups first, then restore
devices and engines into a folder of your choice. Name collisions receive
a new ID. Images restore to the library and never overwrite existing packages.
Moves verify copied files with SHA-256. Moved engines and images use Windows
junctions. Use **Return to original location** before uninstalling them.
SDK Manager removes packages from the shared SDK. Only registered devices
are checked for dependencies.

## Devices

- In **System images**, choose Google Play (GMS), Google APIs or pure AOSP.
  SDK Manager installs these images under the selected Android SDK. Review outstanding
  SDK licenses in Android Studio before downloading.
- **Create device** lets you select a parent for the new .avd folder.
  **Import .avd** registers an existing device in place. Select the folder
  containing config.ini. The referenced system image must be installed.
  Device registration files live under avd. Starting a device uses its real data.
- **Software only** disables CPU acceleration and requests software graphics.
  ARM and MIPS guests on x64 automatically use software. Software translation
  can take several minutes. The selected engine must implement the guest CPU
  and support the image's kernel and virtual hardware.

## Classic ADT

Install the classic tools under **Emulators** or import an existing
tools directory. Under **System images**, choose a sample or supply a folder containing kernel-qemu,
system.img, ramdisk.img and userdata.img. Choose the matching API and CPU.
The samples come from Google's SDK repositories. Downloaded binaries, guest
images and user data are excluded from Git.

| Guest | Verified result on Windows x64 |
| --- | --- |
| ARMv5 ARM926, Android 2.2 | Android launcher active |
| ARMv7 Cortex-A8, Android 4.0.2 | Boot completed |
| MIPS, Android 4.2.1 | Android launcher active |
| x86 API 10, classic engine | ADB connected, full boot unverified |
| ARM64 API 36.1, modern QEMU virtual board | Android userspace reached, full boot unverified |
| ARMv6 ARM1136 or ARM1176 | Experimental. Android 2.2 and 3.2 kernels stalled at startup. Supply a compatible goldfish kernel. |

Run `dotnet run --project tests/Checks.csproj` for offline catalog, CPU
selection and folder registration checks.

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
The PowerShell launcher disables WHPX and requires acceleration. Android Studio continues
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
