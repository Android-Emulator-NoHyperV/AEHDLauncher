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
        Refresh.IsEnabled = Devices.IsEnabled = Images.IsEnabled = Filter.IsEnabled = NewDevice.IsEnabled = false;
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
            Refresh.IsEnabled = Devices.IsEnabled = Images.IsEnabled = Filter.IsEnabled = NewDevice.IsEnabled = true;
            Rows.IsHitTestVisible = true;
            Progress.Visibility = Cancel.Visibility = Visibility.Collapsed;
            operation = null;
        }
    }

    private void Switch(bool images)
    {
        showImages = images;
        Images.IsChecked = images;
        Devices.IsChecked = !images;
        NewDevice.Visibility = images ? Visibility.Collapsed : Visibility.Visible;
        Filter.Visibility = images ? Visibility.Visible : Visibility.Collapsed;
        Scroll.ChangeView(null, 0, null);
        Rows.Children.Clear();
    }

    private Task LoadDevices() => Busy("Checking emulator…", async token =>
    {
        Switch(false);
        Heading.Text = "Your devices";
        var names = await sdk.Devices(token);
        if (names.Length == 0)
            Rows.Children.Add(new TextBlock { Text = "Create your first virtual device from a system image.",
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,12,0,0) });
        foreach (var name in names)
            Card("\uE8EA", name, "Android virtual device", "Start", () =>
                Busy($"Starting {name}…", async ct => {
                    await sdk.Launch(name, ct);
                    Status.Text = $"Started {name} with hardware acceleration required.";
                }));
        Engine.Text = "AEHD unavailable";
        await sdk.Check(token);
        Engine.Text = "AEHD 2.2 ready   ·   WHPX off";
        Status.Text = $"{names.Length} virtual devices";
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
        Heading.Text = $"x86_64 images  ·  {items.Count}";
        foreach (var item in items)
            Card(item.Installed ? "\uE73E" : "\uE896",
                $"API {item.Api}   ·   {item.Name}",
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
            Content = $"API {image.Api} · x86_64\n\nThis download can use several GB. SDK Manager will install the image in {sdk.Root}. Review any outstanding SDK licenses in Android Studio first.",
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
            Text = $"Pixel_6_API_{image.Api.Replace('.', '_')}_{image.Tag}" };
        var dialog = new ContentDialog { XamlRoot = Root.XamlRoot, Title = "Create Pixel 6",
            Content = name, PrimaryButtonText = "Create device", CloseButtonText = "Cancel" };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        var created = false;
        await Busy("Creating virtual device…", async token => {
            await sdk.Create(image, name.Text.Trim(), token);
            created = true;
        });
        if (created) await LoadDevices();
    }

    private async void Devices_Click(object sender, RoutedEventArgs args) => await LoadDevices();
    private async void Images_Click(object sender, RoutedEventArgs args) => await LoadImages(false);
    private async void Refresh_Click(object sender, RoutedEventArgs args) => await (showImages ? LoadImages(true) : LoadDevices());
    private void Cancel_Click(object sender, RoutedEventArgs args) => operation?.Cancel();
    private void Filter_Changed(object sender, SelectionChangedEventArgs args)
    {
        if (showImages) { RenderImages(); Scroll.ChangeView(null, 0, null); }
    }
}
