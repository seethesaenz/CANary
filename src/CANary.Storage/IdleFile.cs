using System.Globalization;
using System.Text.RegularExpressions;
using CANary.Core;
using Microsoft.VisualBasic.FileIO;

namespace CANary.Storage;

public static class IdleFile
{
    public static Session Open(string path)
    {
        var match = Regex.Match(Path.GetFileName(path), @"^F150-(idle|evaluation)-(\d{8}-\d{6})\.(csv|md)$", RegexOptions.IgnoreCase);
        if (!match.Success || !DateTime.TryParseExact(match.Groups[2].Value, "yyyyMMdd-HHmmss",
            CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var started))
            throw new InvalidDataException("Choose an original F150-idle or F150-evaluation file with a timestamp.");
        string FileFor(string name, string ext) => Path.Combine(Path.GetDirectoryName(path)!,
            $"F150-{name}-{match.Groups[2].Value}.{ext}");
        string csv = FileFor("idle","csv"), report = FileFor("evaluation","md");
        if (!File.Exists(path) || !File.Exists(csv) && !File.Exists(report)) throw new FileNotFoundException();
        if (new[] { csv, report }.Any(p => File.Exists(p) && new FileInfo(p).Length > 8_000_000))
            throw new InvalidDataException("File too large.");
        List<Entry> items = [];
        if (File.Exists(csv))
        {
            using var parser = new TextFieldParser(csv);
            parser.SetDelimiters(",");
            if (parser.ReadFields() is not ["ms","module","pid","state","Measurement","Value","display"])
                throw new InvalidDataException("Unexpected idle CSV header.");
            while (!parser.EndOfData)
            {
                if (parser.ReadFields() is not [var time, var module, var pid, var state, var label, var value, var display]
                    || !long.TryParse(time, out long ms) || ms < (items.LastOrDefault()?.Ms ?? 0) || ms > 86400000
                    || !Regex.IsMatch(module, @"\A(7E[89A-F]|18DAF1[0-9A-F]{2})\z")
                    || !byte.TryParse(pid, NumberStyles.HexNumber, null, out byte code)
                    || !Enum.TryParse<ReadingState>(state, out var status) || !Enum.IsDefined(status))
                    throw new InvalidDataException("Invalid idle CSV sample.");
                string unit = code == 12 ? "rpm" : Regex.Match(label, @"\(([^)]+)\)$").Groups[1].Value;
                double? number = null;
                if (unit != "hex" && status is ReadingState.Valid or ReadingState.Undecoded)
                {
                    if (!double.TryParse(value, CultureInfo.InvariantCulture, out double n) || !double.IsFinite(n))
                        throw new InvalidDataException("Invalid measurement.");
                    number = n;
                }
                items.Add(new(ms, new(module, "Idle", label.Split(" (")[0], display, status)
                    { Sensor = new(module,code), Number = number, Unit = unit, Received = DateTimeOffset.UnixEpoch.AddMilliseconds(ms) }));
            }
        }
        return new(new(new("file:" + Guid.NewGuid(), "F-150"), "Idle evaluation", started,
            items.LastOrDefault()?.Ms ?? 0, Decoder:"0.3 CSV"), items, Report: File.Exists(report) ? File.ReadAllText(report) : null);
    }
}
