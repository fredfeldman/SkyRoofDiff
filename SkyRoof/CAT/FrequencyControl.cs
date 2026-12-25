using System.Diagnostics;
using VE3NEA;

namespace SkyRoof
{
  // Tunes the radio, the SDR and the slicer to the selected transmitter or to a terrestrial frequency.
  // FrequencyWidget is the display of this class
  public class FrequencyControl
  {
    public Context ctx = null!;
    public RadioLink RadioLink = new();
    private readonly Slicer.Mode[] LsbModes = [Slicer.Mode.LSB, Slicer.Mode.LSB_D];

    // Transverter band the SDR is currently centered on (null when transverter is disabled
    // or no SDR band matches the active RF). Owned by XverterSetSlicerFrequency, which uses it
    // to detect band changes and retune the SDR to the center of the new band.
    private TransverterBand? XverterBand;

    // anything in RadioLink has changed
    public event EventHandler? SettingsChanged;

    // only the frequencies have changed, this happens all the time because of the Doppler effect
    public event EventHandler? FrequenciesChanged;

    // the PTT state or the abilities of the transmitter have changed
    public event EventHandler? TxStatusChanged;

    private void OnSettingsChanged()
    {
      SettingsChanged?.Invoke(this, EventArgs.Empty);

      ctx.WaterfallPanel?.Redraw();
    }

    private void OnFrequenciesChanged()
    {
      FrequenciesChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnTxStatusChanged()
    {
      TxStatusChanged?.Invoke(this, EventArgs.Empty);
    }

    internal string GetBandName(bool uplink)
    {
      var freq = uplink ? RadioLink.CorrectedUplinkFrequency : RadioLink.CorrectedDownlinkFrequency;
      return SatnogsDbTransmitter.GetBandName(freq);
    }




    //----------------------------------------------------------------------------------------------
    //                                 set from outside
    //----------------------------------------------------------------------------------------------
    public void SetTransmitter()
    {
      SettingsToRadioLink(false);
      OnSettingsChanged();
      ctx.CatControl.ApplyTune();
      ctx.RotatorControl.SetSatellite(ctx.SatelliteSelector.SelectedSatellite);
      RadioLinkToRadio();
      OnTxStatusChanged();
    }

    public void SetTerrestrialFrequency(double frequency)
    {
      SettingsToRadioLink(true, frequency);
      OnSettingsChanged();
      ctx.CatControl.ApplyTune();
      ctx.RotatorControl.SetSatellite(null);
      RadioLinkToRadio();
      OnTxStatusChanged();
      // the telemetry panel decodes terrestrial signals from manually entered parameters, so it must learn
      // that the radio has moved: nothing else tells it, and the tuned frequency is the pass identity there
      ctx.TelemetryPanel?.SetTransmitter();
    }

    internal void SetTransponderOffset(SatnogsDbTransmitter transponder, double offset)
    {
      // set the offset first
      var transponderCust = ctx.Settings.Satellites.GetOrCreateTransmitterCustomization(transponder);
      Debug.Assert(offset >= 0 && offset <= transponder.uplink_high - transponder.uplink_low);
      transponderCust.TransponderOffset = offset;

      // if same TX, just force its settings in case we were in terrestrial mode and changed them
      if (transponder == RadioLink.Tx) SetTransmitter();

      // if different TX, select it for all panels in the app
      else ctx.SatelliteSelector.SetSelectedTransmitter(transponder);
    }

    // called when the user has changed something in RadioLink
    internal void ApplyUserChanges()
    {
      RadioLink.ComputeFrequencies();
      RadioLinkToRadio();
      OnFrequenciesChanged();

      ctx.QsoEntryPanel?.SetMode();
    }
    internal void IncrementDownlinkFrequency(int delta)
    {
      //Ctrl-mousewheel-spin enables RIT
      RadioLink.RitEnabled = System.Windows.Input.Keyboard.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Control);
      RadioLink.IncrementDownlinkFrequency(delta);
      RadioLinkToRadio();
      OnSettingsChanged();
    }

