using System.Windows;
using System.Windows.Controls;
using CANary.Core;
using ScottPlot;

namespace CANary.App;

public partial class LiveChart : UserControl
{
    public SensorHistory History { get; }
    private string unit;
    private DisplayUnit? previous;
    private ScanRow? drawn;
    private bool following;

    public LiveChart(ScanRow sensor, Priority priority, Action pause, Action refresh)
    {
        InitializeComponent();
        History = new(priority);
        unit = sensor.Unit;
        Title.Text = $"{sensor.Name}    ·    {sensor.Module} / {sensor.Sensor!.Pid:X2}    ·    {priority} ({1000/(int)priority} Hz target)";
        System.Windows.Automation.AutomationProperties.SetName(Override, sensor.Name + " units");
        Override.SelectionChanged += (_, _) => refresh();
        Graph.PreviewMouseDown += (_, _) => pause();
        Graph.PreviewMouseWheel += (_, _) => pause();
        var plot = Graph.Plot;
        plot.Axes.Bottom.TickLabelStyle.FontSize = 17;
        plot.Axes.Left.TickLabelStyle.FontSize = 17;
        plot.FigureBackground.Color = Color.FromHex("#162127");
        plot.DataBackground.Color = Color.FromHex("#101B21");
        plot.Axes.Color(Color.FromHex("#A2B6BF"));
        plot.Grid.MajorLineColor = Color.FromHex("#273740");
    }

    public void Display(long now, long outageMs, bool us, bool follow, bool visibleOnly=true)
    {
        // Samples continue accumulating while a chart is scrolled outside the window.
        if (visibleOnly && Window.GetWindow(this) is {} window && ActualHeight>0)
        {
            var bounds=TransformToAncestor(window).TransformBounds(new Rect(RenderSize));
            if (bounds.Bottom<0 || bounds.Top>window.ActualHeight) return;
        }
        var row = History.Latest;
        if (row?.Number != null) unit = row.Unit;
        var display = DisplayUnit.For(unit, Override.SelectedItem == DefaultUnits ? us : Override.SelectedItem == UsUnits);
        string Format(double n) => display.Convert(n).ToString("0.###");
        string age = History.LastValidMs is long ms ? $"{(now - ms) / 1000.0:0.0} s ago" : "no valid sample";
        Timing.Text = $"{History.Hertz(now-outageMs):0.0} Hz   ·   {age}   ·   {outageMs/1000d:0.0} s outage";
        Current.Text = row == null ? "Waiting" : !row.HasSample
            ? (History.LastValidMs == null ? row.Value : $"Stale · {row.Value}") : History.Stale(now) ? "Stale" : row.Number is double n
            ? $"{Format(n)} {display.Label}" : row.State == ReadingState.Undecoded ? $"Raw · {row.Value}" : row.Value;
        Stats.Text = History.Count == 0 ? "" :
            $"Min   {Format(History.Minimum)}      Max   {Format(History.Maximum)}      Mean   {Format(History.Mean)} {display.Label}      Valid   {History.Count}";

        if (unit == "" || History.LastValidMs == null) return;
        Graph.Visibility = Visibility.Visible;
        var plot = Graph.Plot;
        bool rescale = previous != display || follow && !following;
        following = follow;
        if (drawn != row || rescale)
        {
            previous = display;
            drawn = row;
            plot.Clear();
            var x = History.Points.Select(p => p.Ms / 1000.0).ToArray();
            var y = History.Points.Select(p => display.Convert(p.Value)).ToArray();
            var line = plot.Add.Scatter(x, y);
            line.Color = Color.FromHex("#57E5BC");
            line.MarkerSize = 3;
            line.LineWidth = 2;
            if (follow || rescale)
            {
                var valid = y.Where(double.IsFinite).ToArray();
                if (valid.Length > 0)
                {
                    double min = valid.Min(), max = valid.Max();
                    double pad = Math.Max(0.1, (max - min) * .15);
                    plot.Axes.SetLimitsY(min - pad, max + pad);
                }
            }
        }
        if (follow || rescale)
        {
            double end = Math.Max(10, now / 1000.0 + .2);
            plot.Axes.SetLimitsX(Math.Max(0, end - 60), end);
        }
        Graph.Refresh();
    }
}
