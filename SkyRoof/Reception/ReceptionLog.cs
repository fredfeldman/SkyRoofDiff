using System.IO;
using System.Text;
using Serilog;

namespace SkyRoof
{
  public enum ReceptionLogChange { Added, Updated, Removed, Loaded }

  /// <summary>
  /// When the signals of the satellites were received, with or without decoding them. It has nothing to do with the
  /// QSO log. All methods are called in the thread of the user interface.
  /// </summary>
  public class ReceptionLog
  {
    // a signal that is not decoded must be present this long, but not necessarily all the time: many satellites
    // only send a short packet now and then
    private const int MIN_SIGNAL_SECONDS = 5;
    private static readonly TimeSpan SignalWindow = TimeSpan.FromSeconds(60);
    // after such a gap a new entry is made even in the same orbit, for the geostationary satellites
    private static readonly TimeSpan MaxGap = TimeSpan.FromHours(1);
    // the Doppler shift has to change this much to tell a satellite from a local signal
    private const double MIN_DOPPLER_CHANGE_HZ = 300;
    private const int MIN_POINTS = 20;
    private const int MAX_POINTS = 300;
    // the frequency of the one kind has to be this much steadier than that of the other
    private const double MAX_SPREAD_RATIO = 0.6;

    private record struct SignalPoint(DateTime Utc, double LevelDb, double ReceivedHz, double DopplerHz, double? Elevation);

    private readonly string FileName;
    private readonly List<ReceptionLogEntry> entries = new();
    // the lines that could not be read are written back as they are, the user may have edited the file
    private readonly List<string> UnknownLines = new();
    private bool IsLoaded, IsChanged, IsFailureLogged;

    // the signal that is being received now
    private ReceptionTarget? Target;
    private readonly List<SignalPoint> Points = new();
    private bool? IsLocal;

    /// <summary>In the order of the start time</summary>
    public IReadOnlyList<ReceptionLogEntry> Entries => entries;
    public event Action<ReceptionLogChange, ReceptionLogEntry?>? Changed;

    public ReceptionLog(string fileName)
    {
      FileName = fileName;
    }




    //----------------------------------------------------------------------------------------------
    //                                        reception
    //----------------------------------------------------------------------------------------------
    /// <summary>Something has been decoded, there is no doubt that the satellite is received</summary>
    public void AddDecoded(ReceptionTarget target, DateTime utc, string name, int count, double? elevation)
    {
      var entry = FindEntry(target, utc);
      bool isNew = entry == null;
      entry ??= AddEntry(target, utc);

      entry.AddDecoded(name, count);
      entry.Extend(utc, elevation);
      NotifyChanged(isNew ? ReceptionLogChange.Added : ReceptionLogChange.Updated, entry);
    }

    /// <summary>There is a signal on the frequency of the satellite. Called once a second while it is present</summary>
    /// <param name="receivedHz">The frequency of the signal at the antenna</param>
    /// <param name="dopplerHz">The Doppler shift that a signal of the satellite has now</param>
    public void AddSignal(ReceptionTarget target, DateTime utc, double levelDb, double receivedHz, double dopplerHz, double? elevation)
    {
      if (!IsSame(target, Target))
      {
        Target = target;
        Points.Clear();
        IsLocal = null;
      }

      Points.Add(new(utc, levelDb, receivedHz, dopplerHz, elevation));
      if (Points.Count > MAX_POINTS) Points.RemoveAt(0);

      var entry = FindEntry(target, utc);

      // Until the Doppler shift has changed enough it is not known if the signal is local. It is logged, because
      // the signal of a satellite may be short, and removed if it proves to be local
      bool? isLocal = CheckIfLocal();
      if (isLocal == true)
      {
        if (IsLocal != false && entry is { IsDecoded: false }) Remove(entry);
        IsLocal ??= true;
        return;
      }
      if (isLocal == false) IsLocal = false;
      if (IsLocal == true) return;

      if (entry != null)
      {
        AddPoint(entry, Points[^1]);
        NotifyChanged(ReceptionLogChange.Updated, entry);
        return;
      }

      var recent = Points.Where(point => utc - point.Utc <= SignalWindow).ToArray();
      if (recent.Length < MIN_SIGNAL_SECONDS) return;

      entry = AddEntry(target, recent[0].Utc);
      foreach (var point in recent) AddPoint(entry, point);
      NotifyChanged(ReceptionLogChange.Added, entry);
    }

