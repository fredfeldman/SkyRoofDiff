namespace SkyRoof
{
  public class CatControl
  {
    public Context ctx = null!;
    public CatControlEngine? Rx, Tx;
    private bool rxEngineIncludesTx;
    private bool rxEngineCrossband;

    // the network connection to the IC-9700, null if it is not used
    private IcomLink? IcomLink;

    // the audio from the radio is available
    public bool HasRadioAudio => IcomLink?.HasAudio == true;

    /// <summary>
    /// Ensures CAT engines match settings and link topology. Does not restart engines
    /// when only frequency/mode changed — <see cref="FrequencyControl"/> pushes those via
    /// SetRxFrequency / SetRxMode / SetTxFrequency on the live engines.
    /// </summary>
    internal void ApplyTune()
    {
      var link = ctx.FrequencyControl.RadioLink;
      bool crossband = link.IsCrossBand;
      bool wantRx = ctx.Settings.Cat.RxCat.Enabled;
      bool wantTx = ctx.Settings.Cat.TxCat.Enabled && link.HasUplink;
      bool wantShare = wantTx && wantRx && IsSameEngine(ctx.Settings.Cat.TxCat, ctx.Settings.Cat.RxCat);
      bool rxAlsoTx = wantShare; // wantShare already implies wantTx

      SyncRxEngine(wantRx, rxAlsoTx, crossband);
      SyncTxEngine(wantTx, wantShare, crossband);

      ctx.MainWindow.ShowCatStatus();
    }

    internal void ApplySettings()
    {
      Shutdown();
      CreateIcomLink();
      ApplyTune();
      ctx.MainWindow.EnableRadioAudio();
    }

    // The network connection must be closed when the program exits, or the radio will stay busy. The engines that use rigctld
    // or skycatd are not stopped, this may take long if the host does not reply
    internal void CloseNetwork()
    {
      if (IcomLink == null) return;
      if (Rx is IcomCatEngine) RemoveRxEngine();
      if (Tx is IcomCatEngine) RemoveTxEngine();
      IcomLink.Dispose();
      IcomLink = null;
    }

    private void Shutdown()
    {
      DestroyAllEngines();
      IcomLink?.Dispose();
      IcomLink = null;
    }

    private static bool IsNetwork(CatRadioSettings settings) => settings.Enabled && settings.Connection == CatConnection.Ic9700Network;

    private void CreateIcomLink()
    {
      var settings = ctx.Settings.Cat;
      if (!IsNetwork(settings.RxCat) && !IsNetwork(settings.TxCat)) return;

      IcomLink = new(settings.Ic9700, settings.Ic9700.ReceiveAudio && IsNetwork(settings.RxCat), new IcomLog(settings.LogTraffic));
      IcomLink.AudioReceived += ctx.RadioAudio.AddSamples;
    }

    private CatControlEngine CreateEngine(CatRadioSettings settings)
    {
      return IsNetwork(settings) && IcomLink != null ? new IcomCatEngine(IcomLink, ctx.Settings.Cat) : new CatControlEngine(settings, ctx.Settings.Cat);
    }

    private void SyncRxEngine(bool wantRx, bool rxAlsoTx, bool crossband)
    {
      if (!wantRx)
      {
        if (Rx != null) RemoveRxEngine();
        return;
      }

      if (Rx == null)
      {
        Rx = CreateRxEngine();
        Rx.Start(true, rxAlsoTx, crossband);
        rxEngineIncludesTx = rxAlsoTx;
        rxEngineCrossband = crossband;
        if (rxAlsoTx) Tx = Rx;
        return;
      }

      if (RxEngineConfigNeedsUpdate(rxAlsoTx, crossband))
        ReconfigureRxEngine(rxAlsoTx, crossband);
    }

    private bool RxEngineConfigNeedsUpdate(bool rxAlsoTx, bool crossband) =>
      rxEngineIncludesTx != rxAlsoTx || rxEngineCrossband != crossband;

    private void SyncTxEngine(bool wantTx, bool wantShare, bool crossband)
    {
      if (!wantTx)
      {
        if (Tx != null) RemoveTxEngine();
        return;
      }

      if (wantShare)
      {
        if (Rx == null)
        {
          if (Tx != null) RemoveTxEngine();
          return;
        }

        if (Tx != null && Tx != Rx)
          RemoveTxEngine();

        Tx = Rx;
        return;
      }

      if (Tx == Rx)
        Tx = null;

      // a live standalone TX engine is kept as-is: it runs in TxOnly mode, where crossband
      // is not used, so a crossband change does not require rebuilding it
      if (Tx != null) return;

      Tx = CreateTxEngine();
      Tx.Start(false, true, crossband);
    }

    private void ReconfigureRxEngine(bool rxAlsoTx, bool crossband)
    {
      // merging TX into the shared RX engine: dispose a standalone TX engine first so
      // RemoveRxEngine + Tx = Rx does not leak the old TX thread/CAT connection.
      if (rxAlsoTx && Tx != null && Tx != Rx)
        RemoveTxEngine();

      RemoveRxEngine();
      Rx = CreateRxEngine();
      Rx.Start(true, rxAlsoTx, crossband);
      rxEngineIncludesTx = rxAlsoTx;
      rxEngineCrossband = crossband;
      if (rxAlsoTx) Tx = Rx;
    }

    private void RemoveRxEngine()
    {
      if (Rx == null) return;
      if (Tx == Rx) Tx = null;
      Rx.Dispose();
      Rx = null;
      rxEngineIncludesTx = false;
      rxEngineCrossband = false;
    }

    private void RemoveTxEngine()
    {
      if (Tx == null) return;
      if (Tx != Rx)
      {
        Tx.Dispose();
        Tx = null;
      }
      else
        Tx = null;
    }

    private void DestroyAllEngines()
    {
      if (Tx != null && Tx != Rx) Tx.Dispose();
      if (Tx == Rx) Tx = null;
      Rx?.Dispose();
      Rx = null;
      Tx = null;
      rxEngineIncludesTx = false;
      rxEngineCrossband = false;
    }

    private CatControlEngine CreateRxEngine()
    {
      var engine = CreateEngine(ctx.Settings.Cat.RxCat);
      engine.RxTuned += (s, e) => ctx.FrequencyControl.RxTuned();
      // when this engine is shared (Tx == Rx) it also drives the uplink, so wire TxTuned too;
      // an RX-only engine never fires it, so the extra subscription is harmless there
      engine.TxTuned += (s, e) => ctx.FrequencyControl.TxTuned();
      engine.StatusChanged += (s, e) => ctx.MainWindow.ShowCatStatus();
      return engine;
    }

    private CatControlEngine CreateTxEngine()
    {
      var engine = CreateEngine(ctx.Settings.Cat.TxCat);
      engine.TxTuned += (s, e) => ctx.FrequencyControl.TxTuned();
      engine.StatusChanged += (s, e) => ctx.MainWindow.ShowCatStatus();
      return engine;
    }

    private static bool IsSameEngine(CatRadioSettings txCat, CatRadioSettings rxCat)
    {
      return rxCat.Enabled
        && txCat.Enabled
        && rxCat.Connection == txCat.Connection
        && (rxCat.Connection == CatConnection.Ic9700Network || IsSameHostPort(rxCat, txCat));
        //&& rxCat.RadioType == txCat.RadioType;
    }

    public static bool IsSameHostPort(CatRadioSettings txCat, CatRadioSettings rxCat)
    {
      if (rxCat.Port != txCat.Port) return false;
      if (string.IsNullOrEmpty(rxCat.Host) || string.IsNullOrEmpty(txCat.Host))
        return false;

      string host1 = rxCat.Host;
      string host2 = txCat.Host;

      if (host1 == "127.0.0.1") host1 = "localhost";
      if (host2 == "127.0.0.1") host2 = "localhost";

      return string.Equals(host1, host2, StringComparison.OrdinalIgnoreCase);
    }
  }
}