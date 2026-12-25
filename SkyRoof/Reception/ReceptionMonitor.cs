using System.IO;
using MathNet.Numerics;
using VE3NEA;

namespace SkyRoof
{
  /// <summary>Watches the signal of the selected satellite and what is decoded from it, and fills the reception log</summary>
  public class ReceptionMonitor
  {
    // after the transmitter is changed, the samples of the previous one are still being processed
    private static readonly TimeSpan SettlingTime = TimeSpan.FromSeconds(3);

    private readonly Context ctx;
    private readonly SignalDetector Detector = new();
    private DateTime BlockUtc;

    // finding the orbit number takes some time, so it is done once
    private SatnogsDbSatellite? OrbitSatellite;
    private int Orbit;

    private SatnogsDbTransmitter? CurrentTransmitter;
    private Slicer.Mode CurrentMode;
    private DateTime ChangeUtc;

    public readonly ReceptionLog Log = new(GetFileName());

    public ReceptionMonitor(Context ctx)
    {
      this.ctx = ctx;
      Detector.Measured += Detector_Measured;
    }

    public static string GetFileName() => Path.Combine(Utils.GetUserDataFolder(), "ReceptionLog.csv");

    private ReceptionLogSettings Settings => ctx.Settings.ReceptionLog;




    //----------------------------------------------------------------------------------------------
    //                                         signal
    //----------------------------------------------------------------------------------------------
    // called from the thread of the slicer
    public void ProcessSamples(DataEventArgs<Complex32> e, double bandwidth)
    {
      if (!Settings.Enabled || !Settings.LogUndecoded) return;

      BlockUtc = e.Utc;
      Detector.Process(e.Data.AsSpan(0, e.Count), bandwidth);
    }

    private void Detector_Measured(double levelDb, double offsetHz)
    {
      var utc = BlockUtc;
      ctx.MainWindow.Dispatcher.BeginInvoke(() => AddMeasurement(utc, levelDb, offsetHz));
    }

    private void AddMeasurement(DateTime utc, double levelDb, double offsetHz)
    {
      var link = ctx.FrequencyControl.RadioLink;
      if (link.IsTerrestrial || link.Sat == null || link.Tx == null) { CurrentTransmitter = null; return; }

      if (link.Tx != CurrentTransmitter || link.DownlinkMode != CurrentMode)
      {
        CurrentTransmitter = link.Tx;
        CurrentMode = link.DownlinkMode;
        ChangeUtc = DateTime.UtcNow;
      }

      if (!link.IsAboveHorizon) { OrbitSatellite = null; return; }
      if (DateTime.UtcNow - ChangeUtc < SettlingTime || levelDb < Settings.MinSignalDb) return;

      double receivedHz = link.CorrectedDownlinkFrequency + Slicer.GetModeOffset(link.DownlinkMode) + offsetHz;
      Log.AddSignal(MakeTarget(link.Sat, link.Tx, GetOrbit(link.Sat)), utc, levelDb, receivedHz,
        -link.DownlinkFrequency * link.DopplerFactor, GetElevation(link.Sat, utc));
    }

    private int GetOrbit(SatnogsDbSatellite satellite)
    {
      if (satellite != OrbitSatellite)
      {
        OrbitSatellite = satellite;
        Orbit = ctx.SdrPasses.GetCurrentOrNextPass(satellite)?.OrbitNumber ?? -1;
      }
      return Orbit;
    }

    private double? GetElevation(SatnogsDbSatellite satellite, DateTime utc) =>
      ctx.SdrPasses.ObserveSatellite(satellite, utc)?.Elevation.Degrees;

    private ReceptionTarget MakeTarget(SatnogsDbSatellite satellite, SatnogsDbTransmitter transmitter, int orbit)
    {
      // Telemetry may be decoded with the parameters of another transmitter on the same frequency. It is one signal,
      // so there must be one entry
      var link = ctx.FrequencyControl.RadioLink;
      bool isTuned = !link.IsTerrestrial && link.Sat == satellite && link.Tx != null &&
        (link.Tx == transmitter || Math.Abs((double)link.Tx.DownlinkLow - (double)transmitter.DownlinkLow) < 5000);
      if (isTuned) transmitter = link.Tx!;

      return new(satellite.name, satellite.norad_cat_id, transmitter.description, transmitter.uuid,
        isTuned ? link.DownlinkFrequency : (double)transmitter.DownlinkLow,
        isTuned ? link.DownlinkMode.ToString() : transmitter.mode ?? "", orbit);
    }




    //----------------------------------------------------------------------------------------------
    //                                       decoded data
    //----------------------------------------------------------------------------------------------
    // null satellite or transmitter: a terrestrial signal
    internal void AddDecoded(SatnogsDbSatellite? satellite, SatnogsDbTransmitter? transmitter, int orbit, string name, int count = 1)
    {
      if (!Settings.Enabled || satellite == null || transmitter == null || count <= 0) return;

      var utc = DateTime.UtcNow;
      Log.AddDecoded(MakeTarget(satellite, transmitter, orbit), utc, name, count, GetElevation(satellite, utc));
    }

    // from the selected satellite
    internal void AddDecoded(string name)
    {
      var link = ctx.FrequencyControl.RadioLink;
      if (link.IsTerrestrial || !link.IsAboveHorizon || link.Sat == null) return;
      AddDecoded(link.Sat, link.Tx, GetOrbit(link.Sat), name);
    }
  }
}
