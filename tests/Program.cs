using Launcher;

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

var builds = EmulatorArchive.Bundled().ToArray();
Require(builds.Length >= 235 && builds.DistinctBy(b => b.Url).Count() == builds.Length, "Incomplete or duplicate catalog");
Require(builds.All(b => Convert.FromHexString(b.Sha256).Length == 32), "Missing SHA-256");
var sdk = new AndroidSdk();
Require(sdk.Home.Equals(AppContext.BaseDirectory, StringComparison.OrdinalIgnoreCase), "Expected an isolated test directory");
var sandbox = Directory.CreateDirectory(Path.Combine(sdk.Home, "test & " + Guid.NewGuid().ToString("N"))).FullName;
var testNames = new List<string>();
try
{
    foreach (var file in new[] { "emulator.exe", "emulator-arm.exe", "emulator-mips.exe", "kernel-qemu", "system.img", "ramdisk.img", "userdata.img" })
        File.WriteAllText(Path.Combine(sandbox,file), "");
    Require(sdk.SelectEngine(sandbox), "Classic engine not recognized");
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
