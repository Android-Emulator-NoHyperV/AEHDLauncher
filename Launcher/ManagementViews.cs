using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage;

namespace Launcher;

public sealed partial class MainWindow
{
    private bool changingView;
    private Dictionary<string,string> online = new();
    private bool Match(string text) => LibrarySearch.Matches(Search.Text,text);

    private void Option(MenuFlyout menu,string caption,Func<Task> action)
    {
        var item = new MenuFlyoutItem { Text = caption };
        item.Click += async (_,_) => {
            if (operation != null) return;
            try { await action(); }
            catch (Exception ex) { Status.Text = ex.Message; }
        };
        menu.Items.Add(item);
    }

    private async Task Details(string title,string message)
    {
        await new ContentDialog { XamlRoot = Root.XamlRoot, Title = title, CloseButtonText = "Close",
            Content = new ScrollViewer { MaxHeight = 360, Content = new TextBlock {
                Text = message, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true
            } }
        }.ShowAsync();
    }

    private MenuFlyout FolderMenu(string path,string description)
    {
        var menu = new MenuFlyout();
        Option(menu,"Details and storage",async () => {
            var size = Directory.Exists(path) ? await Task.Run(() => AndroidSdk.Size(path)) : "Folder missing";
            await Details("Details",$"{description}\n\n{path}\n\nFile sizes: {size}");
        });
        Option(menu,"Open folder",async () =>
            await Windows.System.Launcher.LaunchFolderAsync(await StorageFolder.GetFolderFromPathAsync(path)));
        return menu;
    }

    private async Task ShowUsers(string path)
    {
        var names = sdk.Consumers(path);
        await Details("Devices using this image",names.Length == 0 ? "No registered devices." : string.Join("\n",names));
    }

    private MenuFlyout? ImageMenu(SystemImage image)
    {
        if (!image.Installed) return null;
        var path = sdk.ImageDirectory(image);
        var menu = FolderMenu(path,image.Package);
        StorageOptions(menu,image);
        Option(menu,"Show linked devices",() => ShowUsers(path));
        Option(menu,"Check for updates",async () => {
            if (!await Ask("Update SDK image?",image.Package + "\nSDK Manager will install the latest available revision for this package.","Update")) return;
            if (sdk.Consumers(path).Any(n => online.ContainsKey(n) || sdk.IsLocked(n)))
                throw new IOException("Stop devices using this image before updating.");
            await Busy("Checking package...",async ct => {
                await sdk.Install(image,DownloadProgress(ct),ct);
                Status.Text = "SDK Manager finished updating " + image.Package;
                await RenderImages();
            },true);
        });
        Option(menu,"Uninstall image...",async () => {
            sdk.RequireUnused(path);
            if (!await Ask("Uninstall SDK image?", $"{path}\n\nThis removes the package from your shared Android SDK. Devices outside this launcher may depend on it.","Uninstall")) return;
            await Busy("Removing SDK image...",async ct => {
                await sdk.Uninstall(image,ct);
                await RenderImages();
                Status.Text = "Uninstalled " + image.Package;
            });
        });
        return menu;
    }

    private MenuFlyout ClassicMenu(AndroidSdk.Legacy item)
    {
        var path = sdk.SampleFolder(item);
        var menu = FolderMenu(path,item.Label);
        StorageOptions(menu,item);
        Option(menu,"Show linked devices",() => ShowUsers(path));
        Option(menu,"Remove classic image...",async () => {
            sdk.RequireUnused(path);
            if (await Ask("Remove classic image?",sdk.SampleRoot(item) + "\nThis moves the downloaded package folder to the Recycle Bin.","Remove"))
            {
                sdk.RequireUnused(path);
                AndroidSdk.Recycle(sdk.SampleRoot(item));
                await RenderImages();
            }
        });
        return menu;
    }

    private async void Installed_Click(object sender,RoutedEventArgs args) => await LoadInstalled();

