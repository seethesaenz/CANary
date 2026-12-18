using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CANary.Core;
using Microsoft.Win32;

namespace CANary.App;

public partial class LivePanel : UserControl
{
    private record Option(ScanRow Row, CheckBox Include, ComboBox Rate);
    private record Setting(SensorId Sensor, Priority Priority);
    private readonly List<Option> options = [];
    private readonly Dictionary<SensorId, LiveChart> charts = [];
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private const string Filter = "CANary sensor profile (*.json)|*.json";

    public LivePanel()
    {
        InitializeComponent();
        Mode.SelectedIndex = 0;
        timer.Tick += (_, _) => Refresh();
        Units.SelectionChanged += (_, _) => Refresh();
        Follow.Checked += (_, _) => Refresh();
        IsVisibleChanged += (_, _) => Refresh();
    }

    public void LoadScan(ScanResult? scan)
    {
        Charts.Children.Clear();
        charts.Clear();
        Picker.Children.Clear();
        options.Clear();
        foreach (var row in scan?.Sensors ?? [])
        {
            int pid = row.Sensor!.Pid;
            string label = $"{row.Module}   ·   {pid:X2}    {row.Name}";
            var include = new CheckBox { Content = label, Foreground = Foreground,
                IsChecked = pid is 4 or 5 or 12 or 13 or 17, VerticalAlignment = VerticalAlignment.Center };
            var rate = new ComboBox { ItemsSource = Enum.GetValues<Priority>(), Width = 115,
                SelectedItem = pid switch
                {
                    12 or 13 or 17 => Priority.High,
                    4 or >= 6 and <= 11 or 16 or 0x23 or 0x59 => Priority.Medium,
                    _ => Priority.Low
                }};
            System.Windows.Automation.AutomationProperties.SetName(rate, label + " priority");
            var line = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            DockPanel.SetDock(rate, Dock.Right);
            line.Children.Add(rate);
            line.Children.Add(include);
            Picker.Children.Add(line);
            options.Add(new(row, include, rate));
            include.Click += (_, _) => UpdateSelection();
        }
        Mode.SelectedIndex = 0;
        UpdateSelection();
    }

    private IEnumerable<Setting> Selection()
    {
        var overview = options.Where(o => o.Row.Sensor!.Pid is 4 or 5 or 12 or 13 or 17);
        var selected = Mode.SelectedIndex switch
        {
            0 => overview.Any() ? overview : options.Take(1),
            1 => options.Where(o => o.Include.IsChecked == true),
            _ => options
        };
        return selected.Select(o => new Setting(o.Row.Sensor!, (Priority)o.Rate.SelectedItem));
    }

    private void ChangeMode(object sender, SelectionChangedEventArgs e)
    {
        Custom.Visibility = Mode.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        int count = Selection().Count();
        Start.IsEnabled = count > 0;
        Hint.Text = options.Count == 0 ? "Scan first to discover supported readings."
            : $"{count} of {options.Count} selected   ·   Time in seconds   ·   Drag to pan or scroll over a graph to zoom";
    }

    private async void Begin(object sender, RoutedEventArgs e)
    {
        var model = (ConnectionViewModel)DataContext;
        var plan = Selection().ToDictionary(s => s.Sensor, s => s.Priority);
        if (!model.Idle || plan.Count == 0) return;
        if (model.Scan is { } scan && !scan.Vins.Any() &&
            MessageBox.Show("VIN unavailable. Confirm the same vehicle is connected to start a new live session.",
                "Verify vehicle", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        Custom.Visibility = Visibility.Collapsed;
        Charts.Children.Clear();
        charts.Clear();
        Follow.IsChecked = true;
        foreach (var option in options)
        {
            var id = option.Row.Sensor!;
            if (!plan.TryGetValue(id, out var priority)) continue;
            var chart = new LiveChart(option.Row, priority, () => Follow.IsChecked = false, Refresh);
            charts.Add(id, chart);
            Charts.Children.Add(chart);
        }
        timer.Start();
        await model.MonitorAsync(plan, (ms, row) => charts[row.Sensor!].History.Append(ms, row));
        timer.Stop();
        Refresh();
        if (Mode.SelectedIndex == 1) Custom.Visibility = Visibility.Visible;
    }

    private void Refresh()
    {
        if (!IsVisible || DataContext is not ConnectionViewModel model) return;
        foreach (var chart in charts.Values)
            chart.Display(model.Elapsed.ElapsedMilliseconds, Units.SelectedIndex == 0, Follow.IsChecked == true);
    }

    private void Reset(object sender, RoutedEventArgs e)
    {
        foreach (var chart in charts.Values) chart.History.ResetStatistics();
        Refresh();
    }

    private void SaveProfile(object sender, RoutedEventArgs e)
    {
        if (!Selection().Any()) { Hint.Text = "Choose at least one reading."; return; }
        var dialog = new SaveFileDialog { Filter = Filter, DefaultExt = ".json" };
        if (dialog.ShowDialog() != true) return;
        try
        {
            string temp = dialog.FileName + "." + Guid.NewGuid() + ".tmp";
            try
            {
                File.WriteAllText(temp, JsonSerializer.Serialize(Selection()));
                File.Move(temp, dialog.FileName, true);
            }
            finally { File.Delete(temp); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Hint.Text = ex.Message;
        }
    }

    private void LoadProfile(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = Filter };
        if (dialog.ShowDialog() != true) return;
        try
        {
            using var file = File.OpenRead(dialog.FileName);
            if (file.Length > 262144) throw new JsonException();
            var settings = JsonSerializer.Deserialize<Setting[]>(file);
            if (settings is not { Length: > 0 } || settings.Any(s => s?.Sensor == null || !Enum.IsDefined(s.Priority)))
                throw new JsonException();
            var plan = settings.ToDictionary(s => s.Sensor, s => s.Priority);
            foreach (var option in options)
            {
                option.Include.IsChecked = plan.TryGetValue(option.Row.Sensor!, out var rate);
                if (option.Include.IsChecked == true) option.Rate.SelectedItem = rate;
            }
            UpdateSelection();
            int missing = settings.Length - Selection().Count();
            if (missing > 0) Hint.Text = $"{missing} profile readings unavailable on this scan. " + Hint.Text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            Hint.Text = "Could not read this sensor profile. Check the file and try again.";
        }
    }
}
