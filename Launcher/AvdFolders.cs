using System.Text.RegularExpressions;

namespace Launcher;

internal sealed partial class AndroidSdk
{
    public string AvdRoot => Directory.CreateDirectory(Path.Combine(Home, "avd")).FullName;

    private static string? Property(string file, string key)
    {
        if (!File.Exists(file)) return null;
        foreach (var line in File.ReadLines(file))
        {
            var parts = line.Split('=', 2);
            if (parts.Length == 2 && parts[0].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                return parts[1].Trim();
        }
        return null;
    }

    public string Folder(string name) => Property(Path.Combine(AvdRoot, name + ".ini"), "path")
        ?? Path.Combine(AvdRoot, name + ".avd");

    private void EnsureAvailable(string name, string path)
    {
        if (File.Exists(Path.Combine(AvdRoot, name + ".ini")))
            throw new IOException($"A device named {name} is already registered.");
        foreach (var ini in Directory.EnumerateFiles(AvdRoot, "*.ini"))
        {
            var other = Property(ini, "path");
            if (Path.IsPathFullyQualified(other ?? "") &&
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(other!)).Equals(path, StringComparison.OrdinalIgnoreCase))
                throw new IOException("This folder is already registered.");
        }
    }

    public void Import(string folder)
    {
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var config = Path.Combine(path, "config.ini");
        if (!path.EndsWith(".avd", StringComparison.OrdinalIgnoreCase) || !File.Exists(config))
            throw new IOException("Select the .avd folder containing config.ini.");
        var name = Property(config,"AvdId") ?? Path.GetFileNameWithoutExtension(path);
        if (!Regex.IsMatch(name, @"\A[A-Za-z0-9_][A-Za-z0-9_.-]*\z"))
            throw new IOException("The AVD needs a valid Android device ID.");
        var image = Property(config, "image.sysdir.1")?.Replace('/', '\\').TrimEnd('\\');
        if (string.IsNullOrWhiteSpace(image))
            throw new IOException("Missing image.sysdir.1 in config.ini.");
        var target = Property(config, "target") ?? Property(Path.ChangeExtension(path, ".ini"), "target")
            ?? Regex.Match(image, @"(?:^|\\)(android-[\w.-]+)\\").Groups[1].Value;
        if (target.Length == 0) throw new IOException("Cannot determine the Android target from config.ini.");
        if (!File.Exists(Path.Combine(Root, image, "system.img")))
            throw new IOException($"Install the matching system image first: {image}");
        EnsureAvailable(name, path);
        using var output = new StreamWriter(new FileStream(Path.Combine(AvdRoot, name + ".ini"),
            FileMode.CreateNew, FileAccess.Write));
        output.WriteLine("avd.ini.encoding=UTF-8");
        output.WriteLine($"path={path}");
        output.WriteLine($"target={target}");
    }
}
