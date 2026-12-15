using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace Launcher;

internal sealed record ImageRow(object Item, ImageFields Fields, bool Installed, string Abi,
    int Category, string SearchText, string Description)
{
    public string Details => (Installed ? "Installed   |   " : "") + Abi + "   |   " + Description;
    public string ActionText => Installed ? "Create device" : "Download";
    public Visibility MenuVisibility => Installed ? Visibility.Visible : Visibility.Collapsed;
}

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
        Root.SizeChanged += (_, e) => AdaptLayout(e.NewSize.Width, e.NewSize.Height);
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(WindowCaption);
        if (Microsoft.UI.Windowing.AppWindowTitleBar.IsCustomizationSupported())
        {
            var bar = AppWindow.TitleBar;
            bar.ButtonBackgroundColor = bar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
            void ApplyCaptionTheme()
            {
                bool dark = Root.ActualTheme == ElementTheme.Dark;
                bar.ButtonForegroundColor = dark ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black;
                bar.ButtonInactiveForegroundColor = dark ? Microsoft.UI.Colors.LightGray : Microsoft.UI.Colors.DimGray;
                bar.ButtonHoverForegroundColor = bar.ButtonPressedForegroundColor = bar.ButtonForegroundColor;
                bar.ButtonHoverBackgroundColor = dark ? Windows.UI.Color.FromArgb(24,255,255,255) : Windows.UI.Color.FromArgb(16,0,0,0);
                bar.ButtonPressedBackgroundColor = dark ? Windows.UI.Color.FromArgb(36,255,255,255) : Windows.UI.Color.FromArgb(28,0,0,0);
            }
            Root.ActualThemeChanged += (_, _) => ApplyCaptionTheme();
            Root.Loaded += (_, _) => ApplyCaptionTheme();
        }
        AppWindow.Resize(new SizeInt32(980, 800));
        SdkPath.Text = $"SDK   {sdk.Root}";
        ToolTipService.SetToolTip(Engine, sdk.Emulator);
        Root.Loaded += async (_, _) => await LoadDevices();
        Closed += (_, _) => operation?.Cancel();
    }

    private void AdaptLayout(double width, double height)
    {
        bool compact = width < 820;
        bool narrow = width < 600;
        bool shortWindow = height < 680;
        var inset = compact ? 12 : 26;
        Body.Padding = new Thickness(inset,4,inset,shortWindow ? 4 : 16);
        Body.RowSpacing = shortWindow ? 4 : compact ? 8 : 12;
        WindowCaption.Padding = new Thickness(inset,shortWindow ? 2 : 10,8,shortWindow ? 2 : 8);
        AppTitle.FontSize = narrow ? 20 : 28;
        Status.MaxLines = compact || shortWindow ? 1 : 3;
        Status.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetRow(ImageFilters,compact ? 1 : 0);
        ImageFilters.HorizontalAlignment = compact ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        ImageFilters.Margin = new Thickness(0,compact ? 6 : 0,0,0);
        Grid.SetRow(BulkButtons,compact ? 1 : 0);
        Grid.SetColumn(BulkButtons,compact ? 0 : 2);
        Grid.SetColumnSpan(BulkButtons,compact ? 3 : 1);
        BulkButtons.Margin = new Thickness(0,compact ? 6 : 0,0,0);
        Search.PlaceholderText = compact ? "Search images, devices or versions" : "Search architecture, name, API or version";
        foreach (var action in new FrameworkElement[] { DeviceActions, LocalOnly, ImportImage })
        {
            var stack = action == ImportImage ? width < 470 : width < 680;
            Grid.SetRow(action,stack ? 1 : 0);
            action.HorizontalAlignment = stack ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        }
        ImageHeader.Margin = new Thickness(52,0,width < 820 ? 38 : 223,6);
        ApiHeading.Text = narrow ? "API" : "API level";
        ReleaseHeading.Text = compact ? "Android" : "Android version";
    }

    private static void PlaceActions(Grid grid, FrameworkElement actions, bool compact, int column, int row)
    {
        Grid.SetRow(actions,compact ? row : 0);
        Grid.SetColumn(actions,compact ? 0 : column);
        Grid.SetColumnSpan(actions,compact ? column : 1);
        Grid.SetRowSpan(actions,compact ? 1 : row);
        actions.Margin = new Thickness(0,compact ? 4 : 0,0,0);
    }

    private void ImageRow_Resized(object sender, SizeChangedEventArgs args)
    {
        var grid = (Grid)sender;
        bool compact = Root.ActualWidth < 820;
        grid.ColumnDefinitions[4].Width = new GridLength(compact ? 0 : 184);
        PlaceActions(grid,(FrameworkElement)grid.FindName("RowActions"),compact,4,2);
    }

    private async Task Busy(string message, Func<CancellationToken,Task> action, bool cancellable = false)
    {
        if (operation != null) return;
        using var source = new CancellationTokenSource();
        operation = source;
        Toolbar.IsHitTestVisible = Search.IsEnabled = Builds.IsEnabled = InstalledEngines.IsEnabled = Architecture.IsEnabled = ImportImage.IsEnabled = SdkSettings.IsEnabled = ImportEngine.IsEnabled = ResetEngine.IsEnabled = LocalOnly.IsEnabled = DeviceActions.IsHitTestVisible = Refresh.IsEnabled = Devices.IsEnabled = Images.IsEnabled = Filter.IsEnabled = NewDevice.IsEnabled = false;
        Rows.IsHitTestVisible = ImageList.IsHitTestVisible = false;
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
            Rows.IsHitTestVisible = ImageList.IsHitTestVisible = true;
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
        Scroll.Visibility = images ? Visibility.Collapsed : Visibility.Visible;
        EmptyImages.Visibility = Visibility.Collapsed;
        ImageList.Visibility = ImageHeader.Visibility = images ? Visibility.Visible : Visibility.Collapsed;
        InstalledEngines.IsChecked = installed;
        InstalledOnly.Visibility = images ? Visibility.Visible : Visibility.Collapsed;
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
        if (refresh)
        {
            var current = await sdk.List(token);
            if (!current.Contains("system-images")) throw new IOException("No remote images returned. Check your network and SDK tools.");
            listing = current;
        }
        await RenderImages();
        Status.Text = "Images are sorted by API level. Refresh checks SDK Manager for additional packages.";
    }, true);

    private ImageRow[] catalog = [];

    private async Task RenderImages()
    {
        var source = listing + "\n" + bundledImages;
        catalog = await Task.Run(() => sdk.Catalog(source)
            .Select(i => new ImageRow(i,i.Fields,i.Installed,i.Abi,i.Category,
                $"{i.Label} {i.Tag} {LibrarySearch.Aliases(i.Abi)}",i.Description))
            .Concat(AndroidSdk.Samples.Select(i => new ImageRow(i,i.Fields,SampleInstalled(i),i.Abi,4,
                $"{i.Label} {LibrarySearch.Aliases(i.Abi,i.Cpu)} {i.Cpu}","Software CPU")))
            .OrderByDescending(r => r.Fields.Level).ThenByDescending(r => r.Fields.Extension)
            .ThenByDescending(r => r.Fields.Release).ThenBy(r => r.Fields.Arch).ThenBy(r => r.Fields.Flavor)
            .ToArray());
        if (showImages) FilterImages();
    }

    private void FilterImages()
    {
        var abi = (Architecture.SelectedItem as ComboBoxItem)?.Tag as string;
        var category = Filter.SelectedIndex;
        var installed = InstalledOnly.IsChecked == true;
        var query = Search.Text.Trim();
        var rows = catalog.Where(r => (abi == null || abi == r.Abi)
            && (category <= 0 || category == r.Category || (category == 2 && r.Category == 4))
            && (!installed || r.Installed)
            && (query.Length == 0 || LibrarySearch.Matches(query,r.SearchText))).ToArray();
        Heading.Text = $"System images ({rows.Length})";
        ImageList.SelectedItems.Clear();
        ImageList.ItemsSource = rows;
        EmptyImages.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (rows.Length > 0) ImageList.ScrollIntoView(rows[0]);
        UpdateCount();
    }

    private async void ImageAction_Click(object sender, RoutedEventArgs args)
    {
        if (operation != null || sender is not Button { DataContext: ImageRow row }) return;
        try
        {
            if (row.Item is SystemImage image)
                await (row.Installed ? CreateDevice(image) : Download(image));
            else await SampleAction((AndroidSdk.Legacy)row.Item,row.Installed);
        }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    private void ImageMenu_Click(object sender, RoutedEventArgs args)
    {
        if (operation != null || sender is not Button { DataContext: ImageRow { Installed:true } row } button) return;
        try
        {
            var menu = row.Item is SystemImage image ? ImageMenu(image) : ClassicMenu((AndroidSdk.Legacy)row.Item);
            menu?.ShowAt(button);
        }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    private void Card(string glyph, string title, string details, string label, Func<Task> action, MenuFlyout? menu = null,object? selection = null)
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
        text.Children.Add(new TextBlock { Text = title, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock { Text = details, TextWrapping = TextWrapping.Wrap,
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"] });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        var button = new Button { Content = label, MinWidth = 116 };
        button.Click += async (_, _) => { if (operation == null) await action(); };
        var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        controls.Children.Add(button);
        if (menu != null)
        {
            var more = new Button { Content = new FontIcon { Glyph = "\uE712", FontSize = 16 }, Flyout = menu };
            ToolTipService.SetToolTip(more,"Manage " + title);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(more,"Manage " + title);
            controls.Children.Add(more);
        }
        grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
        grid.SizeChanged += (_, e) => PlaceActions(grid,controls,e.NewSize.Width < 540,2,1);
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
            await RenderImages();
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
        if (showImages) FilterImages();
        else if (InstalledEngines.IsChecked == true) RenderEngines();
        else RenderDevices();
        Scroll.ChangeView(null,0,null);
    }
    private void InstalledOnly_Click(object sender,RoutedEventArgs args) => FilterImages();
    private void LocalOnly_Click(object sender, RoutedEventArgs args) => RenderEngines();
    private async void Devices_Click(object sender, RoutedEventArgs args) => await LoadDevices();
    private async void Images_Click(object sender, RoutedEventArgs args) => await LoadImages(false);
    private async void Refresh_Click(object sender, RoutedEventArgs args) => await (InstalledEngines.IsChecked == true ? LoadInstalled(true) : showImages ? LoadImages(true) : LoadDevices());
    private void Cancel_Click(object sender, RoutedEventArgs args) => operation?.Cancel();
    private void Filter_Changed(object sender, SelectionChangedEventArgs args)
    {
        if (showImages) FilterImages();
    }
}
