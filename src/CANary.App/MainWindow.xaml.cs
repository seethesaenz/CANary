using System.Windows;
using System.Windows.Controls;
using CANary.Diagnostics;

namespace CANary.App;

public partial class MainWindow : Window
{
    private readonly ConnectionViewModel model = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = model;
        model.ScanChanged += Live.LoadScan;
        model.Exchanges.CollectionChanged += (_, _) =>
        {
            if (model.Exchanges.Count > 0) Log.ScrollIntoView(model.Exchanges.Last());
        };
        SetOptions();
        Loaded += async (_, _) =>
        {
            var ports = ExPort.Discover();
            if (ports.Count == 0) return;
            Usb.IsChecked = true;
            if (Options.Items.Count == 1 && Options.SelectedItem is ExPort { Recognized: true })
                await model.ConnectAsync();
        };
        Closed += (_, _) => model.Disconnect();
    }

    private void ChangeMode(object sender, RoutedEventArgs e)
    {
        if (IsInitialized) SetOptions();
    }

    private void RefreshPorts(object sender, RoutedEventArgs e) => SetOptions();

    private void SelectSection(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized) return;
        bool live = sender == LiveTab;
        Live.Visibility = live ? Visibility.Visible : Visibility.Collapsed;
        ScanGrid.Visibility = live ? Visibility.Collapsed : Visibility.Visible;
        if (!live) model.View((string)((RadioButton)sender).Content);
    }

    private void SetOptions()
    {
        bool hardware = Usb.IsChecked == true;
        Refresh.Visibility = hardware ? Visibility.Visible : Visibility.Collapsed;
        if (hardware)
        {
            var ports = ExPort.Discover();
            Options.ItemsSource = ports;
            Options.SelectedItem = ports.Count == 1 ? ports[0] : ports.FirstOrDefault(p => p.LastUsed);
        }
        else
        {
            Options.ItemsSource = Enum.GetValues<Scenario>();
            Options.SelectedIndex = 0;
        }
        SelectOption();
    }

    private void SelectOption(object? sender = null, SelectionChangedEventArgs? e = null)
        => model.Select(Options.SelectedItem);

    private async void RunAction(object sender, RoutedEventArgs e)
    {
        if (model.Idle) await model.ConnectAsync();
        else model.Disconnect();
    }
}