    internal double GetDraggableFrequency()
    {
      return RadioLink.GetDraggableFrequency();
    }

    internal void SetDraggableFrequency(double freq)
    {
      RadioLink.SetDraggableFrequency(freq);
      RadioLinkToRadio();
      OnSettingsChanged();
    }

    internal void ClockTick()
    {
      if (RadioLink.IsTerrestrial) return;
      RadioLink.ObserveSatellite(ctx.SdrPasses);
      RadioLink.ComputeFrequencies();
      RadioLinkToRadio();
      OnFrequenciesChanged();
    }

    internal void RxTuned()
    {
      int delta = (int)(ctx.CatControl.Rx!.LastReadRxFrequency - RadioLink.CorrectedDownlinkFrequency);
      RadioLink.IncrementDownlinkFrequency(delta);
      RadioLinkToRadio();
      ctx.MainWindow.BeginInvoke(OnSettingsChanged);
    }

    internal void TxTuned()
    {
      // when FT4 XIT is on, ignore dial knob
      if (RadioLink.XitOffset != 0) return;

      int delta = (int)(ctx.CatControl.Tx!.LastReadTxFrequency - RadioLink.CorrectedUplinkFrequency);
      RadioLink.IncrementUplinkFrequency(delta);
      RadioLinkToRadio();
      ctx.MainWindow.BeginInvoke(OnSettingsChanged);
    }

    internal void ToggleRit()
    {
      RadioLink.RitEnabled = !RadioLink.RitEnabled;
      RadioLink.ComputeFrequencies();
      RadioLinkToRadio();
      OnSettingsChanged();
    }

    internal void SetRitFrequency(double frequency)
    {
      var currentFrequency = RadioLink.CorrectedDownlinkFrequency;
      if (RadioLink.RitEnabled) currentFrequency -= RadioLink.RitOffset;
      var delta = frequency - currentFrequency;

      if (Math.Abs(delta) > 25000) return;

      RadioLink.RitEnabled = true;
      RadioLink.RitOffset = delta;
      RadioLink.ComputeFrequencies();

      RadioLinkToRadio();
      OnSettingsChanged();
    }

    internal void SetPtt(bool ptt)
    {
      if (ctx.CatControl.Tx == null) return;

      ctx.CatControl.Tx!.SetPtt(ptt);
      OnTxStatusChanged();
    }

    // from FT4 self-decode
    internal void AdjustUplinkOffset(double error)
    {
      bool invert = RadioLink.Tx?.invert == true ^ LsbModes.Contains(RadioLink.DownlinkMode); 
      RadioLink.UplinkManualCorrection -= RadioLink.Tx?.invert == true ? -error : error;
      RadioLink.ComputeFrequencies();
      RadioLinkToRadio();
      OnFrequenciesChanged();
    }

    // FT4 XIT
    internal void SetXit(double xit)
    {
      RadioLink.XitOffset = RadioLink.Tx?.invert == true ? -xit : xit;
      RadioLink.ComputeFrequencies();
      RadioLinkToRadio();
      OnFrequenciesChanged();
    }





