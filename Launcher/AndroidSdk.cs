using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Launcher;

internal record SystemImage(string Api, string Tag, bool Installed)
{
    public int Category => Tag switch { "google_apis_playstore" => 1, "default" => 2, _ => 3 };
    public string Name => Category switch { 1 => "Google Play (GMS)", 2 => "Pure AOSP", _ => "Google APIs" };
    public string Package => $"system-images;android-{Api};{Tag};x86_64";
    public string Description => Category switch {
        1 => "Play Store and Play services", 2 => "No Google services", _ => "Play services without Play Store"
    };
}

internal sealed class AndroidSdk
{
    private static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    public string Root { get; } = Environment.GetEnvironmentVariable("ANDROID_HOME")
        ?? Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT") ?? Path.Combine(Local, "Android", "Sdk");
    public string Emulator { get; }
    public string Home { get; }
    public string Tools => Path.Combine(Root, "cmdline-tools", "latest", "bin");
    private static readonly Regex PackagePattern = new(
        @"^system-images[;/]android-(\d+(?:\.\d+)?(?:-ext\d+)?)[;/](google_apis_playstore|google_apis|default)[;/]x86_64(?=\s|\||$)");

    public AndroidSdk()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        // Published layout is app/ beside emulator/ and avd/. Support dotnet run too.
        while (dir.Parent != null && dir.Name != "app" && !File.Exists(Path.Combine(dir.FullName, "Launcher.csproj")))
            dir = dir.Parent;
        Home = dir.Parent?.FullName ?? AppContext.BaseDirectory;
        var saved = Path.Combine(Home, "emulator", "emulator.exe");
        Emulator = Environment.GetEnvironmentVariable("AEHD_EMULATOR") ??
            (File.Exists(saved) ? saved : Path.Combine(Root, "emulator", "emulator.exe"));
    }

    public IEnumerable<SystemImage> Catalog(string listing)
    {
        var folder = Path.Combine(Root, "system-images");
        var local = Directory.Exists(folder)
            ? Directory.EnumerateDirectories(folder, "android-*")
                .SelectMany(api => Directory.EnumerateDirectories(api)
                    .Select(tag => $"system-images;{Path.GetFileName(api)};{Path.GetFileName(tag)};x86_64"))
            : [];
        return listing.Split('\n').Concat(local).Select(line => PackagePattern.Match(line.Trim()))
            .Where(m => m.Success).Select(m => new SystemImage(m.Groups[1].Value, m.Groups[2].Value, false))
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
        start.Environment["ANDROID_HOME"] = Root;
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

    public Task<string> List(CancellationToken token) => Run(Path.Combine(Tools,"sdkmanager.bat"), "--list", token);

    public async Task Install(SystemImage image, IProgress<string> progress, CancellationToken token)
    {
        if (!PackagePattern.IsMatch(image.Package)) throw new ArgumentException("Invalid system image.");
        await Run(Path.Combine(Tools,"sdkmanager.bat"), image.Package, token, progress);
        if (!IsInstalled(image)) throw new IOException("Installation incomplete. Check free space and SDK licenses.");
    }

    public async Task Create(SystemImage image, string name, CancellationToken token)
    {
        if (!IsInstalled(image) || !PackagePattern.IsMatch(image.Package)) throw new IOException("Install this image first.");
        if (!Regex.IsMatch(name, @"\A[A-Za-z0-9][A-Za-z0-9_-]{0,62}\z"))
            throw new ArgumentException("Start with a letter or digit. Use up to 63 letters, digits, underscores or hyphens.");
        await Run(Path.Combine(Tools,"avdmanager.bat"),
            $"create avd -n {name} -k {image.Package} --device pixel_6", token, input: "no");
    }

    public async Task<string[]> Devices(CancellationToken token) =>
        (await Run(Emulator, "-list-avds", token)).Split('\n', StringSplitOptions.TrimEntries)
            .Where(s => Regex.IsMatch(s, @"^[a-zA-Z0-9_.-]+$")).ToArray();

    public async Task Check(CancellationToken token)
    {
        var output = await Run(Emulator, "-accel-check", token);
        if (!output.Contains("AEHD (version 2.2) is installed and usable"))
            throw new IOException($"AEHD 2.2 unavailable. {output.Trim()}");
    }

    public async Task Launch(string name, CancellationToken token)
    {
        await Check(token);
        var start = Command(Emulator, $"-avd {name} -feature -WindowsHypervisorPlatform -accel on");
        using var process = Process.Start(start) ?? throw new IOException("Could not start the emulator.");
        await Task.Delay(1800);
        if (process.HasExited && process.ExitCode != 0)
            throw new IOException($"Emulator exited with code {process.ExitCode}. Check whether this device is already running.");
    }
}
