using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace Launcher;

public sealed partial class MainWindow
{
    private readonly Dictionary<CheckBox,object> choices = new();

    private void ClearChoices()
    {
        ImageList.SelectedItems.Clear();
        choices.Clear();
        Rows.Children.Clear();
        EngineRows.Children.Clear();
        Builds.SelectedItems.Clear();
        UpdateCount();
    }

    private object[] Selection() => showImages ? ImageList.SelectedItems.Cast<ImageRow>().Select(r => r.Item).ToArray() : choices.Where(pair => pair.Key.IsChecked == true)
        .Select(pair => pair.Value).Concat(Builds.SelectedItems.Cast<object>()).ToArray();

    private void UpdateCount()
    {
        if (Bulk == null || Builds == null || ImageList == null) return;
        var count = showImages ? ImageList.SelectedItems.Count : Selection().Length;
        Bulk.Content = $"Actions ({count})";
        Bulk.IsEnabled = count > 0;
    }

    private void Builds_Changed(object sender,SelectionChangedEventArgs args) => UpdateCount();

    private void SelectAll_Click(object sender,RoutedEventArgs args)
    {
        if (showImages)
        {
            if (ImageList.SelectedItems.Count == ImageList.Items.Count) ImageList.SelectedItems.Clear();
            else ImageList.SelectAll();
            return;
        }
        var engines = InstalledEngines.IsChecked == true;
        var check = choices.Keys.Any(c => c.IsChecked != true) ||
            (engines && Builds.SelectedItems.Count < Builds.Items.Count);
        foreach (var box in choices.Keys) box.IsChecked = check;
        if (engines && check) Builds.SelectAll();
        else Builds.SelectedItems.Clear();
        UpdateCount();
    }

    private void Bulk_Click(object sender,RoutedEventArgs args)
    {
        var selected = Selection();
        if (selected.Length == 0 || operation != null) return;
        var menu = new MenuFlyout();
        void Add(string label,string op) => Option(menu,label,() => Batch(selected,op));
        var downloads = selected.OfType<EmulatorBuild>().ToArray();
        if (downloads.Length > 0)
        {
            Option(menu,$"Download versions ({downloads.Length})...",() => Batch(downloads,"Download"));
            selected = selected.OfType<AndroidSdk.EngineEntry>().ToArray();
        }
        if (showImages)
        {
            var install = ImageList.SelectedItems.Cast<ImageRow>().Where(r => r.Item is SystemImage || !r.Installed)
                .Select(r => r.Item).ToArray();
            if (install.Length > 0) Option(menu,"Install or update...",() => Batch(install,"Install"));
            if (ImageList.SelectedItems.Cast<ImageRow>().Any(r => !r.Installed)) selected = [];
        }
        if (selected.Length > 0 && selected.All(x => x is string))
        {
            Add("Start devices...","Start");
            Add("Stop devices...","Stop");
            Add("Unregister only...","Unregister");
        }
        if (selected.Length > 0 && selected.All(x => x is not EmulatorBuild && x is not SystemImage { Installed:false }))
        {
            Add("Back up...","Backup");
            Add("Move...","Move");
            Add("Delete...","Delete");
        }
        menu.ShowAt(Bulk);
    }

    private AndroidSdk.Asset AssetFor(object value) => value switch {
        string name => sdk.DeviceAsset(name),
        SystemImage image => sdk.ImageAsset(image),
        AndroidSdk.EngineEntry engine => sdk.EngineAsset(engine),
        AndroidSdk.Legacy sample => sdk.ClassicAsset(sample),
        _ => throw new IOException("Select an installed item.")
    };

    private void StorageOptions(MenuFlyout menu,object item)
    {
        var asset = AssetFor(item);
        if (sdk.IsRelocated(asset.Folder))
            Option(menu,"Return to original location...",() => Batch([item],"Return"));
        Option(menu,"Back up...",() => Batch([item],"Backup"));
        if (item is not AndroidSdk.EngineEntry { BuiltIn:true })
            Option(menu,"Move...",() => Batch([item],"Move"));
    }

    private string ItemText(object value) => value switch {
        EmulatorBuild b => b.Label + " " + b.Details,
        SystemImage i => i.Package,
        AndroidSdk.EngineEntry e => e.Path,
        AndroidSdk.Legacy l => l.Label,
        string name => name + " — " + sdk.Folder(name),
        _ => value.ToString() ?? ""
    };

