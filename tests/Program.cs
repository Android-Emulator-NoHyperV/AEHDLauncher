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
    var catalog = sdk.Catalog("system-images/android-17/default/mips 1.0\nsystem-images;android-14;default;armeabi-v7a | 1").ToList();
    Require(catalog.Any(i => i.Abi == "mips") && catalog.Any(i => i.Abi == "armeabi-v7a"), "Missing SDK ABI");
    Require(new AndroidSdk.Guest("arm64-v8a",36,null).Software, "Must use software for cross-architecture guests");
    Console.WriteLine("Catalog, legacy CPU selection, custom AVD path and import checks passed.");
}
finally
{
    foreach (var name in testNames) File.Delete(Path.Combine(sdk.AvdRoot,name + ".ini"));
    Directory.Delete(sandbox, true);
}
