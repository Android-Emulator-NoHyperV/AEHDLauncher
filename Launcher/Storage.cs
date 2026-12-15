using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Launcher;

internal sealed partial class AndroidSdk
{
    public record Asset(string Kind,string Id,string Folder);
    private record BackupHeader(string Kind,string Id,string Source,string? Target);

    public Asset DeviceAsset(string name) => new("device",name,Folder(name));
    public Asset ImageAsset(SystemImage image) => new("image",image.Package,ImageDirectory(image));
    public Asset EngineAsset(EngineEntry entry) => new("engine","emulator-" + entry.Version + "-" + entry.Arch.Replace(' ','-'),entry.Path);
    public Asset ClassicAsset(Legacy item) => new("classic",Path.GetFileNameWithoutExtension(item.Zip),SampleRoot(item));

    private static string Physical(string path) => new DirectoryInfo(path).ResolveLinkTarget(true)?.FullName ?? path;
    private static bool Inside(string path,string root) => Same(path,root) ||
        Path.GetFullPath(path).StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) +
            Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
    private static string SafeLeaf(string name)
    {
        if (!Regex.IsMatch(name,@"\A[a-zA-Z0-9_][a-zA-Z0-9_.-]*\z") || name.EndsWith('.'))
            throw new IOException("Invalid folder name in backup.");
        return name;
    }

    private void CheckStorage(Asset asset)
    {
        if (!Directory.Exists(asset.Folder)) throw new DirectoryNotFoundException(asset.Folder);
        if (asset.Kind == "device")
        {
            RequireStopped(asset.Id);
            if (!Same(Folder(asset.Id),asset.Folder) || !asset.Folder.EndsWith(".avd",StringComparison.OrdinalIgnoreCase))
                throw new IOException("Device path changed. Refresh first.");
        }
        if (asset.Kind == "engine" && Devices().Any(IsLocked))
            throw new IOException("Stop all devices before managing emulator files.");
        if (asset.Kind is "image" or "classic" && Devices().Any(n =>
            DeviceImage(n) is { Length: > 0 } dir && Inside(dir,asset.Folder) && IsLocked(n)))
            throw new IOException("A device using this image is busy.");
    }

    private static IEnumerable<string> Files(string root)
    {
        foreach (var entry in new DirectoryInfo(root).EnumerateFileSystemInfos())
        {
            if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Linked files inside this folder cannot be copied safely: " + entry.Name);
            if (entry is DirectoryInfo)
                foreach (var file in Files(entry.FullName)) yield return file;
            else yield return entry.FullName;
        }
    }

    public async Task<string> Backup(Asset asset,string parent,CancellationToken ct)
    {
        CheckStorage(asset);
        var source = Physical(asset.Folder);
        if (Inside(parent,source) || Inside(parent,asset.Folder)) throw new IOException("Choose a backup directory outside the source.");
        var label = SafeLeaf(asset.Id.Replace(';','-'));
        var path = Path.Combine(parent,$"{asset.Kind}-{label}-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.aehd.zip");
        var temp = path + ".partial";
        try
        {
            using (var zip = ZipFile.Open(temp,ZipArchiveMode.Create))
            {
                var header = new BackupHeader(asset.Kind,asset.Id,source,asset.Kind == "device" ?
                    Property(Path.Combine(AvdRoot,asset.Id+".ini"),"target") : null);
                await using (var output = zip.CreateEntry("manifest.json").Open())
                    await JsonSerializer.SerializeAsync(output,header,cancellationToken:ct);
                foreach (var file in Files(source))
                {
                    ct.ThrowIfCancellationRequested();
                    var key = Path.GetRelativePath(source,file).Replace('\\','/');
                    if (asset.Kind == "device" && (key.EndsWith(".lock") || key == "hardware-qemu.ini")) continue;
                    await using var input = File.OpenRead(file);
                    await using var output = zip.CreateEntry("files/" + key,CompressionLevel.Fastest).Open();
                    await input.CopyToAsync(output,ct);
                }
            }
            CheckStorage(asset);
            File.Move(temp,path);
            return path;
        }
        finally { File.Delete(temp); }
    }

    private string RestoreFolder(BackupHeader header,string parent)
    {
        if (header.Kind == "image")
        {
            var m = PackagePattern.Match(header.Id);
            if (!m.Success || m.Length != header.Id.Length || header.Id.Contains('/')) throw new IOException("Invalid SDK image ID.");
            return Path.Combine(Root,header.Id.Replace(';','\\'));
        }
        if (header.Kind == "classic")
            return SampleRoot(Samples.Single(item => Path.GetFileNameWithoutExtension(item.Zip)==header.Id));
        if (header.Kind is not ("engine" or "device")) throw new IOException("Unsupported backup type.");
        var id = SafeLeaf(header.Id);
        string Candidate(string name) => Path.Combine(parent,name + (header.Kind=="device" ? ".avd" : ""));
        string name = id;
        for (var i=1; Path.Exists(Candidate(name)) || (header.Kind=="device" && File.Exists(Path.Combine(AvdRoot,name+".ini")));i++)
            name = $"{id}_restored{i}";
        return Candidate(name);
    }

    public async Task<string> Restore(string archive,string parent,CancellationToken ct)
    {
        using var zip = ZipFile.OpenRead(archive);
        var meta = zip.GetEntry("manifest.json");
        if (meta == null || meta.Length > 16384) throw new IOException("Missing or invalid AEHD backup manifest.");
        using var stream = meta.Open();
        var header = JsonSerializer.Deserialize<BackupHeader>(stream) ?? throw new IOException("Invalid backup.");
        var target = RestoreFolder(header,parent);
        if (Path.Exists(target)) throw new IOException("Already installed: " + target);
        var stage = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(target)!,".restore-"+Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            foreach (var entry in zip.Entries)
            {
                if (entry == meta) continue;
                if (!entry.FullName.StartsWith("files/") || entry.FullName.Contains(':') ||
                    entry.FullName.Split('/','\\').Any(p => p is "." or ".." or ""))
                    throw new IOException("Unsafe path in archive.");
                var file = Path.GetFullPath(Path.Combine(stage,entry.FullName[6..]));
                if (!Inside(file,stage)) throw new IOException("Invalid backup path.");
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                await using var output = new FileStream(file,FileMode.CreateNew,FileAccess.Write);
                await using var input = entry.Open();
                await input.CopyToAsync(output,ct);
            }
            var required = header.Kind switch { "device" => "config.ini","engine" => "emulator.exe",
                "classic" => Path.GetRelativePath(target,SampleFolder(Samples.Single(i => Same(SampleRoot(i),target)))),
                _ => "system.img" };
            if (header.Kind=="classic") required = Path.Combine(required,"system.img");
            if (!File.Exists(Path.Combine(stage,required))) throw new IOException("Backup missing " + required);
            if (header.Kind=="device")
            {
                var id = Path.GetFileNameWithoutExtension(target);
                Retarget(stage,header.Source,target);
                var changes = new Dictionary<string,string> { ["AvdId"]=id, ["fastboot.forceColdBoot"]="yes" };
                if (id!=header.Id) changes["avd.ini.displayname"]=id;
                if (header.Target != null && Regex.IsMatch(header.Target,@"\Aandroid-[\w.-]+\z")) changes["target"]=header.Target;
                UpdateIni(Path.Combine(stage,"config.ini"), changes);
                var image = Property(Path.Combine(stage,"config.ini"),"image.sysdir.1");
                if (image == null || !File.Exists(Path.Combine(Root,image,"system.img")))
                    throw new IOException("Restore the device's system image first: " + image);
            }
            ct.ThrowIfCancellationRequested();
            Directory.Move(stage,target);
            if (header.Kind=="device") Import(target);
            if (header.Kind=="engine") Remember(target);
            return target;
        }
        finally { if (Directory.Exists(stage)) Directory.Delete(stage,true); }
    }

    private static void Retarget(string folder,string oldPath,string newPath)
    {
        if (!Path.IsPathFullyQualified(oldPath) || oldPath.Length < 4 || oldPath.IndexOfAny(['\r','\n']) >= 0)
            throw new IOException("Invalid source path.");
        var file = Path.Combine(folder,"config.ini");
        var original = File.ReadAllText(file);
        var updated = original.Replace(oldPath + "\\",newPath + "\\",StringComparison.OrdinalIgnoreCase)
            .Replace(oldPath.Replace('\\','/') + "/",newPath.Replace('\\','/') + "/",StringComparison.OrdinalIgnoreCase);
        if (updated == original) return;
        var tmp = file + "." + Guid.NewGuid().ToString("N");
        File.WriteAllText(tmp,updated);
        File.Move(tmp,file,true);
    }

    private static void Junction(string link,string target)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe")) {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true
        };
        start.ArgumentList.Add("-NoProfile");
        start.ArgumentList.Add("-NonInteractive");
        start.ArgumentList.Add("-Command");
        start.ArgumentList.Add("New-Item -ItemType Junction -Path $env:AEHD_LINK -Target $env:AEHD_TARGET -ErrorAction Stop | Out-Null");
        start.Environment["AEHD_LINK"]=link;
        start.Environment["AEHD_TARGET"]=target;
        using var cmd = Process.Start(start) ?? throw new IOException("Unable to create SDK junction.");
        var error = cmd.StandardError.ReadToEnd();
        cmd.WaitForExit();
        if (cmd.ExitCode!=0 || !Same(Physical(link),target)) throw new IOException("Cannot create SDK junction. " + error);
    }

    private string LinkRecord(string path) => Path.Combine(Runtime,"move-" +
        Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant()))) + ".txt");

    public bool IsRelocated(string path)
    {
        var file = LinkRecord(path);
        return File.Exists(file) && new DirectoryInfo(path).LinkTarget != null &&
            Same(Physical(path),File.ReadAllText(file));
    }

    public async Task<string> MoveAsset(Asset asset,string parent,CancellationToken ct)
    {
        CheckStorage(asset);
        var logical = Path.TrimEndingDirectorySeparator(asset.Folder);
        var linked = new DirectoryInfo(logical).LinkTarget != null;
        if (linked && (asset.Kind=="device" || !IsRelocated(logical)))
            throw new IOException("Cannot relocate a link created outside this launcher.");
        var source = linked ? Physical(logical) : logical;
        var returning = linked && parent.Length == 0;
        if (returning) parent=Path.GetDirectoryName(logical)!;
        if (new DirectoryInfo(source).Parent == null || !Path.IsPathFullyQualified(parent) ||
            Inside(parent,source) || Inside(parent,logical) || Inside(Physical(parent),source))
            throw new IOException("Choose a separate destination folder.");
        if (asset.Kind=="engine" && Engines().Single(e => Same(e.Path,logical)).BuiltIn)
            throw new IOException("The saved emulator and SDK installation stay in place.");
        if (asset.Kind=="device" && !File.Exists(Path.Combine(source,"config.ini"))) throw new IOException("Invalid device.");
        var leaf = asset.Kind=="device" ? Path.GetFileName(source) : SafeLeaf(asset.Id.Replace(';','-'));
        var target = returning ? logical : Path.Combine(parent,leaf);
        if (Inside(target,source) || (!returning && Path.Exists(target)) || !Directory.Exists(parent))
            throw new IOException("Choose another folder outside the source with no conflicting files.");
        var stage = Directory.CreateDirectory(Path.Combine(parent,".move-"+Guid.NewGuid().ToString("N"))).FullName;
        var original = source+".moving-"+Guid.NewGuid().ToString("N");
        try
        {
            foreach (var file in Files(source))
            {
                var destination = Path.Combine(stage,Path.GetRelativePath(source,file));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                await using var input = File.OpenRead(file);
                await using (var output = new FileStream(destination,FileMode.CreateNew,FileAccess.Write))
                    await input.CopyToAsync(output,ct);
                input.Position=0;
                await using var copy = File.OpenRead(destination);
                var first = await SHA256.HashDataAsync(input,ct);
                var second = await SHA256.HashDataAsync(copy,ct);
                if (!first.SequenceEqual(second))
                    throw new IOException("Copy verification failed.");
            }
            if (asset.Kind=="device") Retarget(stage,source,target);
            CheckStorage(asset);
            ct.ThrowIfCancellationRequested();
            if (linked && !IsRelocated(logical)) throw new IOException("Link target changed.");
            if (linked) Directory.Delete(logical);
            try
            {
                Directory.Move(source,original);
                Directory.Move(stage,target);
                if (asset.Kind=="device")
                    UpdateIni(Path.Combine(AvdRoot,asset.Id+".ini"),new() { ["path"]=target, ["path.rel"]="" });
                else if (returning) File.Delete(LinkRecord(logical));
                else
                {
                    Junction(logical,target);
                    File.WriteAllText(LinkRecord(logical),target);
                }
            }
            catch
            {
                if (!Directory.Exists(stage) && Directory.Exists(target)) Directory.Move(target,stage);
                if (new DirectoryInfo(logical).LinkTarget != null && Same(Physical(logical),target)) Directory.Delete(logical);
                if (Directory.Exists(original)) Directory.Move(original,source);
                if (linked && !Path.Exists(logical)) Junction(logical,source);
                throw;
            }
            Recycle(original);
            return target;
        }
        finally { if (Directory.Exists(stage)) Directory.Delete(stage,true); }
    }
}