    //----------------------------------------------------------------------------------------------
    //                                     internal set
    //----------------------------------------------------------------------------------------------
    public void SettingsToRadioLink(bool isTerrestrial, double? frequency = null)
    {
      RadioLink.IsTerrestrial = isTerrestrial;
      if (isTerrestrial) RadioLink.DownlinkFrequency = frequency!.Value;

      RadioLink.RitEnabled = false;
      RadioLink.RitOffset = 0;

      if (!isTerrestrial)
      {
        RadioLink.Sat = ctx.SatelliteSelector.SelectedSatellite;
        RadioLink.Tx = ctx.SatelliteSelector.SelectedTransmitter;
        RadioLink.SatCust = ctx.Settings.Satellites.SatelliteCustomizations.GetOrCreate(RadioLink.Sat.sat_id);
        RadioLink.TxCust = ctx.Settings.Satellites.GetOrCreateTransmitterCustomization(RadioLink.Tx);
        RadioLink.ObserveSatellite(ctx.SdrPasses);
        isTerrestrial = RadioLink.IsTerrestrial; 

      }

      if (!isTerrestrial)
      {
        RadioLink.DownlinkDopplerCorrectionEnabled = true;
        RadioLink.DownlinkManualCorrectionEnabled = true;
        RadioLink.UplinkDopplerCorrectionEnabled = true;
        RadioLink.UplinkManualCorrectionEnabled = true;
      }

      RadioLink.ComputeFrequencies();
    }

    private void RadioLinkToRadio()
    {
      // mode in slicer
      if (ctx.Slicer != null) ctx.Slicer.NewMode = RadioLink.DownlinkMode;

      // mode in external radio
      ctx.CatControl.Rx?.SetRxMode(RadioLink.DownlinkMode);
      ctx.CatControl.Tx?.SetTxMode(RadioLink.UplinkMode);

      // ctcss tone of this transmitter in external radio
      ctx.CatControl.Tx?.SetCtcssTone(RadioLink.CtcssTone, RadioLink.CtcssEnabled);

      // freq in slicer
      if (ctx.Settings.Transverter.SdrOffsetEnabled)
        XverterSetSlicerFrequency();
      else
        SetSlicerFrequency();

      // freq in external radio (with optional transverter CAT offset)
      if (ctx.CatControl.Rx != null)
        SendCatRxFrequency(RadioLink.CorrectedDownlinkFrequency);

      if (RadioLink.CorrectedUplinkFrequency != 0 && ctx.CatControl.Tx != null)
        SendCatTxFrequency(RadioLink.CorrectedUplinkFrequency);

      // refresh the LED labels so the yellow "no matching CAT band" state tracks the active RF
      var transverter = ctx.Settings.Transverter;
      if (transverter.RxCatOffsetEnabled || transverter.TxCatOffsetEnabled)
        ctx.MainWindow?.ShowCatStatus();
    }

    private void SendCatRxFrequency(double rxRf)
    {
      var transverter = ctx.Settings.Transverter;
      if (transverter.RxCatOffsetEnabled)
      {
        var band = transverter.GetCatBand(rxRf);
        if (band == null)
          Serilog.Log.Warning($"RX CAT transverter offset enabled but no CAT band matches RF {rxRf:n0} Hz — skipping CAT command");
        else
          ctx.CatControl.Rx!.SetRxFrequency((long)Math.Truncate(rxRf - band.LoOffset));
      }
      else
        ctx.CatControl.Rx!.SetRxFrequency((long)Math.Truncate(rxRf));
    }

    private void SendCatTxFrequency(double txRf)
    {
      var transverter = ctx.Settings.Transverter;
      if (transverter.TxCatOffsetEnabled)
      {
        var band = transverter.GetCatBand(txRf);
        if (band == null)
          Serilog.Log.Warning($"TX CAT transverter offset enabled but no CAT band matches RF {txRf:n0} Hz — skipping CAT command");
        else
          ctx.CatControl.Tx!.SetTxFrequency((long)Math.Truncate(txRf - band.LoOffset));
      }
      else
        ctx.CatControl.Tx!.SetTxFrequency((long)Math.Truncate(txRf));
    }

    // True when RX CAT transverter offset is enabled but the current downlink RF falls outside
    // every configured CAT band — no CAT frequency is being sent in this state.
    public bool IsRxCatTransverterOutOfBand =>
      ctx.Settings.Transverter.RxCatOffsetEnabled &&
      ctx.Settings.Transverter.GetCatBand(RadioLink.CorrectedDownlinkFrequency) == null;

