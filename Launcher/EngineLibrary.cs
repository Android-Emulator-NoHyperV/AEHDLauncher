using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Launcher;

internal sealed partial class AndroidSdk
{
    public string Runtime => Directory.CreateDirectory(Path.Combine(Home, "runtime")).FullName;
    private string Preference(string key, string fallback)
    {
        var file = Path.Combine(Runtime, key + ".txt");
        if (!File.Exists(file)) return fallback;
        var path = File.ReadAllText(file).Trim();
        return Directory.Exists(path) ? path : fallback;
    }

    public string Classic => Preference("classic", Path.Combine(Home, "engines", "25.2.5", "tools"));
    public string DownloadRoot => Preference("downloads", Path.Combine(Home, "engines"));
    public string EngineInfo => $"Emulator {Revision(Emulator)}  ·  Classic {Revision(Path.Combine(Classic, "emulator.exe"))}";
    private static string Revision(string exe) => !File.Exists(exe) ? "unavailable" :
        Property(Path.Combine(Path.GetDirectoryName(exe)!, "source.properties"), "Pkg.Revision") ?? "custom";

    public bool SelectEngine(string folder)
    {
        folder = Path.GetFullPath(folder);
        if (!File.Exists(Path.Combine(folder, "emulator.exe")))
            throw new IOException("Choose the folder containing emulator.exe.");
        bool classic = File.Exists(Path.Combine(folder,"emulator-arm.exe")) ||
                       File.Exists(Path.Combine(folder,"emulator-mips.exe"));
        if (!classic && !Directory.Exists(Path.Combine(folder, "qemu")))
            throw new IOException("The emulator's qemu folder is missing.");
        Remember(folder);
        File.WriteAllText(Path.Combine(Runtime, classic ? "classic.txt" : "modern.txt"), folder);
        if (!classic) Emulator = Path.Combine(folder, "emulator.exe");
        return classic;
    }

    public static readonly EmulatorBuild ClassicTools = new("25.2.5","Classic SDK Tools","x86","3567187",
        "https://dl.google.com/android/repository/tools_r25.2.5-windows.zip",
        "DA1A0BD9BB358CB52A8FC0A553A060428EFE11151E69B9EA7A5CBACB27CF1C7C");

    private static readonly HttpClient Downloads = new() { Timeout = TimeSpan.FromMinutes(30) };

    public static async Task<string> Extract(string url, string sha, string target, IProgress<string> progress,
        CancellationToken token)
    {
        if (Directory.Exists(target)) throw new IOException("Destination already exists. Import the existing folder or choose another location.");
        var parent = Directory.CreateDirectory(Path.GetDirectoryName(target)!).FullName;
        var temp = Directory.CreateDirectory(Path.Combine(parent, ".download-" + Guid.NewGuid().ToString("N"))).FullName;
        var file = Path.Combine(temp, "package.zip");
        var content = Path.Combine(temp, "contents");
        try
        {
            using var response = await Downloads.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var length = response.Content.Headers.ContentLength;
            await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var output = File.Create(file))
            {
                var buffer = new byte[131072];
                long reported = -1;
                while (await stream.ReadAsync(buffer, token).ConfigureAwait(false) is int read && read > 0)
                {
                    hash.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                    long mb = output.Position >> 20;
                    if (mb != reported)
                    {
                        reported = mb;
                        progress.Report($"Downloaded {mb} MiB" + (length.HasValue ? $" of {length >> 20} MiB" : ""));
                    }
                }
            }
            if (!sha.Equals(Convert.ToHexString(hash.GetHashAndReset()), StringComparison.OrdinalIgnoreCase))
                throw new IOException("Archive SHA-256 mismatch. Nothing was installed.");
            progress.Report("Verified SHA-256. Extracting files...");
            await Task.Run(() => ZipFile.ExtractToDirectory(file, content), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            Directory.Move(content, target);
            return target;
        }
        finally { Directory.Delete(temp, recursive: true); }
    }

    public async Task<string> DownloadEngine(EmulatorBuild build, string parent, IProgress<string> progress, CancellationToken token)
    {
        if ((!build.Tools && !Regex.IsMatch(build.Build, @"^\d+$")) || !Regex.IsMatch(build.Version, @"^\d+(\.\d+)*$"))
            throw new IOException("Invalid emulator version.");
        var folder = build.Tools ? build.Version : $"{build.Version}-{build.Build}-{build.Architecture}";
        var target = await Extract(build.Url, build.Sha256, Path.Combine(parent,folder), progress,token);
        File.WriteAllText(Path.Combine(Runtime,"downloads.txt"), parent);
        var engine = Directory.EnumerateFiles(target, "emulator.exe", SearchOption.AllDirectories)
            .Select(Path.GetDirectoryName).FirstOrDefault() ?? throw new IOException($"No emulator.exe in {target}.");
        Remember(engine,true);
        return engine;
    }
}
