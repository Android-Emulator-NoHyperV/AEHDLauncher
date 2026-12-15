using Launcher;

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

var builds = EmulatorArchive.Bundled().ToArray();
Require(builds.Length >= 302 && builds.DistinctBy(b => b.Url).Count() == builds.Length, "Incomplete or duplicate catalog");
Require(builds.All(b => Convert.FromHexString(b.Sha256).Length == 32), "Missing SHA-256");
Require(Enumerable.Range(1,14).All(api => AndroidSdk.Samples.Any(s => s.Api == api)), "Missing early Android API");
Require(AndroidSdk.Samples.All(s => Convert.FromHexString(s.Hash).Length == 32), "Missing image digest");
Require(LibrarySearch.Matches("api2 arm", "API 2 ARMv5") && !LibrarySearch.Matches("API 2","API 25 Android 2"), "API filter");
Require(builds.Any(b => b.Tools && b.Version == "18"), "Missing classic SDK tools");
foreach (var sorted in new[] { EmulatorArchive.Catalog([]), EmulatorArchive.Catalog(builds.Reverse()) })
{
    int index = Array.FindIndex(sorted, b => b.Version == "25.2.5");
    Require(index > 0 && sorted[index-1].Version == "25.3.1" && sorted[index+1].Version == "25.2.4"
        && sorted.Last().Version == "18", "Emulator numeric ordering");
}
Require(AndroidSdk.Samples.Single(i => i.Api == 2).Label == "[API 2] [Android 1.1] [ARMv5] [AOSP (Classic ADT)]", "Classic label");
Require(new SystemImage("35-ext14","google_apis_playstore","arm64-v8a",false).Label ==
    "[API 35-ext14] [Android 15] [ARM64] [Google Play (GMS)]", "Extended API label");
Require(new SystemImage("36.1","default","x86",false).Fields.Level >
    new SystemImage("36-ext19","default","x86",false).Fields.Level, "API minor version ordering");