    // True when TX CAT transverter offset is enabled but the current uplink RF falls outside
    // every configured CAT band — no CAT frequency is being sent in this state.
    public bool IsTxCatTransverterOutOfBand =>
      ctx.Settings.Transverter.TxCatOffsetEnabled &&
      ctx.Settings.Transverter.GetCatBand(RadioLink.CorrectedUplinkFrequency) == null;

    public string GetRxCatTransverterOutOfBandMessage() =>
      $"RX CAT transverter offset is enabled, but no CAT transverter band covers the downlink frequency ({RadioLink.CorrectedDownlinkFrequency:n0} Hz). No frequency is being sent to the radio.";

    public string GetTxCatTransverterOutOfBandMessage() =>
      $"TX CAT transverter offset is enabled, but no CAT transverter band covers the uplink frequency ({RadioLink.CorrectedUplinkFrequency:n0} Hz). No frequency is being sent to the radio.";

    private void SetSlicerFrequency()
    {
      if (ctx.Sdr?.Enabled != true) return;

      double bandwidth = ctx.Sdr.Info.MaxBandwidth;
      double low = ctx.Sdr.Frequency - bandwidth / 2;
      double high = ctx.Sdr.Frequency + bandwidth / 2;

      double targetFrequency = RadioLink.CorrectedDownlinkFrequency!;

      if (targetFrequency < low || targetFrequency > high)
        if (ctx.Sdr.IsFrequencySupported(targetFrequency))
        {
          BringToPassband(targetFrequency);
          ctx.WaterfallPanel?.SetCenterFrequency(ctx.Sdr.Info.Frequency);
        }
        else
          return;

      low = ctx.Sdr.Frequency - bandwidth / 2;
      high = ctx.Sdr.Frequency + bandwidth / 2;

      if (targetFrequency >= low && targetFrequency <= high)
        if (ctx.Slicer?.Enabled == true)
        {
          // terrestrial has no doppler ramp; otherwise extrapolate at the last estimated rate
          double rate = RadioLink.IsTerrestrial ? 0 : RadioLink.DownlinkDopplerRate;
          ctx.Slicer.SetOffset(targetFrequency - ctx.Sdr.Frequency, rate);
        }
    }

    private bool BringToPassband(double frequency)
    {
      double bandWing = SdrConst.MAX_BANDWIDTH / 2;
      double sdrWing = ctx.Sdr!.Info.MaxBandwidth / 2;

      bool uhf = frequency >= SdrConst.UHF_CENTER_FREQUENCY - bandWing &&
        frequency <= SdrConst.UHF_CENTER_FREQUENCY + bandWing;

      if (uhf)
      {
        double minCenter = SdrConst.UHF_CENTER_FREQUENCY - bandWing + sdrWing;
        double maxCenter = SdrConst.UHF_CENTER_FREQUENCY + bandWing - sdrWing;
        frequency = Math.Max(minCenter, Math.Min(maxCenter, frequency));
      }

      bool vhf = frequency >= SdrConst.VHF_CENTER_FREQUENCY - bandWing &&
        frequency <= SdrConst.VHF_CENTER_FREQUENCY + bandWing;

      if (vhf)
      {
        double minCenter = SdrConst.VHF_CENTER_FREQUENCY - bandWing + sdrWing;
        double maxCenter = SdrConst.VHF_CENTER_FREQUENCY + bandWing - sdrWing;
        frequency = Math.Max(minCenter, Math.Min(maxCenter, frequency));
      }

      if (ctx.Sdr.IsFrequencySupported(frequency))
      {
        ctx.Sdr.Frequency = frequency;
        return true;
      }
      else return false;
    }




