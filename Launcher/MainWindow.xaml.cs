using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace Launcher;

public sealed partial class MainWindow : Window
{
    private readonly AndroidSdk sdk = new();
    private string listing = "";
    private bool showImages;
    private CancellationTokenSource? operation;

    public MainWindow()
    {
        InitializeComponent();
        AppWindow.Resize(new SizeInt32(900, 740));
        SdkPath.Text = $"SDK   {sdk.Root}";
        ToolTipService.SetToolTip(Engine, sdk.Emulator);
        Root.Loaded += async (_, _) => await LoadDevices();
        Closed += (_, _) => operation?.Cancel();
    }

    private async Task Busy(string message, Func<CancellationToken,Task> action, bool cancellable = false)
    {
        if (operation != null) return;
        using var source = new CancellationTokenSource();
        operation = source;
        Classic.IsEnabled = ImportEngine.IsEnabled = ResetEngine.IsEnabled = Versions.IsEnabled = DeviceActions.IsHitTestVisible = Refresh.IsEnabled = Devices.IsEnabled = Images.IsEnabled = Filter.IsEnabled = NewDevice.IsEnabled = false;
        Rows.IsHitTestVisible = false;
        Progress.Visibility = Visibility.Visible;
        Cancel.Visibility = cancellable ? Visibility.Visible : Visibility.Collapsed;
        Status.Text = message;
        try { await action(source.Token); }
        catch (OperationCanceledException) { Status.Text = "Cancelled."; }
        catch (Exception ex)
        {
            Status.Text = ex.Message;
            ToolTipService.SetToolTip(Status, ex.Message);
        }
        finally
        {
            Classic.IsEnabled = ImportEngine.IsEnabled = ResetEngine.IsEnabled = Versions.IsEnabled = DeviceActions.IsHitTestVisible = Refresh.IsEnabled = Devices.IsEnabled = Images.IsEnabled = Filter.IsEnabled = NewDevice.IsEnabled = true;
            Rows.IsHitTestVisible = true;
            Progress.Visibility = Cancel.Visibility = Visibility.Collapsed;
            operation = null;
        }
    }

    private void Switch(bool images, bool versions = false, bool classic = false)
    {
        showImages = images;
        Classic.IsChecked = classic;
        EnginePath.Text = sdk.EngineInfo;
        ToolTipService.SetToolTip(EnginePath, sdk.Emulator + "\n" + sdk.Classic);
        ToolTipService.SetToolTip(Engine, sdk.Emulator);
        Images.IsChecked = images;
        Versions.IsChecked = versions;
        Builds.Visibility = Search.Visibility = versions ? Visibility.Visible : Visibility.Collapsed;
        Scroll.Visibility = versions ? Visibility.Collapsed : Visibility.Visible;
        Devices.IsChecked = !images && !versions && !classic;
        DeviceActions.Visibility = images || versions || classic ? Visibility.Collapsed : Visibility.Visible;
        Filter.Visibility = images ? Visibility.Visible : Visibility.Collapsed;
        Scroll.ChangeView(null, 0, null);
        Rows.Children.Clear();
    }

