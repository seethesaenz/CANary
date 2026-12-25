using System.Windows.Controls;
using CANary.Core;

namespace CANary.App;

public partial class ModulePanel : UserControl
{
    public ModulePanel() => InitializeComponent();

    public void Display(ScanResult? scan, IEnumerable<Entry> entries)
    {
        Groups.ItemsSource = null;
        if (scan == null)
        {
            Description.Text = "Scan to discover responding modules.";
            return;
        }
        var vehicle = FordVehicle.Identify(scan.Rows);
        var modules = ModuleExplorer.Build(scan,entries.Where(e=>e.Raw!=null).Select(e=>e.Raw!));
        Groups.ItemsSource = modules.GroupBy(m=>m.System);
        string scope = scan.Rows.Any(r=>r.Section==FordModule.Section && r.Module!="EX")
            ? "Ford enhanced identification only. Module names follow address candidates. ABS, restraints, steering, cluster, climate and 4WD routes were not checked."
            : "Standard OBD-II only. Ford discovery was not performed.";
        Description.Text = (vehicle == null ? "" : vehicle.Description + "   ·   ") + scope +
            " Fault counts cover standard records by status." +
            (vehicle == null ? "" : " Ford fault lists, transmission temperature and individual tire pressures remain unverified.");
    }
}
