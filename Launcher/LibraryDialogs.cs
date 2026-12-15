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
        await LoadDevices();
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
            if (path != null && build.Architecture != "aarch64") await ActivateEngine(path);
        }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    private async void Classic_Click(object sender, RoutedEventArgs args) => await LoadClassic();

    private Task LoadClassic() => Busy("Loading historical images...", _ =>
    {
        Switch(false,classic:true);
        Heading.Text = "Classic Android devices";
        var available = File.Exists(Path.Combine(sdk.Classic,"emulator-arm.exe"));
        Card("\uE950","SDK Tools 25.2.5",available ? sdk.Classic : "Classic ARM, MIPS and x86 engines",
            available ? "Change folder" : "Download...", async () => {
                if (!available) await GetEngine(AndroidSdk.ClassicTools);
                else ImportEngine_Click(this,new RoutedEventArgs());
            });
        Card("\uE8B7","Use an ADT image folder","ARMv5, ARMv6 (experimental), ARMv7, MIPS or x86",
            "Choose folder", () => LegacyForm(null));
        foreach (var item in AndroidSdk.Samples)
        {
            bool installed = File.Exists(Path.Combine(sdk.SampleFolder(item),"system.img"));
            Card(installed ? "\uE73E" : "\uE896",item.Label,$"API {item.Api} · {item.Abi} · Software CPU",
                installed ? "Create device" : "Download", async () => {
                    if (installed) { await LegacyForm(item); return; }
                    if (!await Ask(item.Label,"Download the historical Android SDK package and extract it into legacy-images?", "Download")) return;
                    await Busy("Downloading image...",async ct => {
                        await AndroidSdk.Extract("https://dl.google.com/android/repository/" + item.Zip,item.Hash,
                            sdk.SampleRoot(item),DownloadProgress(ct),ct);
                    },true);
                    if (File.Exists(Path.Combine(sdk.SampleFolder(item),"system.img"))) await LoadClassic();
                });
        }
        Status.Text = "Choose a matching goldfish kernel and system image. ARMv6 requires its own compatible kernel.";
        return Task.CompletedTask;
    });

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