    private Task LoadDevices() => Busy("Checking emulator…", async token =>
    {
        Switch(false);
        Heading.Text = "Your devices";
        var names = sdk.Devices();
        if (names.Length == 0)
            Rows.Children.Add(new TextBlock { Text = "Create your first virtual device from a system image.",
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,12,0,0) });
        foreach (var name in names)
        {
            var guest = sdk.Describe(name);
            Card("\uE8EA", name, $"{guest.Abi} | API {guest.Api} | {sdk.Folder(name)}", guest.Software ? "Start software" : "Start", () =>
                Busy($"Starting {name}…", async ct => {
                    var soft = guest.Software || Software.IsChecked == true;
                    await sdk.Launch(name, soft, ct);
                    Status.Text = soft ? $"Starting {name} in software. Boot can take several minutes." : $"Starting {name} with AEHD.";
                }));
        }
        try { await sdk.Check(token); }
        catch (Exception ex) when (ex is IOException) {
            Engine.Text = "AEHD unavailable. Software mode available.";
            Status.Text = ex.Message;
            return;
        }
        Engine.Text = "AEHD 2.2 ready   ·   WHPX off";
        Status.Text = names.Length == 1 ? "1 virtual device" : $"{names.Length} virtual devices";
    });

    private Task LoadImages(bool refresh) => Busy("Reading Android SDK catalog…", async token =>
    {
        Switch(true);
        RenderImages();
        if (refresh || listing.Length == 0) listing = await sdk.List(token);
        if (!listing.Contains("system-images")) throw new IOException("No remote images returned. Check your network and SDK tools.");
        RenderImages();
        Status.Text = "Installed images appear first. Downloads use Android SDK Manager.";
    }, true);

    private void RenderImages()
    {
        Rows.Children.Clear();
        var items = sdk.Catalog(listing).Where(i => Filter.SelectedIndex <= 0 || i.Category == Filter.SelectedIndex).ToList();
        Heading.Text = $"SDK images  ·  {items.Count}";
        foreach (var item in items)
            Card(item.Installed ? "\uE73E" : "\uE896",
                $"API {item.Api}   ·   {item.Abi}   ·   {item.Name}",
                (item.Installed ? "Installed   ·   " : "") + item.Description,
                item.Installed ? "Create device" : "Download",
                () => item.Installed ? CreateDevice(item) : Download(item));
    }

    private void Card(string glyph, string title, string details, string label, Func<Task> action)
    {
        var grid = new Grid { ColumnSpacing = 16 };
        grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new());
        grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        grid.Children.Add(new FontIcon { Glyph = glyph, FontSize = 20, Width = 28 });
        var text = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = title, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock { Text = details, TextWrapping = TextWrapping.Wrap,
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"] });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        var button = new Button { Content = label, MinWidth = 116 };
        button.Click += async (_, _) => { if (operation == null) await action(); };
        Grid.SetColumn(button, 2);
        grid.Children.Add(button);
        Rows.Children.Add(new Border { Child = grid, Padding = new Thickness(16,14,16,14),
            Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"],
            BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8) });
    }

    private async Task Download(SystemImage image)
    {
        var dialog = new ContentDialog {
            XamlRoot = Root.XamlRoot, Title = $"Download {image.Name}?",
            Content = $"API {image.Api} · {image.Abi}\n\nThis download can use several GB. SDK Manager will install the image in {sdk.Root}. Review any outstanding SDK licenses in Android Studio first.",
            PrimaryButtonText = "Download", CloseButtonText = "Cancel"
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        await Busy($"Downloading {image.Name}…", async token => {
            var progress = new Progress<string>(line => { if (!token.IsCancellationRequested && operation != null) Status.Text = line; });
            await sdk.Install(image, progress, token);
            RenderImages();
            Scroll.ChangeView(null, 0, null);
            Status.Text = $"Installed {image.Name} for API {image.Api}.";
        }, true);
    }

    private async Task CreateDevice(SystemImage image)
    {
        var name = new TextBox { Header = "Device name", MaxLength = 63,
            Text = $"API_{image.Api.Replace('.', '_')}_{image.Tag}_{image.Abi}" };
        var parent = new TextBox { Header = "Parent folder for the new .avd", Text = sdk.AvdRoot, IsReadOnly = true };
        var browse = new Button { Content = "Choose folder..." };
        browse.Click += async (_, _) => {
            try { if (await PickFolder() is string folder) parent.Text = folder; }
            catch (Exception ex) { Status.Text = ex.Message; }
        };
        var form = new StackPanel { Spacing = 12, Children = { name, parent, browse } };
        var dialog = new ContentDialog { XamlRoot = Root.XamlRoot, Title = "Create virtual device",
            Content = form, PrimaryButtonText = "Create device", CloseButtonText = "Cancel" };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        var created = false;
        await Busy("Creating virtual device…", async token => {
            await sdk.Create(image, name.Text.Trim(), parent.Text, token);
            created = true;
        });
        if (created) await LoadDevices();
    }

    private async Task<string?> PickFolder()
    {
        var picker = new Windows.Storage.Pickers.FolderPicker();
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        return (await picker.PickSingleFolderAsync())?.Path;
    }

    private async void Import_Click(object sender, RoutedEventArgs args)
    {
        if (operation != null) return;
        try {
            if (await PickFolder() is not string folder) return;
            sdk.Import(folder);
            await LoadDevices();
        }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    private EmulatorBuild[]? builds;
    private Task LoadVersions(bool refresh) => Busy("Checking Google's emulator archive...", async token =>
    {
        Switch(false, true);
        var bundled = EmulatorArchive.Bundled().Append(AndroidSdk.ClassicTools).ToArray();
        var cached = builds != null;
        builds ??= bundled;
        RenderVersions();
        if (!cached || refresh)
        {
            try {
                builds = (await EmulatorArchive.Fetch(token)).Concat(bundled).DistinctBy(b => b.Url).ToArray();
                RenderVersions();
            }
            catch (Exception ex) when (ex is IOException or HttpRequestException or TaskCanceledException) {
                Status.Text = "Using the saved catalog. " + ex.Message;
                return;
            }
        }
        Status.Text = "Choose a folder to download and extract a verified emulator. AEHD support varies by build.";
    }, true);

    private void RenderVersions()
    {
        if (builds == null) return;
        var query = Search.Text.Trim();
        var matches = builds.Where(b => (b.Label + " " + b.Details).Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
        Heading.Text = $"Windows builds ({matches.Count})";
        Builds.ItemsSource = matches;
        if (matches.Count > 0) Builds.ScrollIntoView(matches[0]);
    }

    private async void Build_Click(object sender, RoutedEventArgs args)
    {
        if (sender is Button { Tag: EmulatorBuild build } && operation == null) await GetEngine(build);
    }

    private void Search_Changed(object sender, TextChangedEventArgs args) => RenderVersions();
    private async void Versions_Click(object sender, RoutedEventArgs args) => await LoadVersions(false);
    private async void Devices_Click(object sender, RoutedEventArgs args) => await LoadDevices();
    private async void Images_Click(object sender, RoutedEventArgs args) => await LoadImages(false);
    private async void Refresh_Click(object sender, RoutedEventArgs args) => await (Classic.IsChecked == true ? LoadClassic() : Versions.IsChecked == true ? LoadVersions(true) : showImages ? LoadImages(true) : LoadDevices());
    private void Cancel_Click(object sender, RoutedEventArgs args) => operation?.Cancel();
    private void Filter_Changed(object sender, SelectionChangedEventArgs args)
    {
        if (showImages) { RenderImages(); Scroll.ChangeView(null, 0, null); }
    }
}
