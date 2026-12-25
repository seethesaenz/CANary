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

    private readonly List<Option> options = [];
    private readonly Dictionary<SensorId, LiveChart> charts = [];
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private const string Filter = "CANary sensor profile (*.json)|*.json";

    public LivePanel()
    {
        InitializeComponent();
        Mode.SelectedItem = Overview;
        Targets.Text = "Targets   " + string.Join("   /   ", Enum.GetValues<Priority>().Select(p => $"{p} {1000 / (int)p} Hz"));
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
                IsChecked = row.Sensor.Essential, VerticalAlignment = VerticalAlignment.Center };
            var rate = new ComboBox { ItemsSource = Enum.GetValues<Priority>(), Width = 115,
                SelectedItem = row.Sensor.DefaultPriority };
            System.Windows.Automation.AutomationProperties.SetName(rate, label + " priority");
            var line = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            DockPanel.SetDock(rate, Dock.Right);
            line.Children.Add(rate);
            line.Children.Add(include);
            Picker.Children.Add(line);
            options.Add(new(row, include, rate));
            include.Click += (_, _) => UpdateSelection();
        }
        Mode.SelectedItem = Overview;
        UpdateSelection();
    }

    private IEnumerable<SensorSetting> Selection()
    {
        if (Mode.SelectedItem == EvapMode) return SensorSetting.Evap(options.Select(o=>o.Row.Sensor!));
        var selected = options.Where(o => Mode.SelectedItem == Overview ? o.Row.Sensor!.Essential
            : Mode.SelectedItem != CustomMode || o.Include.IsChecked == true);
        return selected.Select(o => new SensorSetting(o.Row.Sensor!,
            Mode.SelectedItem == CustomMode ? (Priority)o.Rate.SelectedItem : o.Row.Sensor!.DefaultPriority));
    }

    private void ChangeMode(object sender, SelectionChangedEventArgs e)
    {
        Custom.Visibility = Mode.SelectedItem == CustomMode ? Visibility.Visible : Visibility.Collapsed;
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        int count = Selection().Count();
        Start.IsEnabled = count > 0;
        Hint.Text = options.Count == 0 ? "Scan first to discover supported readings."
            : count == 0 ? "No readings selected. Choose sensors in Custom or use Comprehensive."
            : $"{count} of {options.Count} selected   ·   Time in seconds   ·   Drag to pan or scroll over a graph to zoom";
        if (Mode.SelectedItem == EvapMode)
        {
            var missing=SensorSetting.EvapPids.Except(options.Select(o=>o.Row.Sensor!.Pid));
            Hint.Text = $"EVAP · {count} supported channels. " + string.Join(" ",missing.Select(p=>$"Unavailable 01{p:X2}."));
        }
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
        var rows = options.ToDictionary(o=>o.Row.Sensor!, o=>o.Row);
        foreach (var (id,priority) in plan)
        {
            var chart = new LiveChart(rows[id], priority, () => Follow.IsChecked = false, Refresh);
            charts.Add(id, chart);
            Charts.Children.Add(chart);
        }
        if (Mode.SelectedItem==EvapMode)
        {
            var primary=charts.Where(c=>c.Key.Pid is 0x2E or 0x54).Select(c=>c.Value.Graph).ToArray();
            foreach (var graph in primary)
                foreach (var other in primary.Where(other=>other!=graph))
                    graph.Plot.Axes.Link(other.Plot,true,false);
        }
        timer.Start();
        await model.MonitorAsync(plan, (ms, row) => charts[row.Sensor!].History.Append(ms, row));
        timer.Stop();
        Refresh();
        if (Mode.SelectedItem == CustomMode) Custom.Visibility = Visibility.Visible;
    }

    private void Refresh()
    {
        if (!IsVisible || DataContext is not ConnectionViewModel model) return;
        foreach (var chart in charts.Values)
            chart.Display(model.Elapsed.ElapsedMilliseconds, model.OutageMilliseconds, Units.SelectedItem == UsUnits, Follow.IsChecked == true, model.Monitoring);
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
            SensorSetting.Save(dialog.FileName, Selection());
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
            var plan = SensorSetting.Load(dialog.FileName);
            foreach (var option in options)
            {
                option.Include.IsChecked = plan.TryGetValue(option.Row.Sensor!, out var rate);
                if (option.Include.IsChecked == true) option.Rate.SelectedItem = rate;
            }
            UpdateSelection();
            int missing = plan.Count - Selection().Count();
            if (missing > 0) Hint.Text = $"{missing} profile readings unavailable on this scan. " + Hint.Text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            Hint.Text = "Could not read this sensor profile. Check the file and try again.";
        }
    }
}
