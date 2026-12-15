using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace Launcher;

public sealed partial class MainWindow : Window
{
    private readonly AndroidSdk sdk = new();
    private static readonly string bundledImages = File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"SystemImages.txt"));
    private string listing = "";
    private bool showImages;
    private (bool,bool) previousPage;
    private CancellationTokenSource? operation;

    public MainWindow()
    {
        InitializeComponent();
        AppWindow.Resize(new SizeInt32(980, 800));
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
        Toolbar.IsHitTestVisible = Search.IsEnabled = Builds.IsEnabled = InstalledEngines.IsEnabled = Architecture.IsEnabled = ImportImage.IsEnabled = SdkSettings.IsEnabled = ImportEngine.IsEnabled = ResetEngine.IsEnabled = LocalOnly.IsEnabled = DeviceActions.IsHitTestVisible = Refresh.IsEnabled = Devices.IsEnabled = Images.IsEnabled = Filter.IsEnabled = NewDevice.IsEnabled = false;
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
            Toolbar.IsHitTestVisible = Search.IsEnabled = Builds.IsEnabled = InstalledEngines.IsEnabled = Architecture.IsEnabled = ImportImage.IsEnabled = SdkSettings.IsEnabled = ImportEngine.IsEnabled = ResetEngine.IsEnabled = LocalOnly.IsEnabled = DeviceActions.IsHitTestVisible = Refresh.IsEnabled = Devices.IsEnabled = Images.IsEnabled = Filter.IsEnabled = NewDevice.IsEnabled = true;
            Rows.IsHitTestVisible = true;
            Progress.Visibility = Cancel.Visibility = Visibility.Collapsed;
            operation = null;
        }
    }

    private void Switch(bool images, bool installed = false)
    {
        changingView = true;
        if (previousPage != (images,installed))
            Search.Text = "";
        previousPage = (images,installed);
        showImages = images;
        ImageHeader.Visibility = images ? Visibility.Visible : Visibility.Collapsed;
        InstalledEngines.IsChecked = installed;
        InstalledOnly.Visibility = images ? Visibility.Visible : Visibility.Collapsed;
        EnginePath.Text = sdk.EngineInfo;
        ToolTipService.SetToolTip(EnginePath, sdk.Emulator + "\n" + sdk.Classic);
        ToolTipService.SetToolTip(Engine, sdk.Emulator);
        Images.IsChecked = images;
        LocalOnly.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
        Builds.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
        LibraryPane.Visibility = installed ? Visibility.Collapsed : Visibility.Visible;
        Devices.IsChecked = !images && !installed;
        DeviceActions.Visibility = images || installed ? Visibility.Collapsed : Visibility.Visible;
        ImportImage.Visibility = ImageFilters.Visibility = images ? Visibility.Visible : Visibility.Collapsed;
        Scroll.ChangeView(null, 0, null);
        ClearChoices();
        changingView = false;
    }

    private Task LoadDevices() => Busy("Checking emulator…", async token =>
    {
        Switch(false);
        online = await sdk.Online(token);
        RenderDevices();
        try { await sdk.Check(token); }
        catch (Exception ex) when (ex is IOException) {
            Engine.Text = "AEHD unavailable. Software mode available.";
            Status.Text = ex.Message;
            return;
        }
        Engine.Text = "AEHD 2.2 ready   ·   WHPX off";
        Status.Text = $"{online.Count} online   |   Refresh to update device status";
    });

    private Task LoadImages(bool refresh) => Busy("Reading Android SDK catalog…", async token =>
    {
        Switch(true);
        RenderImages();
        if (refresh || listing.Length == 0) listing = await sdk.List(token);
        if (!listing.Contains("system-images")) throw new IOException("No remote images returned. Check your network and SDK tools.");
        RenderImages();
        Status.Text = "Images are sorted by API level. Use Installed only to see local images.";
    }, true);

    private void RenderImages()
    {
        ClearChoices();
        var selectedAbi = (Architecture.SelectedItem as ComboBoxItem)?.Tag as string;
        var items = sdk.Catalog(listing + "\n" + bundledImages)
            .Where(i => selectedAbi == null || i.Abi == selectedAbi)
            .Where(i => Filter.SelectedIndex <= 0 || i.Category == Filter.SelectedIndex)
            .Where(i => InstalledOnly.IsChecked != true || i.Installed)
            .Where(i => Match($"{i.Label} {i.Tag} {LibrarySearch.Aliases(i.Abi)}")).ToList();
        var legacy = AndroidSdk.Samples.Where(i => Filter.SelectedIndex is 0 or 2 or 4)
            .Where(i => selectedAbi == null || i.Abi == selectedAbi)
            .Where(i => Match($"Classic ADT {i.Label} {LibrarySearch.Aliases(i.Abi,i.Cpu)} {i.Cpu}"))
            .Where(i => InstalledOnly.IsChecked != true || SampleInstalled(i)).OrderByDescending(i => i.Api).ToList();
        Heading.Text = $"System images ({items.Count + legacy.Count})";
        var rows = items.Select(i => (Fields:i.Fields, Installed:i.Installed, Item:(object)i))
            .Concat(legacy.Select(i => (Fields:i.Fields, Installed:SampleInstalled(i), Item:(object)i)))
            .OrderByDescending(r => r.Fields.Level).ThenByDescending(r => r.Fields.Extension)
            .ThenByDescending(r => r.Fields.Release).ThenBy(r => r.Fields.Arch).ThenBy(r => r.Fields.Flavor);
        foreach (var row in rows)
        {
            if (row.Item is AndroidSdk.Legacy sample)
            {
                SampleCard(sample,row.Installed);
                continue;
            }
            var item = (SystemImage)row.Item;
            Card(item.Installed ? "\uE73E" : "\uE896", item.Label,
                (item.Installed ? "Installed   |   " : "") + item.Abi + "   |   " + item.Description,
                item.Installed ? "Create device" : "Download",
                () => item.Installed ? CreateDevice(item) : Download(item), ImageMenu(item),item,row.Fields);
        }
        if (Rows.Children.Count == 0) Rows.Children.Add(new TextBlock { Text="No matching images. Try a different filter." });
    }

    private void Card(string glyph, string title, string details, string label, Func<Task> action, MenuFlyout? menu = null,object? selection = null, ImageFields? fields = null)
    {
        var grid = new Grid { ColumnSpacing = 16 };
        grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new());
        grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        if (selection != null)
        {
            var box = new CheckBox { MinWidth = 30,Width = 30,VerticalAlignment = VerticalAlignment.Center };
            choices.Add(box,selection);
            box.Click += (_,_) => UpdateCount();
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box,"Select " + title);
            grid.Children.Add(box);
        }
        else grid.Children.Add(new FontIcon { Glyph = glyph, FontSize = 20, Width = 28 });
        var text = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        if (fields != null)
        {
            var columns = new Grid { ColumnSpacing = 12 };
            string[] values = [fields.Api, fields.Release, fields.Arch, fields.Flavor];
            for (int i = 0; i < values.Length; i++)
            {
                columns.ColumnDefinitions.Add(new() { Width = new GridLength(i == 3 ? 1.6 : 1, GridUnitType.Star) });
                var cell = new TextBlock { Text = values[i], TextWrapping = TextWrapping.Wrap,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
                Grid.SetColumn(cell,i);
                columns.Children.Add(cell);
            }
            text.Children.Add(columns);
        }
        else text.Children.Add(new TextBlock { Text = title, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock { Text = details, TextWrapping = TextWrapping.Wrap,
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"] });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        var button = new Button { Content = label, MinWidth = 116 };
        button.Click += async (_, _) => { if (operation == null) await action(); };
        var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        if (fields != null)
        {
            controls.Width = 184;
            button.Width = 128;
        }
        controls.Children.Add(button);
        if (menu != null)
        {
            var more = new Button { Content = new FontIcon { Glyph = "\uE712", FontSize = 16 }, Flyout = menu };
            ToolTipService.SetToolTip(more,"Manage " + title);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(more,"Manage " + title);
            controls.Children.Add(more);
        }
        Grid.SetColumn(controls, 2);
        grid.Children.Add(controls);
        (InstalledEngines.IsChecked == true ? EngineRows : Rows).Children.Add(new Border { Child = grid, Padding = new Thickness(16,14,16,14),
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
    private Task LoadInstalled(bool refresh = false) => Busy("Checking Google's emulator archive...", async token =>
    {
        Switch(false, installed:true);
        builds ??= EmulatorArchive.Catalog([]);
        RenderEngines();
        if (refresh)
        {
            try {
                builds = EmulatorArchive.Catalog(await EmulatorArchive.Fetch(token));
                RenderEngines();
            }
            catch (Exception ex) when (ex is IOException or HttpRequestException or TaskCanceledException) {
                Status.Text = "Using the saved catalog. " + ex.Message;
                return;
            }
        }
        Status.Text = "Select an installed emulator or download a build. Refresh checks Google for newer versions.";
    }, true);

    private async void Build_Click(object sender, RoutedEventArgs args)
    {
        if (sender is Button { Tag: EmulatorBuild build } && operation == null) await GetEngine(build);
    }

    private void Search_Changed(object sender, TextChangedEventArgs args)
    {
        if (changingView || Rows == null) return;
        if (showImages) RenderImages();
        else if (InstalledEngines.IsChecked == true) RenderEngines();
        else RenderDevices();
        Scroll.ChangeView(null,0,null);
    }
    private void InstalledOnly_Click(object sender,RoutedEventArgs args) => RenderImages();
    private void LocalOnly_Click(object sender, RoutedEventArgs args) => RenderEngines();
    private async void Devices_Click(object sender, RoutedEventArgs args) => await LoadDevices();
    private async void Images_Click(object sender, RoutedEventArgs args) => await LoadImages(false);
    private async void Refresh_Click(object sender, RoutedEventArgs args) => await (InstalledEngines.IsChecked == true ? LoadInstalled(true) : showImages ? LoadImages(true) : LoadDevices());
    private void Cancel_Click(object sender, RoutedEventArgs args) => operation?.Cancel();
    private void Filter_Changed(object sender, SelectionChangedEventArgs args)
    {
        if (showImages) { RenderImages(); Scroll.ChangeView(null, 0, null); }
    }
}
