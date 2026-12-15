using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Launcher;

internal record ImageFields(string Api, string Release, string Arch, string Flavor)
{
    public string Label => $"[API {Api}] [Android {Release}] [{Arch}] [{Flavor}]";
    public Version Level => new Version(Api.Split('-')[0] + (Api.Contains('.') ? "" : ".0"));
    public int Extension => int.TryParse(Api.Split("-ext").ElementAtOrDefault(1), out var n) ? n : 0;
}

internal record SystemImage(string Api, string Tag, string Abi, bool Installed)
{
    public string Label => Fields.Label;
    public ImageFields Fields => Classify(Api, AndroidVersion(Api), Abi, Name);

    internal static ImageFields Classify(string api, string version, string abi, string type)
    {
        var arch = abi switch {
            "armeabi" => "ARMv5", "armeabi-v7a" => "ARMv7", "arm64-v8a" => "ARM64",
            "mips" => "MIPS", _ => abi
        };
        return new(api, version, arch, type);
    }

    // SDK extensions retain the Android release of the base platform.
    private static string AndroidVersion(string api) => api.Split('-')[0] switch {
        "1" => "1.0", "2" => "1.1", "3" => "1.5", "4" => "1.6", "5" => "2.0",
        "6" => "2.0.1", "7" => "2.1", "8" => "2.2", "9" => "2.3", "10" => "2.3.3",
        "11" => "3.0", "12" => "3.1", "13" => "3.2", "14" => "4.0", "15" => "4.0.3",
        "16" => "4.1", "17" => "4.2", "18" => "4.3", "19" => "4.4", "20" => "4.4W",
        "21" => "5.0", "22" => "5.1", "23" => "6.0", "24" => "7.0", "25" => "7.1",
        "26" => "8.0", "27" => "8.1", "28" => "9", "29" => "10", "30" => "11",
        "31" => "12", "32" => "12L", "33" => "13", "34" => "14", "35" => "15",
        "36" or "36.0" or "36.1" => "16", "37" or "37.0" => "17", _ => "unknown"
    };

    public int Category => Tag switch { "google_apis_playstore" => 1, "default" => 2, "google_apis" => 3, "android-wear" => 5, "android-tv" => 6, "google-tv" => 7, _ => 8 };
    public string Name => Category switch { 1 => "Google Play (GMS)", 2 => "Pure AOSP", 3 => "Google APIs", 5 => "Wear OS", 6 => "Android TV", 7 => "Google TV", _ => "Android Automotive" };
    public string Package => $"system-images;android-{Api};{Tag};{Abi}";
    public string Description => Category switch {
        1 => "Play Store and Play services", 2 => "No Google services", 3 => "Play services without Play Store", _ => "SDK system image for " + Name
    };
}

internal sealed partial class AndroidSdk
{
    private static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    public string Root { get; private set; } = Environment.GetEnvironmentVariable("ANDROID_HOME")
        ?? Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT") ?? Path.Combine(Local, "Android", "Sdk");
    public string Emulator { get; private set; }
    public string Home { get; }
    public string Tools => Path.Combine(Root, "cmdline-tools", "latest", "bin");
    private static readonly Regex PackagePattern = new(
        @"^system-images[;/]android-(\d+(?:\.\d+)?(?:-ext\d+)?)[;/](google_apis_playstore|google_apis|default|android-wear|android-tv|google-tv|android-automotive)[;/](x86_64|x86|armeabi-v7a|armeabi|arm64-v8a|mips)(?=\s|\||$)");

