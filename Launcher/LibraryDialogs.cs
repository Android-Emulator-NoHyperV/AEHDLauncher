using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Launcher;

public sealed partial class MainWindow
{
    private async Task<bool> Ask(string title, object content, string confirm) =>
        await new ContentDialog { XamlRoot = Root.XamlRoot, Title = title, Content = content,
            PrimaryButtonText = confirm, CloseButtonText = "Cancel" }.ShowAsync() == ContentDialogResult.Primary;

    private Button Browse(TextBox field)
    {
        var browse = new Button { Content = "Choose folder..." };
        browse.Click += async (_, _) => {
            try { if (await PickFolder() is string folder) field.Text = folder; }
            catch (Exception ex) { Status.Text = ex.Message; }
        };
        return browse;
    }

    private async Task ActivateEngine(string path)
    {
        if (!await Ask("Use this emulator?", $"Only select a folder you trust. The launcher will run binaries from\n{path}", "Use folder")) return;
        sdk.SelectEngine(path);
        await (InstalledEngines.IsChecked == true ? LoadInstalled() : LoadDevices());
    }

    private async void ImportEngine_Click(object sender, RoutedEventArgs args)
    {
        try { if (await PickFolder() is string path) await ActivateEngine(path); }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    private async void ResetEngine_Click(object sender, RoutedEventArgs args)
    {
        try { sdk.SelectEngine(Path.Combine(sdk.Home,"emulator")); await LoadDevices(); }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    private IProgress<string> DownloadProgress(CancellationToken ct) =>
        new Progress<string>(message => { if (operation?.Token == ct) Status.Text = message; });

    private async Task GetEngine(EmulatorBuild build)
    {
        try
        {
            var parent = new TextBox { Header = "Download and extract under", Text = sdk.DownloadRoot, IsReadOnly = true };
            var form = new StackPanel { Spacing = 10, Children = {
                new TextBlock { Text = build.Details }, parent, Browse(parent),
                new TextBlock { Text = "Each version gets a separate folder. Check the SDK license before use.",
                    TextWrapping = TextWrapping.Wrap }
            }};
            if (!await Ask(build.Label,form,"Download")) return;
            string? path = null;
            await Busy("Downloading emulator...", async ct => {
                path = await sdk.DownloadEngine(build,parent.Text,DownloadProgress(ct),ct);
                Status.Text = $"Verified and extracted to {path}";
            },true);
            if (path != null && InstalledEngines.IsChecked == true) RenderEngines();
            if (path != null && build.Architecture != "aarch64") await ActivateEngine(path);
        }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    private async void SdkSettings_Click(object sender,RoutedEventArgs args)
    {
        try
        {
            var folder = new TextBox { Header="Android SDK directory", Text=sdk.Root };
            var form = new StackPanel { Spacing=12, Children = { folder, Browse(folder),
                new TextBlock { Text="Choose a trusted SDK. The launcher runs its tools and resolves relative system image paths from this directory. Existing files stay in place.",TextWrapping=TextWrapping.Wrap } } };
            if (!await Ask("Android SDK",form,"Use SDK")) return;
            sdk.SetRoot(folder.Text.Trim());
            SdkPath.Text = $"SDK   {sdk.Root}";
            listing = "";
            online.Clear();
            if (showImages) await LoadImages(true);
            else if (InstalledEngines.IsChecked == true) await LoadInstalled();
            else await LoadDevices();
        }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    private async void ImportImage_Click(object sender,RoutedEventArgs args) => await LegacyForm(null);
    private bool SampleInstalled(AndroidSdk.Legacy item) => File.Exists(Path.Combine(sdk.SampleFolder(item),"system.img"));

    private void SampleCard(AndroidSdk.Legacy item,bool installed)
    {
            Card(installed ? "\uE73E" : "\uE896",item.Label,(installed ? "Installed   ·   " : "") + $"{item.Abi} · Software CPU",
                installed ? "Create device" : "Download", async () => {
                    if (installed) { await LegacyForm(item); return; }
                    if (!await Ask(item.Label,"Download the historical Android SDK package and extract it into legacy-images?", "Download")) return;
                    await Busy("Downloading image...",async ct => {
                        await AndroidSdk.Extract("https://dl.google.com/android/" +
                            (item.Zip.StartsWith("archives/") ? item.Zip : "repository/" + item.Zip),item.Hash,
                            sdk.SampleRoot(item),DownloadProgress(ct),ct);
                    },true);
                    if (File.Exists(Path.Combine(sdk.SampleFolder(item),"system.img"))) RenderImages();
                }, installed ? ClassicMenu(item) : null,installed ? item : null,item.Fields);
    }

    private async Task LegacyForm(AndroidSdk.Legacy? sample)
    {
        try
        {
            var folder = sample == null ? await PickFolder() : sdk.SampleFolder(sample);
            if (folder == null) return;
            var name = new TextBox { Header = "Device name", Text = sample == null ? "Classic" : $"Classic_{sample.Api}_{sample.Abi}" };
            var parent = new TextBox { Header = "AVD parent folder", Text = sdk.AvdRoot, IsReadOnly = true };
            var api = new NumberBox { Header = "Android API", Minimum = 1, Maximum = 25, Value = sample?.Api ?? 8 };
            var cpu = new ComboBox { Header = "CPU and kernel profile", ItemsSource = new[] {
                "ARMv5 · ARM926", "ARMv6 · ARM1136 (experimental)", "ARMv6 · ARM1176 (experimental)",
                "ARMv7 · Cortex-A8", "MIPS", "x86" }, SelectedIndex = 0 };
            var form = new StackPanel { Spacing = 10, Children = { name, parent, Browse(parent) } };
            if (sample == null) { form.Children.Add(api); form.Children.Add(cpu); }
            if (!await Ask(sample?.Label ?? "Create classic device",form,"Create device")) return;
            var (abi,model) = cpu.SelectedIndex switch {
                0 => ("armeabi","arm926"), 1 => ("armeabi","arm1136"), 2 => ("armeabi","arm1176"),
                3 => ("armeabi-v7a","cortex-a8"), 4 => ("mips",""), _ => ("x86","")
            };
            sdk.CreateLegacy(folder,name.Text.Trim(),parent.Text,(int)api.Value,sample?.Abi ?? abi,sample?.Cpu ?? model);
            await LoadDevices();
        }
        catch (Exception ex) { Status.Text = ex.Message; }
    }
}
