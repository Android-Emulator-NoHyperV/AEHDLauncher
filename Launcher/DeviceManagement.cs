using System.Text.RegularExpressions;

namespace Launcher;

internal sealed partial class AndroidSdk
{
    public string Setting(string device,string key,string fallback) =>
        Property(Path.Combine(Folder(device),"config.ini"),key) ?? fallback;

    public bool IsLocked(string name)
    {
        var path = Folder(name);
        if (!Directory.Exists(path)) return false;
        foreach(var entry in Directory.EnumerateFileSystemEntries(path,"*.lock"))
        {
            if (Directory.Exists(entry)) return true;
            try { using var handle = File.Open(entry,FileMode.Open,FileAccess.Read,FileShare.None); }
            catch(IOException) { return true; }
            catch(UnauthorizedAccessException) { return true; }
        }
        return false;
    }

    public void RequireStopped(string name)
    {
        if (!Devices().Contains(name) || IsLocked(name))
            throw new IOException($"Stop {name} and wait for it to close before continuing.");
    }

    public void RemoveDevice(string name,bool recycle)
    {
        RequireStopped(name);
        var folder = Folder(name);
        if (recycle)
        {
            if (!folder.EndsWith(".avd",StringComparison.OrdinalIgnoreCase) ||
                !File.Exists(Path.Combine(folder,"config.ini")))
                throw new IOException("Invalid AVD directory.");
            Recycle(folder);
        }
        File.Delete(Path.Combine(AvdRoot,name + ".ini"));
    }

    private static void UpdateIni(string file,Dictionary<string,string> values)
    {
        var lines = File.ReadAllLines(file).Where(line => !values.ContainsKey(line.Split('=',2)[0].Trim()));
        var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllLines(temp,lines.Concat(values.Select(k => $"{k.Key}={k.Value}")));
            File.Move(temp,file,true);
        }
        finally { File.Delete(temp); }
    }

    public void Configure(string name,string label,int cores,int memory,int width,int height,int density,string gpu)
    {
        RequireStopped(name);
        if (string.IsNullOrWhiteSpace(label) || label.IndexOfAny(['\n','\r']) >= 0 || cores is < 1 or > 32 ||
            memory is < 128 or > 65536 || width is < 120 or > 8192 || height is < 120 or > 8192 ||
            density is < 72 or > 960 || gpu is not ("auto" or "host" or "software" or "off"))
            throw new ArgumentException("Check the device name, CPU, memory, display and graphics settings.");
        UpdateIni(Path.Combine(Folder(name),"config.ini"),new() {
            ["avd.ini.displayname"]=label, ["hw.cpu.ncore"]=cores.ToString(), ["hw.ramSize"]=memory.ToString(),
            ["hw.lcd.width"]=width.ToString(), ["hw.lcd.height"]=height.ToString(),
            ["hw.lcd.density"]=density.ToString(), ["hw.gpu.mode"]=gpu,
            ["hw.gpu.enabled"]=gpu == "off" ? "no" : "yes",
            ["skin.name"]=$"{width}x{height}", ["skin.path"]=$"{width}x{height}"
        });
    }

    public void DuplicateProfile(string source,string name,string parent)
    {
        RequireStopped(source);
        if (!Regex.IsMatch(name,@"\A[a-zA-Z0-9][a-zA-Z0-9_-]{0,62}\z") || !Directory.Exists(parent))
            throw new ArgumentException("Choose an existing folder and a unique alphanumeric device ID.");
        var target = Path.Combine(parent,name+".avd");
        EnsureAvailable(name,target);
        if (Path.Exists(target)) throw new IOException("Destination already exists.");
        var original = Path.Combine(Folder(source),"config.ini");
        var destination = Path.Combine(target,"config.ini");
        Directory.CreateDirectory(target);
        try
        {
            // Reuse the read-only system image. Never share writable data or SD card paths.
            File.WriteAllLines(destination, File.ReadLines(original).Where(line => {
                var key = line.Split('=',2)[0].Trim();
                return !key.EndsWith(".path",StringComparison.OrdinalIgnoreCase) &&
                    !key.StartsWith("snapshot.",StringComparison.OrdinalIgnoreCase) &&
                    !key.StartsWith("fastboot.",StringComparison.OrdinalIgnoreCase);
            }));
            UpdateIni(destination,new() {
                ["AvdId"]=name, ["avd.ini.displayname"]=name, ["fastboot.forceColdBoot"]="yes",
                ["target"]=Property(Path.Combine(AvdRoot,source+".ini"),"target") ?? $"android-{Describe(source).Api}"
            });
            Import(target);
        }
        catch
        {
            File.Delete(destination);
            if (!Directory.EnumerateFileSystemEntries(target).Any()) Directory.Delete(target);
            throw;
        }
    }

    private string Adb => Path.Combine(Root,"platform-tools","adb.exe");
    public async Task<Dictionary<string,string>> Online(CancellationToken ct)
    {
        var found = new Dictionary<string,string>();
        if (!File.Exists(Adb)) return found;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(6));
        try
        {
            var devices = await Run(Adb,"devices",timeout.Token);
            foreach (Match match in Regex.Matches(devices,@"(?m)^(emulator-\d+)\s+device\b"))
            {
                var serial = match.Groups[1].Value;
                var avd = (await Run(Adb,$"-s {serial} emu avd name",timeout.Token))
                    .Split(['\r','\n'],StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
                if (avd != null && Devices().Contains(avd)) found[avd]=serial;
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is IOException or OperationCanceledException) { }
        return found;
    }

    public async Task<string> Control(string name,string serial,string action,string snapshot,CancellationToken ct)
    {
        if (!(await Online(ct)).TryGetValue(name,out var actual) || actual != serial)
            throw new IOException("The running device changed. Refresh before trying again.");
        if (action is "save" or "load" or "del" && !Regex.IsMatch(snapshot,@"\A[a-zA-Z0-9_-]{1,64}\z"))
            throw new ArgumentException("Use letters, digits, hyphens or underscores for snapshot names.");
        var command = action switch {
            "stop" => "emu kill", "restart" => "reboot", "list" => "emu avd snapshot list",
            "save" or "load" or "del" => $"emu avd snapshot {action} {snapshot}",
            _ => throw new ArgumentException("Unknown device command.")
        };
        var result = await Run(Adb,$"-s {serial} {command}",ct);
        if (result.Contains("KO:")) throw new IOException(result);
        return result.Trim();
    }
}