    private void RenderEngines()
    {
        ClearChoices();
        var entries = sdk.Engines().Where(e => Match($"{e.Version} {e.Arch} {LibrarySearch.Aliases(e.Arch)} {(e.Arch.Contains("classic") ? "ADT ARM MIPS" : "")} {e.Path}")).ToList();
        var available = (builds ?? []).Where(b => LocalOnly.IsChecked != true &&
            Match($"{b.Label} {b.Details} {LibrarySearch.Aliases(b.Architecture)} {(b == AndroidSdk.ClassicTools ? "ADT ARM MIPS" : b.Tools ? "ADT ARM" : "")}")).ToList();
        Heading.Text = $"Emulators - {entries.Count} installed - {available.Count} downloads";
        Builds.ItemsSource = available;
        foreach (var e in entries)
        {
            var title = $"{e.Version}  ·  {e.Arch}" + (e.Active ? "  ·  Active" : "");
            var menu = FolderMenu(e.Path,title);
            StorageOptions(menu,e);
            if (!e.BuiltIn && (!e.Active || e.Arch.Contains("classic")))
            {
                if (!e.Downloaded)
                    Option(menu,"Forget folder...",async () => {
                        if (await Ask("Forget emulator?",e.Path + "\nFiles will stay in place.","Forget"))
                        { sdk.RemoveEngine(e,false); await LoadInstalled(); }
                    });
                else
                    Option(menu,"Uninstall emulator...",async () => {
                        if (await Ask("Uninstall emulator?",e.Path + "\nMove this emulator folder and all its files to the Recycle Bin?","Uninstall"))
                        { sdk.RemoveEngine(e,true); await LoadInstalled(); }
                    });
            }
            var canUse = !e.Active && e.Arch != "arm64" && e.Version != "unavailable";
            Card("\uE950",title,e.Path,canUse ? "Use version" : "Details",async () => {
                if (canUse) await ActivateEngine(e.Path);
                else await Details(title,e.Path);
            },menu,e);
        }
        if (available.Count > 0 || entries.Count == 0)
            EngineRows.Children.Add(new TextBlock {
                Text = available.Count > 0 ? "Available downloads" : "No matching emulators.",
                Margin = new Thickness(0,12,0,4)
            });
        UpdateCount();
    }

    private void RenderDevices()
    {
        ClearChoices();
        var count = 0;
        foreach (var name in sdk.Devices())
        {
            var guest = sdk.Describe(name);
            var label = sdk.Setting(name,"avd.ini.displayname",name);
            if (!Match($"{label} {name} {LibrarySearch.Aliases(guest.Abi,guest.Cpu)} API {guest.Api} {guest.Cpu}")) continue;
            count++;
            var running = online.TryGetValue(name,out var serial);
            var mode = running ? $"Online · {serial}" : sdk.IsLocked(name) ? "Busy" : guest.Software ? "Software" : "Stopped";
            Card("\uE8EA",label,$"{guest.Abi}  ·  API {guest.Api}  ·  {mode}\n{sdk.Folder(name)}",
                running ? "Stop" : guest.Software ? "Start software" : "Start",
                () => running ? ControlDevice(name,serial!,"stop") : StartDevice(name),DeviceMenu(name,serial),name);
        }
        Heading.Text = $"Your devices ({count})";
        if (count == 0) Rows.Children.Add(new TextBlock { Text = Search.Text.Length > 0 ?
            "No devices match this search." : "Import an existing .avd or create a device from a system image." });
    }

    private Task StartDevice(string name,bool cold = false,bool wipe = false) => Busy($"Starting {name}...",async ct => {
        sdk.RequireStopped(name);
        var soft = sdk.Describe(name).Software || Software.IsChecked == true;
        await sdk.Launch(name,soft,ct,cold,wipe);
        Status.Text = $"Started {name} with {(soft ? "software emulation" : "AEHD")}. Refresh to check status.";
        RenderDevices();
    });

    private MenuFlyout DeviceMenu(string name,string? serial)
    {
        var menu = FolderMenu(sdk.Folder(name),$"Device ID: {name}\nImage: {sdk.DeviceImage(name)}");
        if (serial != null)
        {
            Option(menu,"Restart Android",() => ControlDevice(name,serial,"restart"));
            Option(menu,"List snapshots",() => ControlDevice(name,serial,"list"));
            Option(menu,"Save snapshot...",() => ControlDevice(name,serial,"save"));
            Option(menu,"Load snapshot...",() => ControlDevice(name,serial,"load"));
            Option(menu,"Delete snapshot...",() => ControlDevice(name,serial,"del"));
            return menu;
        }
        StorageOptions(menu,name);
        Option(menu,"Cold boot",() => StartDevice(name,true));
        Option(menu,"Edit device...",() => EditDevice(name));
        Option(menu,"Duplicate profile...",() => Duplicate(name));
        Option(menu,"Wipe data...",async () => {
            if (await Ask("Wipe data and restart?", $"{name}\nThe emulator will reset apps, accounts and user data in {sdk.Folder(name)}.","Wipe and start"))
                await StartDevice(name,true,true);
        });
        Option(menu,"Unregister...",() => RemoveDevice(name,false));
        Option(menu,"Delete device...",() => RemoveDevice(name,true));
        return menu;
    }