    public AndroidSdk()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        // Published layout is app/ beside emulator/ and avd/. Support dotnet run too.
        while (dir.Parent != null && dir.Name != "app" && !File.Exists(Path.Combine(dir.FullName, "Launcher.csproj")))
            dir = dir.Parent;
        Home = dir.Parent?.FullName ?? AppContext.BaseDirectory;
        Root = Preference("sdk",Root);
        var saved = Path.Combine(Preference("modern", Path.Combine(Home,"emulator")), "emulator.exe");
        Emulator = Environment.GetEnvironmentVariable("AEHD_EMULATOR") ??
            (File.Exists(saved) ? saved : Path.Combine(Root, "emulator", "emulator.exe"));
    }

    public void SetRoot(string directory)
    {
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        if (!File.Exists(Path.Combine(path,"platform-tools","adb.exe")) ||
            !File.Exists(Path.Combine(path,"cmdline-tools","latest","bin","sdkmanager.bat")) ||
            !File.Exists(Path.Combine(path,"cmdline-tools","latest","bin","avdmanager.bat")))
            throw new IOException("Select an SDK containing platform-tools and Command-line Tools (latest).");
        var followSdk = Same(Emulator,Path.Combine(Root,"emulator","emulator.exe"));
        File.WriteAllText(Path.Combine(Runtime,"sdk.txt"),path);
        Root = path;
        if (followSdk) Emulator = Path.Combine(path,"emulator","emulator.exe");
    }

    public IEnumerable<SystemImage> Catalog(string listing)
    {
        var folder = Path.Combine(Root, "system-images");
        var local = Directory.Exists(folder)
            ? Directory.EnumerateDirectories(folder, "android-*")
                .SelectMany(api => Directory.EnumerateDirectories(api)
                    .SelectMany(tag => Directory.EnumerateDirectories(tag)
                        .Select(dir => $"system-images;{Path.GetFileName(api)};{Path.GetFileName(tag)};{Path.GetFileName(dir)}")))
            : [];
        return listing.Split('\n').Concat(local).Select(line => PackagePattern.Match(line.Trim()))
            .Where(m => m.Success).Select(m => new SystemImage(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value, false))
            .Distinct().Select(i => i with { Installed = IsInstalled(i) })
            .Where(i => i.Installed || listing.Contains(i.Package) || listing.Contains(i.Package.Replace(';','/')))
            .OrderByDescending(i => i.Installed)
            .ThenByDescending(i => new Version(i.Api.Split('-')[0] + ".0"))
            .ThenBy(i => i.Api.Contains('-')).ThenBy(i => i.Category);
    }

    private bool IsInstalled(SystemImage image)
    {
        var dir = Path.Combine(Root, image.Package.Replace(';', Path.DirectorySeparatorChar));
        return File.Exists(Path.Combine(dir, "system.img")) && File.Exists(Path.Combine(dir, "package.xml"));
    }

    private ProcessStartInfo Command(string file, string args)
    {
        if (!File.Exists(file)) throw new FileNotFoundException($"Missing {file}. Check ANDROID_HOME and SDK Command-line Tools (latest).");
        var batch = file.EndsWith(".bat");
        var start = new ProcessStartInfo {
            FileName = batch ? Path.Combine(Environment.SystemDirectory, "cmd.exe") : file,
            WorkingDirectory = Path.GetDirectoryName(file)!,
            Arguments = batch ? $"/d /c .\\{Path.GetFileName(file)} {args}" : args,
            UseShellExecute = false, CreateNoWindow = true
        };
        start.Environment["ANDROID_HOME"] = start.Environment["ANDROID_SDK_ROOT"] = Root;
        start.Environment["ANDROID_AVD_HOME"] = Directory.CreateDirectory(Path.Combine(Home, "avd")).FullName;
        start.Environment["ANDROID_USER_HOME"] = Directory.CreateDirectory(Path.Combine(Home, "runtime")).FullName;
        return start;
    }

    private async Task<string> Run(string path, string args, CancellationToken token,
        IProgress<string>? progress = null, string? input = null)
    {
        token.ThrowIfCancellationRequested();
        var start = Command(path, args);
        start.RedirectStandardInput = start.RedirectStandardError = start.RedirectStandardOutput = true;
        using var process = Process.Start(start) ?? throw new IOException("Cannot start SDK tool.");
        using var cancel = token.Register(() => {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
        });
        async Task<string> Read(StreamReader stream)
        {
            var output = new System.Text.StringBuilder();
            while (await stream.ReadLineAsync().ConfigureAwait(false) is string line)
            {
                output.AppendLine(line);
                if (line.Contains('%') || line.Contains("Downloading")) progress?.Report(line.Trim());
            }
            return output.ToString();
        }
        var stdout = Read(process.StandardOutput);
        var stderr = Read(process.StandardError);
        if (input != null) await process.StandardInput.WriteLineAsync(input);
        process.StandardInput.Close();
        await process.WaitForExitAsync();
        var result = await stdout;
        var error = await stderr;
        token.ThrowIfCancellationRequested();
        if (process.ExitCode != 0)
            throw new IOException(string.Join("\n", (result + "\n" + error).Split('\n',
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).TakeLast(8)));
        return result;
    }

    public Task<string> List(CancellationToken token) => Run(Path.Combine(Tools,"sdkmanager.bat"), "--list --include_obsolete", token);

    public async Task Install(SystemImage image, IProgress<string> progress, CancellationToken token)
    {
        if (!PackagePattern.IsMatch(image.Package)) throw new ArgumentException("Invalid system image.");
        await Run(Path.Combine(Tools,"sdkmanager.bat"), image.Package, token, progress);
        if (!IsInstalled(image)) throw new IOException("Installation incomplete. Check free space and SDK licenses.");
    }

    public async Task Create(SystemImage image, string name, string parent, CancellationToken token)
    {
        if (!IsInstalled(image) || !PackagePattern.IsMatch(image.Package)) throw new IOException("Install this image first.");
        if (!Regex.IsMatch(name, @"\A[A-Za-z0-9][A-Za-z0-9_-]{0,62}\z"))
            throw new ArgumentException("Start with a letter or digit. Use up to 63 letters, digits, underscores or hyphens.");
        if (!Directory.Exists(parent) || !Path.IsPathFullyQualified(parent))
            throw new IOException("Choose an existing parent folder.");
        var path = Path.Combine(Path.GetFullPath(parent), name + ".avd");
        if (path.IndexOfAny(['%', '"', '\r', '\n']) >= 0)
            throw new IOException("Choose a folder without percent signs or quotes.");
        EnsureAvailable(name, path);
        if (Path.Exists(path)) throw new IOException("That device folder already exists.");
        var device = int.Parse(Regex.Match(image.Api, @"^\d+").Value) < 21 ? "Nexus 4" : "pixel_6";
        await Run(Path.Combine(Tools,"avdmanager.bat"),
            $"create avd -n {name} -k {image.Package} --device \"{device}\" -p \"{path}\"", token, input: "no");
    }

    public string[] Devices() => Directory.EnumerateFiles(AvdRoot, "*.ini")
        .Select(path => Path.GetFileNameWithoutExtension(path))
        .Where(name => Regex.IsMatch(name, @"^[a-zA-Z0-9_][a-zA-Z0-9_.-]*$") &&
            File.Exists(Path.Combine(Folder(name), "config.ini"))).Order().ToArray();

    public async Task Check(CancellationToken token)
    {
        var output = await Run(Emulator, "-accel-check", token);
        if (!output.Contains("AEHD (version 2.2) is installed and usable"))
            throw new IOException($"AEHD 2.2 unavailable. {output.Trim()}");
    }

    public async Task Launch(string name, bool software, CancellationToken token, bool cold = false, bool wipe = false)
    {
        var guest = Describe(name);
        software |= guest.Software;
        if (!software) await Check(token);
        var start = software ? SoftwareCommand(name, guest) : Command(Emulator, $"-avd {name} -feature -WindowsHypervisorPlatform -accel on");
        if (cold || wipe)
        {
            var split = start.Arguments.IndexOf(" -qemu ",StringComparison.Ordinal);
            var options = (wipe ? " -wipe-data" : "") + (software ? "" : " -no-snapshot-load");
            start.Arguments = start.Arguments.Insert(split < 0 ? start.Arguments.Length : split,options);
        }
        using var process = Process.Start(start) ?? throw new IOException("Could not start the emulator.");
        await Task.Delay(1800);
        if (process.HasExited && process.ExitCode != 0)
            throw new IOException($"Emulator exited with code {process.ExitCode}. Check whether this device is already running.");
    }
}