    private static void AddPoint(ReceptionLogEntry entry, SignalPoint point)
    {
      entry.SignalSeconds++;
      entry.SignalDb = Math.Max(entry.SignalDb ?? double.MinValue, point.LevelDb);
      entry.Extend(point.Utc, point.Elevation);
    }

    // A local signal stays at the same frequency, that of a satellite follows the Doppler shift. Null if not known yet,
    // or if the frequency of the signal changes so much that this cannot be told
    private bool? CheckIfLocal()
    {
      double change = Points.Max(point => point.DopplerHz) - Points.Min(point => point.DopplerHz);
      if (Points.Count < MIN_POINTS || change < MIN_DOPPLER_CHANGE_HZ) return null;

      double receivedSpread = Spread(Points.Select(point => point.ReceivedHz));
      double transmittedSpread = Spread(Points.Select(point => point.ReceivedHz - point.DopplerHz));
      if (receivedSpread < MAX_SPREAD_RATIO * transmittedSpread) return true;
      if (transmittedSpread < MAX_SPREAD_RATIO * receivedSpread) return false;
      return null;
    }

    private static double Spread(IEnumerable<double> values)
    {
      // the range of the middle half of the values, a few of them may be far off if the signal is weak
      var array = values.Order().ToArray();
      return array[3 * array.Length / 4] - array[array.Length / 4];
    }

    private static bool IsSame(ReceptionTarget a, ReceptionTarget? b) =>
      b != null && a.Satellite == b.Satellite && a.TransmitterId == b.TransmitterId && a.Orbit == b.Orbit;

    // the entries read from the file have no transmitter ID, so they are never continued
    private ReceptionLogEntry? FindEntry(ReceptionTarget target, DateTime utc) =>
      entries.FindLast(entry => IsSame(target, entry.Target) && utc - entry.EndUtc < MaxGap);

    private ReceptionLogEntry AddEntry(ReceptionTarget target, DateTime utc)
    {
      var entry = new ReceptionLogEntry(target, utc);
      entries.Add(entry);
      return entry;
    }

    public void Remove(ReceptionLogEntry entry)
    {
      if (entries.Remove(entry)) NotifyChanged(ReceptionLogChange.Removed, entry);
    }

    private void NotifyChanged(ReceptionLogChange change, ReceptionLogEntry? entry)
    {
      IsChanged = true;
      Changed?.Invoke(change, entry);
    }




    //----------------------------------------------------------------------------------------------
    //                                          file
    //----------------------------------------------------------------------------------------------
    /// <summary>Does nothing if there is nothing new</summary>
    public void Save()
    {
      if (!IsLoaded) Load();
      // the old entries would be lost
      if (!IsLoaded || !IsChanged) return;

      try
      {
        Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
        string tempFileName = FileName + ".tmp";
        var lines = UnknownLines.Concat(entries.OrderBy(entry => entry.StartUtc).Select(entry => entry.ToCsv()));
        // with the byte order mark, Excel needs it
        File.WriteAllLines(tempFileName, lines.Prepend(ReceptionLogEntry.CsvHeader), new UTF8Encoding(true));
        File.Move(tempFileName, FileName, true);
        IsChanged = IsFailureLogged = false;
      }
      catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
      {
        LogFailure(ex, "save");
      }
    }

    public void Load()
    {
      if (IsLoaded) return;

      string[] lines = [];
      try
      {
        if (File.Exists(FileName))
        {
          // it may be open in another program
          using var stream = new FileStream(FileName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
          using var reader = new StreamReader(stream);
          lines = reader.ReadToEnd().Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line != "").ToArray();
        }
      }
      catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
      {
        LogFailure(ex, "read");
        return;
      }

      IsLoaded = true;
      var oldEntries = new List<ReceptionLogEntry>();
      foreach (string line in lines.Where(line => line != ReceptionLogEntry.CsvHeader))
        if (ReceptionLogEntry.FromCsv(line) is { } entry) oldEntries.Add(entry);
        else UnknownLines.Add(line);

      if (UnknownLines.Count > 0) Log.Warning($"Reception log: {UnknownLines.Count} lines are not in the format of the log");

      entries.InsertRange(0, oldEntries.OrderBy(entry => entry.StartUtc));
      Changed?.Invoke(ReceptionLogChange.Loaded, null);
    }

    // it is tried again every minute
    private void LogFailure(Exception ex, string action)
    {
      if (!IsFailureLogged) Log.Error(ex, $"Failed to {action} the reception log");
      IsFailureLogged = true;
    }
  }
}
