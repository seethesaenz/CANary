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
        model.Exchanges.CollectionChanged += (_, _) =>
        {
            if (model.Exchanges.Count > 0) Log.ScrollIntoView(model.Exchanges.Last());
        };
        SetOptions();
        Closed += (_, _) => model.Disconnect();
    }

    private void ChangeMode(object sender, RoutedEventArgs e)
    {
        if (IsInitialized) SetOptions();
    }

    private void RefreshPorts(object sender, RoutedEventArgs e) => SetOptions();

    private void SetOptions()
    {
        bool hardware = Usb.IsChecked == true;
        Refresh.Visibility = hardware ? Visibility.Visible : Visibility.Collapsed;
        Options.ItemsSource = hardware ? SerialAdapter.AvailablePorts() : Enum.GetValues<Scenario>();
        Options.SelectedIndex = hardware ? -1 : 0;
        SelectOption();
    }

    private void SelectOption(object? sender = null, SelectionChangedEventArgs? e = null)
        => model.Select(Usb.IsChecked == true, Options.SelectedItem);

    private async void RunAction(object sender, RoutedEventArgs e)
    {
        if (model.Idle) await model.ConnectAsync();
        else model.Disconnect();
    }
}
