using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CANary.Core;
using CANary.Diagnostics;
using CANary.Storage;
using Microsoft.VisualBasic;
using Microsoft.Win32;
using ScottPlot.WPF;
using Color = ScottPlot.Color;

namespace CANary.App;

public partial class HistoryWindow : Window
{
    private readonly History db = History.Local;
    private Review? review, baseline;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private readonly Stopwatch clock = new();
    private readonly List<(WpfPlot Graph, ScottPlot.Plottables.VerticalLine Line)> cursors = [];
    private record Choice(SensorId Id, string Label)
    {
        public override string ToString() => $"{Id.Module} / {Id.Pid:X2}    {Label}";
    }

    public HistoryWindow(string? file = null)
    {
        InitializeComponent();
        Speed.ItemsSource = new double[] { .25, .5, 1, 2, 4 };
        Speed.SelectedIndex = 2;
        timer.Tick += (_,_) =>
        {
            Seek.Value = Math.Min(Seek.Maximum,Seek.Value + clock.Elapsed.TotalMilliseconds * (double)Speed.SelectedItem);
            clock.Restart();
            if (Seek.Value >= Seek.Maximum) Pause();
        };
        Closed += (_,_) => Pause();
        Loaded += (_,_) =>
        {
            if (Owner?.DataContext is ConnectionViewModel model)
            {
                model.ScanChanged+=ScanSaved;
                model.RecordingFinished+=RecordingFinished;
            }
        };
        Closed += (_,_) =>
        {
            if (Owner?.DataContext is ConnectionViewModel model)
            {
                model.ScanChanged-=ScanSaved;
                model.RecordingFinished-=RecordingFinished;
            }
        };
        Reload();
        if (file != null) OpenFile(file);
    }

    private void RecordingFinished(long id) => Dispatcher.BeginInvoke(() => Try(() =>
    {
        var selected=review?.Session.Info.Id;
        Reload();
        if (selected==id || selected==null) Library.SelectedItem=Library.Items.Cast<SessionInfo>().FirstOrDefault(s=>s.Id==id);
    }));

    private void ScanSaved(ScanResult? scan)
    {
        if (scan!=null && review?.Session.Info.Kind=="Recording") _=UpdateReport(review);
    }

    private void PrepareScan(object sender,RoutedEventArgs e)
    {
        if (Owner is MainWindow main) main.PrepareFollowUp();
    }

    private int reportVersion;
    private async Task UpdateReport(Review selected)
    {
        int version=++reportVersion;
        RecordingReport.Visibility=Visibility.Visible;
        ReportText.Text="Loading summary…";
        FollowUp.Visibility=Visibility.Collapsed;
        try
        {
            var result=await Task.Run(()=>RecordingSummary.Build(selected,db));
            if (review!=selected || version!=reportVersion) return;
            ReportText.Text=result.Text;
            FollowUp.Visibility=result.MissingFollowUp ? Visibility.Visible : Visibility.Collapsed;
        }
        catch(Exception e)
        {
            if (review==selected && version==reportVersion) ReportText.Text="Summary unavailable · "+e.Message;
        }
    }

    private void Try(Action action)
    {
        try
        {
            Notice.Text = "";
            action();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
            or Microsoft.Data.Sqlite.SqliteException or System.Text.Json.JsonException or ArgumentException
            or Microsoft.VisualBasic.FileIO.MalformedLineException or NotSupportedException or OverflowException)
        {
            Notice.Text = "Could not complete the operation. " + ex.Message;
        }
    }

    private void Reload(object? sender=null, RoutedEventArgs? e=null) => Try(() =>
    {
        Library.ItemsSource = db.List();
        Usage.Text = db.Usage();
        if (Library.Items.Count==0) Notice.Text="Open a CANary backup or an F-150 idle CSV and matching evaluation.";
    });

    private void SelectSession(object sender, SelectionChangedEventArgs e)
    {
        if (Library.SelectedItem is SessionInfo item) Try(()=>ShowSession(db.Open(item.Id)));
    }

