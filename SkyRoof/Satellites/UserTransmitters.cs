using System.IO;
using Newtonsoft.Json;
using Serilog;
using VE3NEA;

namespace SkyRoof
{
  /// <summary>The transmitters that are not in the SatNOGS database, added by the user. They are kept in a file of their
  /// own, because the database is replaced with each download</summary>
  internal static class UserTransmitters
  {
    // the other identifiers come from SatNOGS and do not look like this
    public const string PREFIX = "user-";

    private class Entry
    {
      public string Uuid = "";
      public string SatId = "";
      // for the people who read the file
      public string? Satellite;
      public long Downlink;
      public string Description = "";
      public string? Mode;
      public float? Baud;
      public DateTime Added;
    }

    internal static string GetFileName() => Path.Combine(Utils.GetUserDataFolder(), "user-transmitters.json");

    /// <summary>Puts the transmitters in the list of the satellites, in place of those that are there already</summary>
    internal static void Apply(SatnogsDb db)
    {
      foreach (var satellite in db.Satellites) satellite.Transmitters.RemoveAll(tx => tx.IsUserAdded);

      try
      {
        foreach (var entry in Load())
          if (db.GetSatellite(entry.SatId) is { } satellite)
            satellite.Transmitters.Add(ToTransmitter(entry, satellite));
      }
      catch (Exception e)
      {
        Log.Error(e, "Failed to load the transmitters added by the user");
      }
    }

    // throws an exception if the file is damaged, so that it is not overwritten
    internal static SatnogsDbTransmitter Add(SatnogsDbSatellite satellite, long downlink, string description, string? mode, float? baud)
    {
      var entry = new Entry
      {
        Uuid = PREFIX + Guid.NewGuid().ToString("N"),
        SatId = satellite.sat_id,
        Satellite = satellite.name,
        Downlink = downlink,
        Description = description,
        Mode = mode,
        Baud = baud,
        Added = DateTime.UtcNow
      };
      var entries = Load();
      entries.Add(entry);
      Save(entries);

      var transmitter = ToTransmitter(entry, satellite);
      satellite.Transmitters.Add(transmitter);
      satellite.SetFlags();
      return transmitter;
    }

    /// <summary>Puts a new transmitter with the same identifier in place of the old one, so that the passes that are listed
    /// already keep the data they were received with</summary>
    internal static SatnogsDbTransmitter Update(SatnogsDbTransmitter old, long downlink, string description, string? mode, float? baud)
    {
      var entries = Load();
      var entry = entries.FirstOrDefault(entry => entry.Uuid == old.uuid) ?? throw new Exception($"The transmitter is not in the file {GetFileName()}");
      entry.Downlink = downlink;
      entry.Description = description;
      entry.Mode = mode;
      entry.Baud = baud;
      Save(entries);

      var satellite = old.Satellite;
      var transmitter = ToTransmitter(entry, satellite);
      satellite.Transmitters[satellite.Transmitters.IndexOf(old)] = transmitter;
      satellite.SetFlags();
      return transmitter;
    }

    internal static void Delete(SatnogsDbTransmitter transmitter)
    {
      var entries = Load();
      entries.RemoveAll(entry => entry.Uuid == transmitter.uuid);
      Save(entries);

      transmitter.Satellite.Transmitters.Remove(transmitter);
      transmitter.Satellite.SetFlags();
    }

    private static List<Entry> Load()
    {
      string path = GetFileName();
      return File.Exists(path) ? JsonConvert.DeserializeObject<List<Entry>>(File.ReadAllText(path)) ?? new() : new();
    }

    private static void Save(List<Entry> entries)
    {
      File.WriteAllText(GetFileName(), JsonConvert.SerializeObject(entries, Formatting.Indented));
    }

    private static SatnogsDbTransmitter ToTransmitter(Entry entry, SatnogsDbSatellite satellite) => new()
    {
      uuid = entry.Uuid,
      description = entry.Description,
      alive = true,
      status = "active",
      type = "Transmitter",
      service = "Unknown",
      downlink_low = entry.Downlink,
      mode = entry.Mode!,
      DownlinkMode = entry.Mode!,
      baud = entry.Baud,
      sat_id = entry.SatId,
      norad_cat_id = satellite.norad_cat_id,
      updated = entry.Added,
      Satellite = satellite
    };
  }
}
