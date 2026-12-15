using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.VisualBasic.FileIO;

namespace Launcher;

internal static class LibrarySearch
{
    public static string Aliases(string abi, string? model = null) => abi.ToLowerInvariant() switch
    {
        "x64" or "x86_64" => "x64 x86_64 amd64",
        "x86" => "x86 i386 i686",
        "arm64-v8a" or "aarch64" or "arm64" => "arm64 arm64-v8a aarch64 armv8",
        "armeabi-v7a" => "arm32 armv7 armeabi-v7a cortex-a8",
        "armeabi" when model is "arm1176" or "arm1136" => "arm32 armv6 armeabi " + model,
        "armeabi" => "arm32 armv5 armeabi arm926",
        _ => abi
    };

    public static bool Matches(string query, string text)
    {
        var api = Regex.Match(query, @"\bapi[\s-]*(\d+)\b", RegexOptions.IgnoreCase);
        if (api.Success)
        {
            if (!Regex.IsMatch(text, $@"\bAPI {api.Groups[1].Value}\b", RegexOptions.IgnoreCase)) return false;
            query = query.Remove(api.Index, api.Length);
        }
        return query.Split(' ',StringSplitOptions.RemoveEmptyEntries).All(word =>
            text.Contains(word,StringComparison.OrdinalIgnoreCase));
    }
}

internal sealed partial class AndroidSdk
{
    public record EngineEntry(string Path, string Version, string Arch, bool Active, bool BuiltIn, bool Downloaded);
    private string EngineIndex => Path.Combine(Runtime,"engines.txt");
    private string Saved => Path.Combine(Home,"emulator");
    private string SdkEngine => Path.Combine(Root,"emulator");
    public static bool Same(string a,string b) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(a))
        .Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),StringComparison.OrdinalIgnoreCase);

    public void Remember(string folder, bool downloaded = false)
    {
        var entries = KnownEngines();
        entries[folder] = downloaded || entries.GetValueOrDefault(folder);
        SaveIndex(entries);
    }

    private Dictionary<string,bool> KnownEngines()
    {
        var entries = new Dictionary<string,bool>(StringComparer.OrdinalIgnoreCase);
        if (File.Exists(EngineIndex))
            foreach (var line in File.ReadLines(EngineIndex))
                if (line.Length > 2 && Path.IsPathFullyQualified(line[2..]))
                    entries[line[2..]] = line.StartsWith("D|");
        return entries;
    }

    private void SaveIndex(Dictionary<string,bool> entries) =>
        File.WriteAllLines(EngineIndex,entries.Select(e => (e.Value ? "D|" : "I|") + e.Key));

    public IEnumerable<EngineEntry> Engines()
    {
        var entries = KnownEngines();
        var active = Path.GetDirectoryName(Emulator)!;
        foreach (var dir in new[] { active,Classic,Saved,SdkEngine,Path.Combine(Home,"engines","25.2.5","tools") })
            if (File.Exists(Path.Combine(dir,"emulator.exe"))) entries.TryAdd(dir,false);
        foreach (var (path,managed) in entries)
        {
            var exe = Path.Combine(path,"emulator.exe");
            var arch = File.Exists(Path.Combine(path,"emulator-arm.exe")) ? "x86 classic" :
                Directory.Exists(Path.Combine(path,"qemu","windows-aarch64")) ||
                path.Contains("-aarch64",StringComparison.OrdinalIgnoreCase) ? "arm64" : "x64";
            yield return new(path,Revision(exe),arch,Same(path,active) || Same(path,Classic),
                Same(path,Saved) || Same(path,SdkEngine),managed || Same(path,Path.Combine(Home,"engines","25.2.5","tools")));
        }
    }

    public void RemoveEngine(EngineEntry entry, bool recycle)
    {
        var current = Engines().Single(e => Same(e.Path,entry.Path));
        if (current.BuiltIn) throw new IOException("The saved emulator and Android SDK are protected.");
        if (current.Active && !Same(Classic,current.Path))
            throw new IOException("Select a different emulator first.");
        if (recycle)
        {
            if (!current.Downloaded || !File.Exists(Path.Combine(current.Path,"emulator.exe")))
                throw new IOException("Only downloaded emulator folders can be recycled.");
            if (Devices().Any(IsLocked)) throw new IOException("Stop active virtual devices first.");
            Recycle(current.Path);
        }
        if (current.Active) File.Delete(Path.Combine(Runtime,"classic.txt"));
        var entries = KnownEngines();
        entries.Remove(entry.Path);
        SaveIndex(entries);
    }

    public static void Recycle(string path)
    {
        var dir = new DirectoryInfo(path);
        if (!dir.Exists || dir.Parent == null || dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("For moved packages, use Return to original location first. Links and drive roots cannot be recycled.");
        FileSystem.DeleteDirectory(dir.FullName,UIOption.OnlyErrorDialogs,RecycleOption.SendToRecycleBin,
            UICancelOption.ThrowException);
    }

    public string ImageDirectory(SystemImage image) =>
        Path.Combine(Root,image.Package.Replace(';',Path.DirectorySeparatorChar));

    public string DeviceImage(string name)
    {
        var relative = Property(Path.Combine(Folder(name),"config.ini"),"image.sysdir.1");
        return string.IsNullOrWhiteSpace(relative) ? "" : Path.GetFullPath(relative,Root);
    }

    public string[] Consumers(string image) => Devices().Where(n =>
        DeviceImage(n) is { Length: > 0 } dir && Same(dir,image)).ToArray();

    public void RequireUnused(string image)
    {
        var users = Consumers(image);
        if (users.Length > 0) throw new IOException("Image in use by " + string.Join(", ",users));
    }

    public async Task Uninstall(SystemImage image,CancellationToken token)
    {
        if (!PackagePattern.IsMatch(image.Package) || !IsInstalled(image)) throw new IOException("Invalid SDK package.");
        RequireUnused(ImageDirectory(image));
        if (new DirectoryInfo(ImageDirectory(image)).LinkTarget != null) throw new IOException("Return the linked image to the SDK before uninstalling.");
        await Run(Path.Combine(Tools,"sdkmanager.bat"),"--uninstall " + image.Package,token);
        if (IsInstalled(image)) throw new IOException("SDK Manager did not remove this package.");
    }

    public static string Size(string path)
    {
        var bytes = new DirectoryInfo(path).EnumerateFiles("*", new EnumerationOptions {
            RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint
        }).Sum(f => f.Length);
        return bytes >= 1073741824 ? $"{bytes/1073741824d:F2} GiB" : $"{bytes/1048576d:F1} MiB";
    }
}