    private void OpenClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog {Filter="Session or F-150 evaluation|*.canary;*.csv;*.md"};
        if (dialog.ShowDialog(this)==true) OpenFile(dialog.FileName);
    }

    private void OpenFile(string file) => Try(() =>
    {
        var session = Path.GetExtension(file).Equals(".canary",StringComparison.OrdinalIgnoreCase)
            ? SessionFile.Open(file) : IdleFile.Open(file);
        Library.SelectedIndex = -1;
        ShowSession(session);
    });

    private void ShowSession(Session session)
    {
        Pause();
        review = new Review(session);
        RecordingReport.Visibility=Visibility.Collapsed;
        if (session.Info.Kind=="Recording") _=UpdateReport(review);
        ModuleView.Visibility = session.Scan == null ? Visibility.Collapsed : Visibility.Visible;
        Modules.Display(session.Scan,session.Items);
        Heading.Text = session.Info.ToString();
        Add.IsEnabled = session.Info.Id==0;
        Tools.IsEnabled = true;
        var events = session.Timeline.Where(i=>i.Event!=null).ToList();
        string gaps = events.LastOrDefault(i=>i.Event is "gap_start" or "gap_end")?.Event=="gap_start" ? "   ·   Open gap" : "";
        Summary.Text = $"{session.Info.Duration/1000d:0.###} s   ·   {session.Timeline.Count(i=>i.Row!=null)} samples   ·   " +
            $"{session.Items.Count(i=>i.Raw!=null)} exchanges   ·   Decoder {session.Info.Decoder}{gaps}";
        var text = new StringBuilder();
        if (baseline!=null)
        {
            text.AppendLine("Baseline   "+baseline.Session.Info);
            if (baseline.Session.Scan is {} previous && session.Scan is {} scan)
                text.AppendLine(Review.Compare(previous,scan));
            foreach (var id in baseline.Sensors.Keys.Except(review.Sensors.Keys))
                text.AppendLine($"Missing here   {id.Module} / {id.Pid:X2}");
            foreach (var id in review.Sensors.Keys.Except(baseline.Sensors.Keys))
                text.AppendLine($"Missing from baseline   {id.Module} / {id.Pid:X2}");
        }
        foreach (var item in events) text.AppendLine($"{(item.Ms-review.Origin)/1000d:0.###} s   {item.Event}   {item.Note}");
        var rawRows = (session.Scan?.Rows ?? []).Concat(session.Items.Where(i=>i.Row!=null).Select(i=>i.Row!));
        foreach(var old in rawRows.Where(r=>r.State==ReadingState.Undecoded).DistinctBy(r=>(r.Sensor,r.Value)))
        {
            var decoded = Adapter.Reinterpret(old);
            if (decoded!=null)
                text.AppendLine($"{old.Module} / {old.Sensor!.Pid:X2}   {session.Info.Decoder}   {old.Value}    →    0.4   {decoded.Name}   {decoded.Value}");
        }
        if (session.Report!=null) text.AppendLine(session.Report);
        if (session.Scan is {} result)
        {
            text.AppendLine($"{result.Connection.Adapter}   {result.Connection.Firmware}");
            foreach (var r in result.Rows)
                text.AppendLine($"{r.Module}   {r.Section}   {r.Name}   {r.Value}   [{r.State}]");
        }
        foreach(var group in session.Items.Where(i=>i.Row!=null && i.Row.Number==null).GroupBy(i=>i.Row!.Sensor))
            text.AppendLine($"{group.Key!.Module} / {group.Key.Pid:X2}   {group.First().Row!.Name}   {group.Count()} nonnumeric   ·   Last   {group.Last().Row!.Value}");
        Details.Text = text.ToString();
        Legend.Text = baseline==null ? "Elapsed seconds" : "Mint   Current     Gold   Baseline";
        var choices = review.Sensors.Where(p=>p.Value.Number!=null).OrderByDescending(p=>p.Key.Pid==12)
            .Select(p=>new Choice(p.Key,p.Value.Name)).ToList();
        Playback.Visibility = choices.Count==0 ? Visibility.Collapsed : Visibility.Visible;
        Sensors.ItemsSource = choices;
        Full();
        if (choices.Count>0) Sensors.SelectedIndex=0;
        else Draw();
    }

    private void Compare(object sender,RoutedEventArgs e)
    {
        baseline = baseline==null ? review : null;
        Pin.Content = baseline==null ? "Set baseline" : "Clear baseline";
        ShowSession(review!.Session);
        Notice.Text = baseline==null ? "" : "Choose another session to compare with this baseline.";
    }

    private void Import(object sender,RoutedEventArgs e) => Try(() =>
    {
        var session = review!.Session;
        var vehicle = session.Info.Vehicle;
        string key = vehicle.Key == "simulator" || vehicle.Key.StartsWith("vin:",StringComparison.Ordinal)
            ? vehicle.Key : "import:"+Guid.NewGuid();
        var copy = session with {Info=session.Info with { Vehicle=vehicle with {Key=key} }};
        long id = db.Save(copy);
        Reload();
        ShowSession(db.Open(id));
    });

    private void Note(object sender,RoutedEventArgs e) => Try(() =>
    {
        Pause();
        string note = Interaction.InputBox("Note at the current playback position", "Add note").Trim();
        if (note=="") return;
        var session = review!.Session;
        var item = new Entry(review.Origin+(long)Seek.Value,Event:"note",Note:note);
        if (session.Info.Id>0) db.Append(session.Info.Id,item);
        session.Items.Add(item);
        double position=Seek.Value;
        ShowSession(session);
        Seek.Value=position;
        if (session.Info.Id==0) Notice.Text="Note in memory. Save to history or create a private backup to keep it.";
    });

    private void Rename(object sender,RoutedEventArgs e) => Try(() =>
    {
        if (review?.Session.Info is not {Id:>0} info) { Notice.Text="Choose a local session first."; return; }
        string name=Interaction.InputBox("Rename this vehicle throughout its history","Vehicle name",info.Vehicle.Name).Trim();
        if (name=="") return;
        db.Rename(info.Vehicle with {Name=name});
        Reload();
        ShowSession(db.Open(info.Id));
    });

    private void Delete(object sender,RoutedEventArgs e) => Try(() =>
    {
        if (review?.Session.Info is not {Id:>0} info) { Notice.Text="Choose a local session first."; return; }
        if (MessageBox.Show(this,$"Permanently delete this session and all its samples and notes?\n{info}",
            "Delete one session",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
        db.Delete(info.Id);
        Close();
    });

    private void Export(object sender,RoutedEventArgs e) => Try(() =>
    {
        var session=review!.Session;
        string kind=(string)((Button)sender).Tag;
        bool sensitive=kind=="private";
        string ext=sensitive ? "json" : kind;
        if (ext=="canary" || sensitive)
        {
            string preview=$"{session.Info}\n{session.Scan?.Vins.FirstOrDefault()?.Value}\n" +
                $"{session.Items.Count(i=>i.Note!=null)} notes, {session.Items.Count(i=>i.Raw!=null)} exchanges.";
            if (MessageBox.Show(this,"Includes private identifiers, times, reports, notes and original responses. Keep private.\n"+
                preview+"\nContinue?", "Private data", MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
        }
        var dialog=new SaveFileDialog { Filter=$"CANary {ext}|*.{ext}",DefaultExt="."+ext,
            FileName=ext=="canary" || sensitive ? "private-session" : "measurements" };
        if (dialog.ShowDialog(this)!=true) return;
        if (ext=="canary") SessionFile.Write(dialog.FileName,session);
        else SessionFile.AtomicWrite(dialog.FileName,temp=>File.WriteAllText(temp,
            ext=="csv" ? Share.Csv(session) : Share.Json(session,sensitive)));
        Notice.Text="Saved "+dialog.SafeFileName;
    });

    private void Pause() { timer.Stop(); clock.Stop(); Play.Content="Play"; }
    private void Toggle(object sender,RoutedEventArgs e)
    {
        if (timer.IsEnabled) { Pause(); return; }
        if (Seek.Value>=Seek.Maximum) Seek.Value=Seek.Minimum;
        clock.Restart();
        timer.Start();
        Play.Content="Pause";
    }

    private void Scrub(object sender,RoutedPropertyChangedEventArgs<double> e) => UpdateCursor();

    private void UpdateCursor()
    {
        Position.Text=$"{Seek.Value/1000:0.00} / {Seek.Maximum/1000:0.00} s";
        foreach(var (graph,line) in cursors) { line.X=Seek.Value/1000; graph.Refresh(); }
    }

    private void Full(object? sender=null,RoutedEventArgs? e=null)
    {
        From.Text="0";
        To.Text=(Math.Max(1,review!.Duration)/1000d).ToString();
        Zoom();
    }

    private void Zoom(object? sender=null,RoutedEventArgs? e=null)
    {
        if (!double.TryParse(From.Text,out double a) || !double.TryParse(To.Text,out double b)
            || !(a>=0 && Math.Round(b*1000)>Math.Round(a*1000) && b*1000<=Math.Max(1,review!.Duration)+0.0001))
        { Notice.Text="Choose a range within this recording."; return; }
        Pause();
        Seek.Minimum=Math.Round(a*1000);
        Seek.Maximum=Math.Round(b*1000);
        Seek.Value=Seek.Minimum;
        Draw();
    }

    private void SelectSensor(object sender,SelectionChangedEventArgs e) => Draw();

    private void Draw()
    {
        cursors.Clear();
        Plots.Children.Clear();
        if (review==null) return;
        foreach (Choice choice in Sensors.SelectedItems)
        {
            if (!review.Sensors.TryGetValue(choice.Id,out var sensor)) continue;
            var graph = new WpfPlot {Height=176};
            graph.UserInputProcessor.Disable();
            var plot=graph.Plot;
            plot.Axes.Left.TickLabelStyle.FontSize=18;
            plot.Axes.Bottom.TickLabelStyle.FontSize=18;
            plot.FigureBackground.Color=Color.FromHex("#0C151B");
            plot.DataBackground.Color=Color.FromHex("#162127");
            plot.Axes.Color(Color.FromHex("#A2B6BF"));
            plot.Grid.MajorLineColor=Color.FromHex("#273740");
            var title=new TextBlock {Text=choice+"   "+sensor.Unit, FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,12,0,4)};
            Plots.Children.Add(title);
            void Series(Review source,string color,string name)
            {
                string stats;
                try
                {
                    var points=source.Range(choice.Id,(long)Seek.Minimum,(long)Seek.Maximum,sensor.Unit);
                    var valid=points.Where(p=>double.IsFinite(p.Value)).ToArray();
                    stats=valid.Length==0 ? "No numeric samples" :
                        $"Min {valid.Min(p=>p.Value):0.###}    Max {valid.Max(p=>p.Value):0.###}    Mean {valid.Average(p=>p.Value):0.###}    Valid {valid.Length}";
                    if (points.Count!=valid.Length) stats+="   ·   Gaps";
                    if (source.Duration<Seek.Maximum || source.Session.Info.Incomplete) stats+="   ·   Incomplete";
                    if (valid.Length>0)
                    {
                        var line=plot.Add.Scatter(points.Select(p=>p.Ms/1000d).ToArray(),points.Select(p=>p.Value).ToArray());
                        line.Color=Color.FromHex(color);
                        line.MarkerSize=3;
                    }
                }
                catch(InvalidDataException) { stats="Incompatible units"; }
                Plots.Children.Add(new TextBlock {Text=name+"   "+stats,Foreground=
                    (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString(color)!});
            }
            Series(review,"#57E5BC","Current");
            if (baseline!=null) Series(baseline,"#FFDB39","Baseline");
            plot.Axes.AutoScale();
            plot.Axes.SetLimitsX(Seek.Minimum/1000,Seek.Maximum/1000);
            var cursor=plot.Add.VerticalLine(Seek.Value/1000);
            cursor.Color=Color.FromHex("#F3F8FA");
            cursors.Add((graph,cursor));
            Plots.Children.Add(graph);
            graph.Refresh();
        }
        UpdateCursor();
    }
}
