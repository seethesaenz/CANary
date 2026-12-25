using System.Windows;
using System.Windows.Controls;
using CANary.Diagnostics;
using CANary.Core;
using System.Windows.Input;
using Microsoft.VisualBasic;

namespace CANary.App;

public partial class MainWindow : Window
{
    private readonly ConnectionViewModel model = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = model;
        model.ChooseVehicle = ChooseVehicle;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F8 && !e.IsRepeat && model.CanRecord) { model.Record(true); e.Handled = true; }
        };
        model.ScanChanged += Live.LoadScan;
        model.ScanChanged += scan => Modules.Display(scan,model.Traffic);
        model.Exchanges.CollectionChanged += (_, _) =>
        {
            if (model.Exchanges.Count > 0) Log.ScrollIntoView(model.Exchanges.Last());
        };
        SetOptions();
        Loaded += async (_, _) =>
        {
            var args = Environment.GetCommandLineArgs().Skip(1).ToArray();
            if (args.Length > 0)
            {
                var file = args.FirstOrDefault(a=>!a.StartsWith('-'));
                new HistoryWindow(file) { Owner=this }.Show();
                return;
            }
            var ports = ExPort.Discover();
            if (ports.Count == 0) return;
            Usb.IsChecked = true;
            if (Options.Items.Count == 1 && Options.SelectedItem is ExPort { Recognized: true })
                await model.ConnectAsync();
        };
        Closing += async (_, e) =>
        {
            if (model.Idle) return;
            e.Cancel = true;
            if (!model.CanAct) return;
            model.Disconnect();
            while (!model.Idle) await Task.Delay(50);
            Close();
        };
    }

    private static Vehicle? ChooseVehicle(List<Vehicle> vehicles)
    {
        string choice = Interaction.InputBox("No unique VIN. Enter a new vehicle name or the number of a saved vehicle. Cancel skips saving.\n" +
            string.Join("\n", vehicles.Select((v,i)=>$"{i+1}. {v.Name}")), "Identify vehicle").Trim();
        if (choice=="") return null;
        if (int.TryParse(choice,out int n) && n>0 && n<=vehicles.Count) return vehicles[n-1];
        return new("manual:"+Guid.NewGuid(),choice);
    }

    internal void PrepareFollowUp()
    {
        Activate();
        if (!model.Idle) return;
        Usb.IsChecked=true;
        RefreshPorts(this,new RoutedEventArgs());
        MessageBox.Show(this,"With the vehicle parked, select its EX port and click Scan.","Follow-up scan");
    }

    private void HistoryClick(object sender, RoutedEventArgs e) => new HistoryWindow { Owner=this }.Show();

    private void RecordClick(object sender, RoutedEventArgs e) => model.Record(sender==Marker);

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
        Modules.Visibility = sender == ModuleTab ? Visibility.Visible : Visibility.Collapsed;
        ScanGrid.Visibility = live || sender == ModuleTab ? Visibility.Collapsed : Visibility.Visible;
        if (ScanGrid.Visibility == Visibility.Visible) model.View((string)((RadioButton)sender).Content);
    }

    private void SetOptions()
    {
        bool hardware = Usb.IsChecked == true;
        Refresh.Visibility = hardware ? Visibility.Visible : Visibility.Collapsed;
        FordPreview.Visibility = Refresh.Visibility;
        FordPreview.IsChecked = false;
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
        if (model.Idle) await model.ConnectAsync(Usb.IsChecked == true && FordPreview.IsChecked == true);
        else model.Disconnect();
    }
}