var sdk = new AndroidSdk();
var ids = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory,"SystemImages.txt"));
var snapshot = sdk.Catalog(string.Join("\n",ids)).Select(i => i.Package).ToHashSet();
Require(ids.Length >= 231 && ids.All(snapshot.Contains), "Dropped system images");
Require(sdk.Home.Equals(AppContext.BaseDirectory, StringComparison.OrdinalIgnoreCase), "Expected an isolated test directory");
var sandbox = Directory.CreateDirectory(Path.Combine(sdk.Home, "test & " + Guid.NewGuid().ToString("N"))).FullName;
var testNames = new List<string>();
try
{
    foreach (var file in new[] { "emulator.exe", "emulator-arm.exe", "emulator-mips.exe", "kernel-qemu", "system.img", "ramdisk.img", "userdata.img" })
        File.WriteAllText(Path.Combine(sandbox,file), "");
    Require(sdk.SelectEngine(sandbox), "Classic engine not recognized");
    if (args.Contains("--check-api2"))
    {
        var api2 = AndroidSdk.Samples.Single(s => s.Api == 2);
        var target = Path.Combine(sandbox,"api2");
        await AndroidSdk.Extract("https://dl.google.com/android/repository/" + api2.Zip, api2.Hash,
            target, new Progress<string>(), CancellationToken.None);
        var name = "Test_" + Guid.NewGuid().ToString("N");
        testNames.Add(name);
        sdk.CreateLegacy(Path.Combine(target,api2.Images),name,sandbox,api2.Api,api2.Abi,api2.Cpu);
        Require(sdk.Describe(name).Api == 2, "API 2 AVD creation failed");
        Console.WriteLine("API 2 download, SHA-256, extraction and AVD creation passed.");
    }
    foreach (var sample in AndroidSdk.Samples)
    {
        var name = "Test_" + Guid.NewGuid().ToString("N");
        testNames.Add(name);
        sdk.CreateLegacy(sandbox, name, sandbox, sample.Api, sample.Abi, sample.Cpu);
        var guest = sdk.Describe(name);
        Require(guest.Software && guest.Api == sample.Api && guest.Abi == sample.Abi, "Incorrect CPU selection");
        var start = sdk.SoftwareCommand(name, guest);
        Require(start.FileName.EndsWith(sample.Abi == "mips" ? "emulator-mips.exe" : "emulator-arm.exe"), "Wrong binary");
        Require(!start.Arguments.Contains("-accel on"), "Unexpected hardware acceleration");
        var path = sdk.Folder(name);
        Require(path == Path.Combine(sandbox, name + ".avd"), "Incorrect AVD location");
        try { sdk.Import(path); throw new Exception("Accepted duplicate AVD"); } catch (IOException) { }
    }
    Require(LibrarySearch.Matches("aarch64 36","API 36 " + LibrarySearch.Aliases("arm64-v8a")), "Arch aliases");
    Require(!LibrarySearch.Matches("armv6",LibrarySearch.Aliases("armeabi","arm926")), "Incorrect ARM alias");
    var original = testNames[0];
    var data = Path.Combine(sdk.Folder(original),"userdata-qemu.img");
    File.WriteAllText(data,"test user data");
    sdk.Configure(original,"Config test",2,1024,480,800,240,"auto");
    Require(sdk.Setting(original,"hw.cpu.ncore","")=="2","Settings not saved");
    var clone = "Copy_" + Guid.NewGuid().ToString("N");
    testNames.Add(clone);
    sdk.DuplicateProfile(original,clone,sandbox);
    Require(!File.Exists(Path.Combine(sdk.Folder(clone),"userdata-qemu.img")), "Profile shared user data");
    var backup = await sdk.Backup(sdk.DeviceAsset(original),sandbox,CancellationToken.None);
    var restored = await sdk.Restore(backup,sandbox,CancellationToken.None);
    var restoredName = Path.GetFileNameWithoutExtension(restored);
    testNames.Add(restoredName);
    Require(restoredName != original && sdk.Devices().Contains(restoredName), "Restore overwrote original");
    Require(File.ReadAllText(Path.Combine(restored,"userdata-qemu.img"))=="test user data","Restore lost data");
    sdk.RemoveDevice(restoredName,false);
    Require(Directory.Exists(restored) && !sdk.Devices().Contains(restoredName),"Unregister deleted data");
    try { sdk.RequireUnused(sandbox); throw new Exception("Allowed removal of referenced image"); } catch(IOException) { }
    var destination = Directory.CreateDirectory(Path.Combine(sandbox,"New folder")).FullName;
    var moved = await sdk.MoveAsset(sdk.DeviceAsset(original),destination,CancellationToken.None);
    Require(sdk.Folder(original)==moved && File.ReadAllText(Path.Combine(moved,"userdata-qemu.img"))=="test user data",
        "Relocation lost device data");
    var testPackage = Directory.CreateDirectory(Path.Combine(sandbox,"sample")).FullName;
    File.WriteAllText(Path.Combine(testPackage,"system.img"),"fake");
    var asset = new AndroidSdk.Asset("image","small-image",testPackage);
    var physical = await sdk.MoveAsset(asset,destination,CancellationToken.None);
    Require(sdk.IsRelocated(testPackage) && File.Exists(Path.Combine(testPackage,"system.img")), "Missing SDK junction");
    await sdk.MoveAsset(asset,"",CancellationToken.None);
    Require(!sdk.IsRelocated(testPackage) && File.ReadAllText(Path.Combine(testPackage,"system.img"))=="fake" &&
        !Directory.Exists(physical),"Failed to reverse image move");
    var fakeSdk = Path.Combine(sandbox,"SDK path");
    foreach (var tool in new[] { @"platform-tools\adb.exe", @"cmdline-tools\latest\bin\sdkmanager.bat", @"cmdline-tools\latest\bin\avdmanager.bat" })
    {
        var file = Path.Combine(fakeSdk,tool);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file,"");
    }
    sdk.SetRoot(fakeSdk);
    try { sdk.SetRoot(sandbox); throw new Exception("Accepted invalid SDK"); } catch(IOException) { }
    Require(new AndroidSdk().Root==fakeSdk && sdk.Root==fakeSdk,"SDK selection was not retained");
    File.Delete(Path.Combine(sdk.Runtime,"sdk.txt"));
    var catalog = sdk.Catalog("system-images/android-17/default/mips 1.0\nsystem-images;android-14;default;armeabi-v7a | 1").ToList();
    Require(catalog.Any(i => i.Abi == "mips") && catalog.Any(i => i.Abi == "armeabi-v7a"), "Missing SDK ABI");
    Require(new AndroidSdk.Guest("arm64-v8a",36,null).Software, "Must use software for cross-architecture guests");
    Console.WriteLine("Catalog, legacy CPU selection, architecture, editing, duplicate, backup, restore and import checks passed.");
}
finally
{
    foreach (var name in testNames) File.Delete(Path.Combine(sdk.AvdRoot,name + ".ini"));
    Directory.Delete(sandbox, true);
}
