using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Launcher;

internal sealed partial class AndroidSdk
{
    public record Legacy(string Label, int Api, string Abi, string Cpu, string Zip, string Hash, string Images);
    public static readonly Legacy[] Samples = [
        new("ARMv5 · Android 3.2",13,"armeabi","arm926","android-3.2_r01.zip",
            "ff6b26ad34d7060a72ba504b0314cef8ba3138005561705adec5ad470a073d9b",@"android-3.2_r01-linux/images"),
        new("ARMv5 · Android 3.1",12,"armeabi","arm926","android-3.1_r03.zip",
            "7570c86a86488a146aa2141a65a24d81800959c1907ff4f1d2c13bbafab230c5",@"android-3.1_r03-linux/images"),
        new("ARMv5 · Android 3.0",11,"armeabi","arm926","android-3.0_r02.zip",
            "1cacae7b6e1b5a5d73c06f5d29d2ea92d16674df8fd5507681290e77d1647a1c",@"android-3.0_r02-linux/images"),
        new("ARMv5 · Android 2.3.3",10,"armeabi","arm926","android-2.3.3_r02.zip",
            "54bdb0f1ca06ba5747061ddeea20f431af72c448334fd4d3d7f84ea2ccd29fea",@"android-2.3.3_r02-linux/images"),
        new("ARMv5 · Android 2.3.1",9,"armeabi","arm926","android-2.3.1_r02.zip",
            "b2ab4896d0a4857e4f688f69eb08b0e1a8074709d4445a92a83ece7ec7cd198c",@"android-2.3.1_r02-linux/images"),
        new("ARMv5 · Android 2.1",7,"armeabi","arm926","android-2.1_r03.zip",
            "b9cc140a9b879586181b22cfc7d4aa18b979251e16e9b17771c5d0acb71ba940",@"android-2.1_r03-linux/images"),
        new("ARMv5 · Android 2.0.1",6,"armeabi","arm926","android-2.0.1_r01-windows.zip",
            "2d28bb0c8cdbddf9af51ecbc2d6026fb5c29e5e2d62e96205b47fe45ae23d9b1",@"android-2.0.1_r01-windows/images"),
        new("ARMv5 · Android 2.0",5,"armeabi","arm926","android-2.0_r01-windows.zip",
            "7fe0450a7abb6b9fa83b1292a814335fb703113e806d2ce94c84e48860e0361b",@"android-2.0_r01-windows/images"),
        new("ARMv5 · Android 1.6",4,"armeabi","arm926","android-1.6_r03-windows.zip",
            "e99731a97dfbc517437783f4d72dab5b401f7aba086d40ea477841aac411605c",@"android-1.6_r03-windows/images"),
        new("ARMv5 · Android 1.5",3,"armeabi","arm926","android-1.5_r04-windows.zip",
            "3b527bdb7ae20d34f648420e884299d1d9d690afb40db439876ae7c852972100",@"android-1.5_r04-windows/images"),
        new("ARMv5 · Android 1.1",2,"armeabi","arm926","android-1.1_r1-windows.zip",
            "b532b3e780f5254b360d9d0b07444ded2e595f6a5ce3fd6e8a551d9528104c48",@"android-1.1/images"),
        new("ARMv5 · Android 1.0 r1",1,"armeabi","arm926","archives/android-sdk-windows-1.0_r1.zip",
            "054c0fffbe3b223a9437a9c429727a3fe82ac3d78e66c41fe1bc31e8c11f54a2",@"android-sdk-windows-1.0_r1/tools/lib/images"),
        new("ARMv5 · Android 1.0 r2",1,"armeabi","arm926","archives/android-sdk-windows-1.0_r2.zip",
            "2a1a43866b7f83a1e37648f425109fa5c13ce1e7af96bf93a204565ccf53f476",@"android-sdk-windows-1.0_r2/tools/lib/images"),
        new("ARMv5 · Android 2.2",8,"armeabi","arm926","android-2.2_r03.zip",
            "7C9EA1BD7CB225504BD085D7C93AE27D52BD88D29B621D28108F82FEF68177C0",@"android-2.2_r03-linux\images"),
        new("ARMv7 · Android 4.0.2",14,"armeabi-v7a","cortex-a8","sys-img/android/sysimg_armv7a-14_r02.zip",
            "C322B7CD55CF4BCF7E00282607E7484F3C18CEDEC9257D4E0F8E26D4F9B333B1","armeabi-v7a"),
        new("MIPS · Android 4.2.1",17,"mips","","sys-img/android/sysimg_mips-17_r01.zip",
            "C2E9A397620F5F1F867F8A12CD6CCB396257D14492D6B1CC1189A7CD4B766F02","mips")
    ];

    public string SampleRoot(Legacy item) => Path.Combine(Home,"legacy-images",Path.GetFileNameWithoutExtension(item.Zip));
    public string SampleFolder(Legacy item) => Path.GetFullPath(Path.Combine(SampleRoot(item),item.Images));