    private async Task RemoveDevice(string name,bool delete)
    {
        var message = delete ? "Move this entire .avd folder and all device data to the Recycle Bin?" :
            "Remove the registration only? All data will stay in the folder.";
        if (!await Ask(delete ? "Delete device?" : "Unregister device?",message + "\n\n" + sdk.Folder(name), delete ? "Delete" : "Unregister")) return;
        sdk.RemoveDevice(name,delete);
        RenderDevices();
    }

    private async Task ControlDevice(string name,string serial,string action)
    {
        var snapshot = new TextBox { Header = "Snapshot name", MaxLength = 64 };
        if (action is "save" or "load" or "del")
        {
            var verb = action == "del" ? "Delete" : action == "save" ? "Save" : "Load";
            if (!await Ask($"{verb} snapshot · {name}",snapshot,verb)) return;
        }
        else if (action != "list" && !await Ask($"Control {name}?", $"Send {action} to {serial}?", "Continue")) return;
        await Busy("Contacting emulator...",async ct => {
            var result = await sdk.Control(name,serial,action,snapshot.Text,ct);
            if (action == "list") await Details("Snapshots",result);
            Status.Text = $"Sent {action} to {name}.";
            if (action == "stop") { online.Remove(name); RenderDevices(); }
        },true);
    }

    private async Task Duplicate(string name)
    {
        var id = new TextBox { Header = "New device ID",Text = name + "_copy",MaxLength = 63 };
        var parent = new TextBox { Header = "Parent folder",Text = sdk.AvdRoot,IsReadOnly = true };
        var form = new StackPanel { Spacing = 10,Children = {id,parent,Browse(parent),
            new TextBlock {Text = "Copies device settings with fresh user data. Apps and snapshots stay on the original.",TextWrapping = TextWrapping.Wrap} } };
        if (!await Ask("Duplicate profile",form,"Create")) return;
        sdk.DuplicateProfile(name,id.Text.Trim(),parent.Text);
        await LoadDevices();
    }

    private async Task EditDevice(string name)
    {
        sdk.RequireStopped(name);
        NumberBox Number(string label,string key,int fallback,int min,int max)
        {
            var raw = sdk.Setting(name,key,"").Trim().ToUpperInvariant().TrimEnd('B');
            var factor = raw.EndsWith('G') ? 1024 : 1;
            var value = int.TryParse(raw.TrimEnd('M','G'),out var n) ? n*factor : fallback;
            return new() { Header = label,Minimum = min,Maximum = max,Value = value,Width = 152 };
        }
        var title = new TextBox { Header = "Display name",Text = sdk.Setting(name,"avd.ini.displayname",name),MaxLength=80 };
        var cores = Number("CPU cores","hw.cpu.ncore",1,1,32);
        var memory = Number("RAM (MiB)","hw.ramSize",2048,128,65536);
        var width = Number("Width (px)","hw.lcd.width",1080,120,8192);
        var height = Number("Height (px)","hw.lcd.height",1920,120,8192);
        var density = Number("Density (dpi)","hw.lcd.density",420,72,960);
        var modes = new[] {"auto","host","software","off"};
        var gpu = new ComboBox { Header = "Graphics",ItemsSource = modes,Width = 152,
            SelectedIndex = Math.Max(0,Array.IndexOf(modes,sdk.Setting(name,"hw.gpu.mode","auto"))) };
        StackPanel Pair(UIElement a,UIElement b) => new() {Orientation=Orientation.Horizontal,Spacing=12,Children={a,b}};
        var form = new StackPanel { Spacing=10,Children={title,Pair(cores,memory),Pair(width,height),Pair(density,gpu),
            new TextBlock { Text = "Software mode overrides graphics. Cold boot after editing.", TextWrapping = TextWrapping.Wrap } } };
        if (!await Ask($"Edit {name}", form,"Save")) return;
        sdk.Configure(name,title.Text.Trim(),(int)cores.Value,(int)memory.Value,(int)width.Value,(int)height.Value,
            (int)density.Value,modes[gpu.SelectedIndex]);
        RenderDevices();
    }
}
