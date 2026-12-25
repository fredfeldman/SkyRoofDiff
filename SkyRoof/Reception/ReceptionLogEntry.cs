using System.Globalization;
using System.Text;

namespace SkyRoof
{
  /// <summary>What is being received: a transmitter of a satellite in one orbit</summary>
  public record ReceptionTarget(string Satellite, int? NoradId, string Transmitter, string TransmitterId, double DownlinkHz,
    string Mode, int Orbit);

  /// <summary>One line of the reception log: one transmitter during one pass</summary>
  public class ReceptionLogEntry
  {
    public const string CsvHeader =
      "StartUtc,EndUtc,Satellite,NoradId,Transmitter,DownlinkHz,Mode,Orbit,MaxElevation,SignalDb,SignalSeconds,Received";
    private const string TimeFormat = "yyyy-MM-dd HH:mm:ss";

    public ReceptionTarget Target { get; }
    public DateTime StartUtc { get; set; }
    public DateTime EndUtc { get; set; }
    /// <summary>The highest elevation at which something was received</summary>
    public double? MaxElevation { get; set; }
    /// <summary>The highest level above the noise, null if the signal was not measured</summary>
    public double? SignalDb { get; set; }
    /// <summary>For how long the signal was present</summary>
    public int SignalSeconds { get; set; }

    // what was decoded, in the order in which it came. An entry from the file has only the text
    private readonly List<(string Name, int Count)> Decoded = new();
    private string DecodedText = "";

    public bool IsDecoded => DecodedText != "";
    public string Received => IsDecoded ? DecodedText : "signal";

    public ReceptionLogEntry(ReceptionTarget target, DateTime utc)
    {
      Target = target;
      StartUtc = EndUtc = utc;
    }

    /// <param name="name">In the singular, such as "frame"</param>
    public void AddDecoded(string name, int count)
    {
      int index = Decoded.FindIndex(item => item.Name == name);
      if (index < 0) Decoded.Add((name, count));
      else Decoded[index] = (name, Decoded[index].Count + count);
      DecodedText = string.Join("; ", Decoded.Select(item => $"{item.Count} {item.Name}" + (item.Count == 1 ? "" : "s")));
    }

    public void Extend(DateTime utc, double? elevation)
    {
      if (utc < StartUtc) StartUtc = utc;
      if (utc > EndUtc) EndUtc = utc;
      if (elevation != null) MaxElevation = Math.Max(MaxElevation ?? double.MinValue, elevation.Value);
    }




    //----------------------------------------------------------------------------------------------
    //                                          csv
    //----------------------------------------------------------------------------------------------
    public string ToCsv()
    {
      string[] fields = [
        StartUtc.ToString(TimeFormat, CultureInfo.InvariantCulture),
        EndUtc.ToString(TimeFormat, CultureInfo.InvariantCulture),
        Target.Satellite,
        Format(Target.NoradId),
        Target.Transmitter,
        Format(Math.Round(Target.DownlinkHz)),
        Target.Mode,
        Format(Target.Orbit),
        Format(MaxElevation, "F1"),
        Format(SignalDb, "F1"),
        Format(SignalSeconds),
        Received
      ];
      return string.Join(",", fields.Select(Quote));
    }

    private static string Format(IFormattable? value, string? format = null) =>
      value?.ToString(format, CultureInfo.InvariantCulture) ?? "";

    private static string Quote(string field)
    {
      field = field.ReplaceLineEndings(" ");
      return field.IndexOfAny([',', '"']) < 0 ? field : $"\"{field.Replace("\"", "\"\"")}\"";
    }

    /// <summary>Returns null if this is not a line of the log</summary>
    public static ReceptionLogEntry? FromCsv(string line)
    {
      var fields = SplitCsv(line);
      if (fields.Count != 12) return null;

      const NumberStyles style = NumberStyles.Float;
      var culture = CultureInfo.InvariantCulture;
      const DateTimeStyles utc = DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal;
      if (!DateTime.TryParseExact(fields[0], TimeFormat, culture, utc, out var start)) return null;
      if (!DateTime.TryParseExact(fields[1], TimeFormat, culture, utc, out var end)) return null;
      if (!double.TryParse(fields[5], style, culture, out double frequency)) return null;
      if (!int.TryParse(fields[7], out int orbit) || !int.TryParse(fields[10], out int seconds)) return null;

      double? elevation = null, signal = null;
      if (fields[8] != "") if (double.TryParse(fields[8], style, culture, out double value)) elevation = value; else return null;
      if (fields[9] != "") if (double.TryParse(fields[9], style, culture, out double value)) signal = value; else return null;

      int? noradId = null;
      if (fields[3] != "") if (int.TryParse(fields[3], out int id)) noradId = id; else return null;

      return new(new(fields[2], noradId, fields[4], "", frequency, fields[6], orbit), start)
      {
        EndUtc = end,
        MaxElevation = elevation,
        SignalDb = signal,
        SignalSeconds = seconds,
        DecodedText = fields[11] == "signal" ? "" : fields[11]
      };
    }

    private static List<string> SplitCsv(string line)
    {
      var fields = new List<string>();
      var field = new StringBuilder();
      bool quoted = false;

      for (int i = 0; i < line.Length; i++)
        if (quoted && line[i] == '"' && i + 1 < line.Length && line[i + 1] == '"') { field.Append('"'); i++; }
        else if (line[i] == '"') quoted = !quoted;
        else if (line[i] == ',' && !quoted) { fields.Add(field.ToString()); field.Clear(); }
        else field.Append(line[i]);

      fields.Add(field.ToString());
      return fields;
    }
  }
}