    public void CreateLegacy(string folder, string name, string parent, int api, string abi, string cpu)
    {
        var arch = abi switch { "armeabi" or "armeabi-v7a" => "arm", "mips" => "mips", "x86" => "x86",
            _ => throw new IOException("Unsupported classic guest architecture.") };
        if (api is < 1 or > 25 || !Regex.IsMatch(name, @"\A[A-Za-z0-9][A-Za-z0-9_-]{0,62}\z"))
            throw new IOException("Use API 1–25 and a simple alphanumeric device name.");
        foreach (var file in new[] { "kernel-qemu", "system.img", "ramdisk.img", "userdata.img" })
            if (!File.Exists(Path.Combine(folder,file))) throw new IOException($"Missing {file} in {folder}");
        var path = Path.Combine(parent,name + ".avd");
        EnsureAvailable(name,path);
        if (Path.Exists(path)) throw new IOException("That device directory already exists.");
        Directory.CreateDirectory(path);
        var config = Path.Combine(path,"config.ini");
        File.WriteAllLines(config, [
            $"target=android-{api}", $"abi.type={abi}", $"hw.cpu.arch={arch}",
            $"image.sysdir.1={Path.TrimEndingDirectorySeparator(folder)}\\", $"aehd.classic.cpu={cpu}",
            "hw.ramSize=512","hw.lcd.width=480","hw.lcd.height=800","hw.lcd.density=240",
            "hw.gpu.enabled=no","disk.dataPartition.size=512M","skin.name=480x800","skin.path=480x800"
        ]);
        Import(path);
    }

    internal record Guest(string Abi, int Api, string? Cpu)
    {
        public bool Old => Cpu != null || Abi is "armeabi" or "mips" || Api is > 0 and < 21;
        public bool Arm => Abi.StartsWith("arm");
        public bool Software => Old || Arm || RuntimeInformation.OSArchitecture != Architecture.X64;
    }

    public Guest Describe(string name)
    {
        var config = Path.Combine(Folder(name),"config.ini");
        var target = Property(config,"target") ?? Property(Path.Combine(AvdRoot,name+".ini"),"target") ?? "";
        int.TryParse(Regex.Match(target,@"\d+").Value,out int api);
        var abi = Property(config,"abi.type") ?? Property(config,"hw.cpu.arch") ?? "armeabi";
        return new Guest(abi switch { "arm" => "armeabi", "arm64" => "arm64-v8a", _ => abi },
            api, Property(config,"aehd.classic.cpu"));
    }

    internal ProcessStartInfo SoftwareCommand(string name, Guest guest)
    {
        var args = $"-avd {name} -no-snapshot";
        var arch = guest.Abi switch {
            "armeabi" or "armeabi-v7a" => "arm", "mips" => "mips", "arm64-v8a" => "arm64",
            "x86" => "x86", "x86_64" => "x86_64", _ => throw new IOException("Unsupported guest ABI: " + guest.Abi)
        };
        var classic = Path.Combine(Classic,$"emulator-{arch}.exe");
        var useClassic = guest.Old && File.Exists(classic);
        if (!useClassic && (guest.Cpu != null || arch == "mips" || guest.Abi == "armeabi"))
            throw new IOException($"Install SDK Tools 25.2.5 or import a classic folder containing emulator-{arch}.exe.");
        string exe = Emulator;
        if (useClassic)
        {
            exe = classic;
            args += " -gpu off";
            if (arch == "x86") args += " -accel off";
            if (arch == "arm")
            {
                var cpu = guest.Cpu ?? (guest.Abi == "armeabi-v7a" ? "cortex-a8" : "arm926");
                if (cpu is not ("arm926" or "arm1136" or "arm1176" or "cortex-a8"))
                    throw new IOException("Unknown classic ARM model.");
                args += $" -qemu -cpu {cpu}";
            }
        }
        else
        {
            args += " -accel off -gpu software -feature -Vulkan";
            if (arch == "arm64" && RuntimeInformation.OSArchitecture == Architecture.X64 && guest.Api >= 28)
            {
                exe = Path.Combine(Path.GetDirectoryName(Emulator)!,"qemu","windows-x86_64","qemu-system-aarch64.exe");
                args += " -qemu -machine type=virt -cpu max";
            }
        }
        var start = Command(exe,args);
        var root = useClassic ? Classic : Path.GetDirectoryName(Emulator)!;
        var lib = Path.Combine(root,useClassic ? "lib" : "lib64");
        start.Environment["ANDROID_EMULATOR_LAUNCHER_DIR"] = root;
        start.Environment["ANDROID_I_WANT_MY_TCG"] = "yes";
        start.Environment["ANDROID_SDK_HOME"] = Runtime;
        start.Environment["QT_QPA_PLATFORM_PLUGIN_PATH"] = Path.Combine(lib,"qt","plugins","platforms");
        start.Environment["PATH"] = string.Join(';',root,lib,Path.Combine(lib,"qt","lib"),
            Path.Combine(lib,"qt","bin"),start.Environment["PATH"]);
        return start;
    }
}