    //----------------------------------------------------------------------------------------------
    //                                       transverter
    //----------------------------------------------------------------------------------------------
    // Slicer tuning when a transverter feeds the SDR: the SDR is tuned to the IF, which is the
    // RF minus the LO offset of the transverter band. When no band covers the RF, no offset
    // applies and the no-transverter code does the tuning.
    private void XverterSetSlicerFrequency()
    {
      if (ctx.Sdr?.Enabled != true) return;

      double rfFrequency = RadioLink.CorrectedDownlinkFrequency!;
      var band = ctx.Settings.Transverter.GetSdrBand(rfFrequency);

      if (band == null)
      {
        XverterBand = null;
        SetSlicerFrequency();
        return;
      }

      var prevBand = XverterBand;
      XverterBand = band;

      double bandwidth = ctx.Sdr.Info.MaxBandwidth;
      double ifFrequency = rfFrequency - band.LoOffset;
      double bandIfLow = band.RfLow - band.LoOffset;
      double bandIfHigh = band.RfHigh - band.LoOffset;

      // on first activation or band crossing, retune the SDR to the IF center of the new band
      // so that the entire IF band is in view (when bandwidth allows)
      if (band != prevBand)
      {
        double ifCenter = (bandIfLow + bandIfHigh) / 2;
        if (ctx.Sdr.IsFrequencySupported(ifCenter))
        {
          ctx.Sdr.Frequency = ifCenter;
          ctx.WaterfallPanel?.SetCenterFrequency(GetSdrRfCenter());
        }
      }

      double low = ctx.Sdr.Frequency - bandwidth / 2;
      double high = ctx.Sdr.Frequency + bandwidth / 2;

      if (ifFrequency < low || ifFrequency > high)
        if (ctx.Sdr.IsFrequencySupported(ifFrequency))
        {
          XverterBringToPassband(ifFrequency, band);
          ctx.WaterfallPanel?.SetCenterFrequency(GetSdrRfCenter());
        }
        else
          return;

      low = ctx.Sdr.Frequency - bandwidth / 2;
      high = ctx.Sdr.Frequency + bandwidth / 2;

      if (ifFrequency >= low && ifFrequency <= high)
        if (ctx.Slicer?.Enabled == true)
        {
          // terrestrial has no doppler ramp; otherwise extrapolate at the last estimated rate
          double rate = RadioLink.IsTerrestrial ? 0 : RadioLink.DownlinkDopplerRate;
          ctx.Slicer.SetOffset(ifFrequency - ctx.Sdr.Frequency, rate);
        }
    }

    private bool XverterBringToPassband(double ifFrequency, TransverterBand band)
    {
      double sdrWing = ctx.Sdr!.Info.MaxBandwidth / 2;
      double bandIfLow = band.RfLow - band.LoOffset;
      double bandIfHigh = band.RfHigh - band.LoOffset;

      // constrain the new SDR center so that the passband stays within the transverter band
      if (bandIfHigh - bandIfLow >= 2 * sdrWing)
      {
        double minCenter = bandIfLow + sdrWing;
        double maxCenter = bandIfHigh - sdrWing;
        ifFrequency = Math.Max(minCenter, Math.Min(maxCenter, ifFrequency));
      }

      if (ctx.Sdr.IsFrequencySupported(ifFrequency))
      {
        ctx.Sdr.Frequency = ifFrequency;
        return true;
      }
      else return false;
    }

    // Returns the RF center frequency of the SDR.
    // When the transverter is active on a band, adds the LO offset back to the SDR's IF center
    // so callers see the displayed RF (e.g., for waterfall scale and ham-band detection).
    public double GetSdrRfCenter()
    {
      if (ctx?.Sdr == null) return 0;

      var xverter = ctx.Settings.Transverter;
      if (!xverter.SdrOffsetEnabled) return ctx.Sdr.Info.Frequency;

      var band = xverter.GetSdrBand(RadioLink.CorrectedDownlinkFrequency);
      return ctx.Sdr.Info.Frequency + (band?.LoOffset ?? 0);
    }
  }
}