    private async Task Batch(object[] items,string action)
    {
        var destination = "";
        if (action is "Backup" or "Move" or "Download")
        {
            if (await PickFolder() is not string folder) return;
            destination = folder;
        }
        var notice = action switch {
            "Backup" => "ZIPs are unencrypted and may contain private user data. Back up system images separately.",
            "Return" => "Copy the relocated files back, verify them and replace the junction with the original directory.",
            "Move" => "Files are copied and verified. Old copies go to the Recycle Bin. Images and engines keep their original paths via Windows junctions.",
            "Delete" => "Device and downloaded folders go to the Recycle Bin. SDK packages are uninstalled from the shared SDK. Other launchers may depend on them.",
            "Unregister" => "Device files stay on disk.",
            "Install" => "SDK Manager may download several GB per package.",
            "Restore" => "Only restore trusted archives. Images go to their original library. Devices and engines use new folders.",
            "Download" => "Each ZIP is verified and extracted to its own directory.",
            _ => "Only the listed devices will be affected."
        };
        var list = string.Join("\n",items.Select(i => action=="Restore" ? (string)i : ItemText(i)));
        var preview = new ScrollViewer { MaxHeight = 350, Content = new TextBlock {
            Text = $"{notice}\n{destination}\n\n{list}",TextWrapping = TextWrapping.Wrap,IsTextSelectionEnabled = true } };
        if (!await Ask($"{action} · {items.Length} selected",preview,action)) return;
        var failures = new List<string>();
        int complete = 0;
        await Busy(action,async token => {
            foreach (var item in items)
            {
                if (token.IsCancellationRequested) break;
                var label = action == "Restore" ? (string)item : ItemText(item);
                Status.Text = $"{action} {complete+failures.Count+1}/{items.Length} · {label}";
                try
                {
                    await ApplyItem(action,item,destination,token);
                    complete++;
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
                catch (Exception ex) { failures.Add(label + "\n" + ex.Message); }
            }
        },true);
        if (showImages) await RenderImages();
        else if (InstalledEngines.IsChecked == true) RenderEngines();
        else await LoadDevices();
        UpdateCount();
        Status.Text = $"{action}: {complete} of {items.Length} completed. " + destination;
        if (failures.Count != 0) await Details("Items requiring attention",string.Join("\n\n",failures));
    }

    private async Task ApplyItem(string action,object item,string destination,CancellationToken token)
    {
        switch (action)
        {
            case "Backup":
                await Task.Run(() => sdk.Backup(AssetFor(item),destination,token),token);
                break;
            case "Restore":
                await Task.Run(() => sdk.Restore((string)item,destination,token),token);
                break;
            case "Return":
            case "Move":
                await Task.Run(() => sdk.MoveAsset(AssetFor(item),destination,token),token);
                break;
            case "Download":
                await sdk.DownloadEngine((EmulatorBuild)item,destination,DownloadProgress(token),token);
                break;
            case "Install":
                if (item is AndroidSdk.Legacy sample)
                {
                    await DownloadSample(sample,token);
                    break;
                }
                var package = (SystemImage)item;
                if (sdk.Consumers(sdk.ImageDirectory(package)).Any(sdk.IsLocked)) throw new IOException("Stop linked devices first.");
                await sdk.Install(package,DownloadProgress(token),token);
                break;
            case "Start":
                sdk.RequireStopped((string)item);
                await sdk.Launch((string)item,Software.IsChecked==true,token);
                break;
            case "Stop":
                var name = (string)item;
                if (!online.TryGetValue(name,out var serial)) throw new IOException("Device is offline.");
                await sdk.Control(name,serial,"stop","",token);
                break;
            case "Unregister": sdk.RemoveDevice((string)item,false); break;
            case "Delete":
                switch (item)
                {
                    case SystemImage i: await sdk.Uninstall(i,token); break;
                    case string n: sdk.RemoveDevice(n,true); break;
                    case AndroidSdk.EngineEntry e: sdk.RemoveEngine(e,true); break;
                    case AndroidSdk.Legacy l:
                        sdk.RequireUnused(sdk.SampleFolder(l));
                        AndroidSdk.Recycle(sdk.SampleRoot(l));
                        break;
                }
                break;
        }
    }

    private async void Restore_Click(object sender,RoutedEventArgs args)
    {
        if (operation != null) return;
        try
        {
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add(".zip");
            WinRT.Interop.InitializeWithWindow.Initialize(picker,WinRT.Interop.WindowNative.GetWindowHandle(this));
            var files = await picker.PickMultipleFilesAsync();
            if (files.Count > 0) await Batch(files.Select(f => (object)f.Path).ToArray(),"Restore");
        }
        catch (Exception ex) { Status.Text = ex.Message; }
    }
}
