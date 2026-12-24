using Serilog;
using SkyRoof.Satellites;
using UILibrary.Wpf.Controls;
using VE3NEA;
using VE3NEA.SkyTlm.Core;
using VE3NEA.SkyTlm.Discovery;

namespace SkyRoof
{
  // The signal parameters: manual changes, the search for unknown ones, and their dialog
  internal partial class TelemetrySession
  {
    //----------------------------------------------------------------------------------------------
    //                                   signal params override
    //----------------------------------------------------------------------------------------------
    // open the signal-details editor for the current transmitter and apply any manual override. The dialog is
    // centered over the given area of the screen
    internal void EditParams(Rectangle area)
    {
      // a transmitter with no parameters at all has the most to gain from Discover, and a hand-entered set
      // is the only other way in, so the dialog opens on the blank baseline instead of refusing (§4.8)
      var dlg = new SignalParamsDialog();
      dlg.DiscoverToggled += ToggleDiscovery;
      dlg.SaveOverrideRequested += SaveOverrideRequested;
      // every edit is applied as it is committed, so nothing is decided when the dialog closes - OK and
      // Cancel differ only in that Cancel puts the last written-down set back on its way out (§4.3)
      dlg.ParamsEdited += ParamsEditedHandler;
      ParamsDialog = dlg;
      try
      {
        dlg.Open(BuildDialogView(), area);
      }
      finally
      {
        // a session must never outlive the dialog it reports to (§7 P2: detach cleanly).
        StopDiscovery();
        ParamsDialog = null;
      }
    }



    //----------------------------------------------------------------------------------------------
    //                                   parameter discovery
    //----------------------------------------------------------------------------------------------
    // The Discover button is a toggle. A session searches the bursts that arrive from the press onward, in
    // the background, concurrently with normal decoding, and ends on the first CRC-valid frame, on the
    // second press, or when the dialog closes (§4.6a). Nothing it decodes is ever published: the search
    // runs inside VE3NEA.SkyTlm with no sinks wired to it at all (§4.6).

    private void ToggleDiscovery(bool start)
    {
      StopDiscovery();
      if (!start) return;

      // below the horizon a session can never be offered a burst — the pipeline it would listen to is not
      // built until AOS. refuse the press and say why, here in the click, so the line never shows the
      // "waiting" of a search that has not started
      if (!Terrestrial && !SatAboveHorizon)
      {
        ParamsDialog?.ShowDiscoveryStopped("satellite below horizon");
        return;
      }

      // GENESIS/HADES framing enters the sweep only for that family — the same keyword test the resolver
      // uses, applied to the satellite this transmitter belongs to (§4.3).
      string satName = $"{Satellite?.name} {Transmitter?.description}";
      var options = new DiscoveryOptions
      {
        GenesisFamily = satName.Contains("HADES", StringComparison.OrdinalIgnoreCase)
                        || satName.Contains("GENESIS", StringComparison.OrdinalIgnoreCase)
      };

      BurstsTaken = 0;
      // whether THIS search produced an answer, so its Ended notification can tell "the pass ran out" from
      // "found nothing". Per session rather than panel state: a set already confirmed by an earlier hand
      // edit is not this search's result.
      bool found = false;
      var session = new DiscoverySession(SignalParams ?? BlankParams, CoChannelParams, options);
      session.Progress += ShowDiscoveryProgress;
      session.Found += _ => found = true;
      session.Found += DiscoveryFound;
      session.Ended += () => BeginInvoke(() => ParamsDialog?.ShowDiscoveryEnded(found));
      Discovery = session;
      // build the search its own burst source if this transmitter's decode does not provide one
      CreatDestroyPipeline();
    }

    private void StopDiscovery()
    {
      var session = Discovery;
      if (session == null) return;
      Discovery = null;
      session.Dispose();
      // drop the detection-only pipeline the session was running on, if it had one
      CreatDestroyPipeline();
    }

    // the satellite has set: end the search and say so. Not a failure — the pass ran out before an answer
    // did — so the line reports the reason rather than "no parameters found". Telling the dialog first
    // makes this message, not the session's Ended notification, the one that stays on screen.
    private void StopDiscoveryAtLos()
    {
      ParamsDialog?.ShowDiscoveryStopped("search stopped: satellite below horizon");
      StopDiscovery();
    }

    /// <summary>
    /// Parameters for the detection-only pipeline a search falls back to. Blind FSK: the deviation is
    /// unknown, which is what sizes the analysis band for the widest plausible signal, and the search itself
    /// measures the real geometry from the samples afterwards. Nothing here is demodulated, so the baud only
    /// sets the width of the detector's matched template — the DB's rate when it has one (the format may be
    /// unsupported while the rate is perfectly well known), otherwise a mid-range default that keeps the
    /// template inside the signals the search can reach at all (200 - 20000 Bd).
    /// </summary>
    private SignalParams DiscoveryDetectorParams()
    {
      // with nothing resolved for this transmitter the baseline is blank, which reduces to exactly the same
      // detector as a DB row that carries no rate: blind FSK at the default template width (§4.8)
      var current = SignalParams ?? BlankParams;
      return current with
      {
        Modulation = Modulation.FSK,
        Baud = current.Baud > 0 ? current.Baud : DefaultDetectBaud,
        Deviation = null,
        AfCarrier = null,
        Manchester = null,
        Framing = Framing.Unknown,
        ResolvedBaud = null,
        ResolvedDeviation = null
      };
    }

    // Offer a burst to a running session and report where the search now stands. A burst the session drops
    // because the previous one is still under analysis is not counted as taken: the analysis it would have
    // started never began, and the skipped count is what tells the operator it happened.
    private void OfferToDiscovery(StreamingBurstReport report)
    {
      // a session that has already found its answer ignores the burst, so counting it as taken would leave
      // the line saying "analyzing" over a search that is over
      if (Discovery is not DiscoverySession session || !session.IsRunning) return;
      if (report.Segment is not { Length: > 0 }) return;   // a detect-only report carries nothing to analyze

      int skipped = session.Snapshot.BurstsSkipped;
      BurstsTaken++;
      session.Offer(report);

      var progress = session.Snapshot;
      if (progress.BurstsSkipped != skipped) BurstsTaken--;
      ShowDiscoveryProgress(progress);
    }

    // the search is analyzing while a burst it took is not yet counted as analyzed, and waiting otherwise
    private void ShowDiscoveryProgress(DiscoveryProgress progress)
      => ParamsDialog?.ShowDiscoveryProgress(progress.BurstsAnalyzed, progress.BurstsSkipped,
        BurstsTaken > progress.BurstsAnalyzed);

    // tier 1 of the hypothesis set: every co-channel transmitter of this satellite, resolved through the
    // production resolver and ignoring the DB's alive/status flags — it marks live transmitters inactive
    // often enough to matter (§4.2). Evaluated per burst, so a transmitter change mid-pass is picked up.
    private IEnumerable<SignalParams> CoChannelParams()
    {
      if (Satellite == null || Transmitter == null) yield break;
      foreach (var tx in Satellite.Transmitters)
      {
        if (ReferenceEquals(tx, Transmitter) || tx.downlink_low != Transmitter.downlink_low) continue;
        if (SignalParamsResolver.Resolve(tx) is { Baud: > 0 } p) yield return p;
      }
    }

    // A hypothesis decoded. Apply it to the current pass immediately and with no confirmation step: the
    // pass itself is the confirmation and it is free, while a wrong set publishes nothing at all — it
    // simply decodes nothing further, leaving the operator exactly where they already were (§4.5).
    private void DiscoveryFound(DiscoveryCandidate found)
    {
      BeginInvoke(() =>
      {
        StopDiscovery();
        // The tier-1 hypotheses are the co-channel siblings' own parameters, so an answer equal to one of
        // them is not saying that this transmitter is described wrongly — it is saying that the wrong
        // transmitter was selected. Switching to the sibling is the correction; writing its parameters onto
        // this row would file the frames under a transmitter that did not send them, and would offer to save
        // a duplicate of the sibling's values against the wrong uuid. Nothing is marked and nothing is
        // saved: the database was already right about the twin (§4.5).
        if (CoChannelTwin(found.Params) is SatnogsDbTransmitter twin)
        {
          string description = twin.description;
          ctx.SatelliteSelector.SetSelectedTransmitter(twin);
          if (SignalParams != null)
            ParamsDialog?.Repopulate(BuildDialogView(), $"these are {description}'s parameters — switched to it");
          return;
        }
        // the discovered set replaces the demod fields only; the telemetry-format override and the
        // dialog-only fields the search does not touch (AfCarrier, Manchester) are carried through (§6.5).
        var applied = (SignalParams ?? BlankParams) with
        {
          Modulation = found.Params.Modulation,
          Framing = found.Params.Framing,
          Baud = found.Params.Baud,
          Deviation = found.Params.ResolvedDeviation ?? found.Params.Deviation
        };
        foreach (var f in new[] { "Modulation", "Framing", "Baud", "Deviation" }) UserChangedFields.Add(f);
        // a discovered set has already decoded a frame — that is how the search found it — so it is
        // confirmed on arrival: the gear and the field dots go green, not the yellow of an untested edit.
        DemodValidated = true;
        ApplySignalParamsOverride(applied);
        ConfirmingFrames = 0;
        AddDiscoveryFrames(found);
        UpdateParamsState();
        UpdateParamsTooltip();
        // the parameters are known now, so the label stops saying "signal parameters unknown" (§4.8)
        UpdateTxStatus();
        // the dialog shows the found values with green dots at once, and starts the countdown that holds
        // Save back until 2 more frames have decoded with them (§2).
        ParamsDialog?.ShowDiscovered(applied, ConfirmFrames);
      });
    }

    // The frames the search itself decoded are the whole evidence for the answer, and until now they were
    // the one thing the operator could not see: the search decodes them inside BurstDiscovery with no sinks
    // wired at all. Show them in the tree, log them and serve them over KISS like any other frame (§4.4).
    // They do NOT count toward ConfirmingFrames: they are what made the parameters found, and the save gate
    // asks for 2 MORE (§4.2) — AddFrame leaves that counter alone, which is what keeps them out of it. The
    // SatNOGS submission is held by §4.6 and needs no gate here: applying the override has just re-armed
    // that hold, so no frame of this batch could be uploaded even if it were offered.
    private void AddDiscoveryFrames(DiscoveryCandidate found)
    {
      if (CurrentDecode is not DecodeSnapshot decode) return;
      foreach (var frame in found.Frames)
      {
        ctx.KissServer.SendToAll(frame);
        // no routing: the search decodes these inside BurstDiscovery with no assembler wired to it at all,
        // so nothing has been offered a fragment of them and none of them can be filed under a picture or a
        // message. They go to the pass node, which is where every frame went before there was a choice.
        AddFrame(frame, decode, default);
      }
    }

    // The co-channel sibling whose own database parameters the answer reproduces, or null (§4.5). Tier 1 of
    // the hypothesis set is exactly those siblings, but a generic tier-2 hypothesis can land on a sibling's
    // values and the conclusion is identical, so the tier is not tested here — only the parameters are.
    private SatnogsDbTransmitter? CoChannelTwin(SignalParams found)
    {
      if (Satellite == null || Transmitter == null) return null;
      return Satellite.Transmitters.FirstOrDefault(tx =>
        !ReferenceEquals(tx, Transmitter) && tx.downlink_low == Transmitter.downlink_low
        && ParamsMatch(SignalParamsResolver.Resolve(tx), found));
    }

    // the two sets describe the same signal. The rates are compared after the same rounding the operator and
    // the override file see, because the search measures 9600.83 against a curated 9600.
    private static bool ParamsMatch(SignalParams? db, SignalParams found)
    {
      if (db == null) return false;
      if (db.Modulation != found.Modulation || db.Framing != found.Framing) return false;
      if (SignalParamsResolver.RoundToStandard(db.ResolvedBaud ?? db.Baud)
        != SignalParamsResolver.RoundToStandard(found.ResolvedBaud ?? found.Baud)) return false;
      return SignalParamsResolver.RoundToStandard(db.ResolvedDeviation ?? db.Deviation)
        == SignalParamsResolver.RoundToStandard(found.ResolvedDeviation ?? found.Deviation);
    }

    // Save to overrides: write the parameters on screen into transmitters-override.json, keyed by the
    // transmitter uuid and marked read_only so the shipped defaults never clobber them. The only operator
    // action in the flow, and the only step that persists anything beyond the pass (§6.1).
    private void SaveOverrideRequested(object? sender, EventArgs e)
    {
      if (ParamsDialog == null || Transmitter == null) return;
      try
      {
        ctx.SatnogsDb.SaveTransmitterOverride(Transmitter, ParamsDialog.CurrentParams());
        // the operator has endorsed these parameters, so the frames decoded with them may be published (§4.6)
        OverrideSaved = true;
        UpdateUploadHold();
        // and they are now what Cancel goes back to: a saved set is the recorded truth about this
        // transmitter, so a Cancel after it has nothing to undo (§4.3)
        ParamsDialog.MarkSaved();
        // no frame is due to redraw the line, and it is still counting toward a decision now taken
        ParamsDialog.ShowConfirmingFrames(ConfirmingFrames, ConfirmFrames);
        UiMessage.Show(ParamsDialog, "Saved to transmitters-override.json.", "Signal Details");
      }
      catch (Exception ex)
      {
        Log.Error(ex, "saving the transmitter override failed");
        UiMessage.Show(ParamsDialog, "Could not save the override: " + ex.Message, "Signal Details", Tone.Warning);
      }
    }

    // package the current params, the available telemetry formats, and the per-field dot state for the dialog
    private SignalParamsView BuildDialogView()
    {
      var formatIds = TelemetryRegistry?.AllDefinitions
        .Select(d => d.Id).Where(id => !string.IsNullOrEmpty(id)).Select(id => id!)
        .Distinct().OrderBy(id => id).ToList() ?? new List<string>();
      // with nothing resolved for this transmitter the blank baseline stands in as both the current and the
      // database values, so every field reads as an override against "nothing" (§4.8)
      var current = SignalParams ?? BlankParams;
      string? dbFormatId = ResolveFormat(Satellite?.norad_cat_id, current.Framing)?.Id;

      return new SignalParamsView
      {
        Params = current,
        DbParams = ResolvedSnapshot ?? current,
        FormatIds = formatIds,
        FormatId = FormatOverrideId ?? dbFormatId,
        DbFormatId = dbFormatId,
        ModulationDot = DotFor("Modulation"),
        FramingDot = DotFor("Framing"),
        BaudDot = DotFor("Baud"),
        DeviationDot = DotFor("Deviation"),
        AfCarrierDot = DotFor("AfCarrier"),
        ManchesterDot = DotFor("Manchester"),
        DifferentialDot = DotFor("Differential"),
        FormatDot = FormatOverrideId == null ? SignalParamsDialog.FieldDot.None
          : FormatValidated ? SignalParamsDialog.FieldDot.Confirmed : SignalParamsDialog.FieldDot.Edited,
        // the save gate and the countdown live in the panel, where the frames arrive, so a reopened dialog
        // comes back as it was left rather than with Save unconditionally greyed out (§3, §4.3)
        CanSave = DemodProven && UserChangedFields.Count > 0,
        // terrestrial has no transmitter row to write against, and its parameters are a session tool rather
        // than a database correction, so Save is not offered there at all and the countdown in front of it
        // is replaced by the reason (§4.9). Kept apart from CanSave, which stays the verdict on the
        // evidence alone: the two answer different questions, and only one of them frames can change.
        Savable = Transmitter != null,
        Saved = OverrideSaved,
        Status = DemodValidated && UserChangedFields.Count > 0
          ? SignalParamsDialog.ConfirmingFramesText(ConfirmingFrames, ConfirmFrames, Transmitter != null,
            OverrideSaved) : null
      };
    }

    // dot state for one demod field: a user override (yellow until a frame confirms it, then green) takes
    // precedence over a pipeline finding (green — a finding only exists once a frame locked it).
    private SignalParamsDialog.FieldDot DotFor(string field)
    {
      if (UserChangedFields.Contains(field))
        return DemodValidated ? SignalParamsDialog.FieldDot.Confirmed : SignalParamsDialog.FieldDot.Edited;
      return PipelineFound(field) ? SignalParamsDialog.FieldDot.Confirmed : SignalParamsDialog.FieldDot.None;
    }

    // whether the pipeline discovered this field's value at run time (implies a frame decoded). Baud/Deviation
    // carry an explicit ResolvedBaud/ResolvedDeviation; Differential is overwritten in place, so it is detected
    // by comparison against the pristine DB-resolved snapshot.
    private bool PipelineFound(string field) => field switch
    {
      "Baud" => SignalParams?.ResolvedBaud != null,
      "Deviation" => SignalParams?.ResolvedDeviation != null,
      "Differential" => SignalParams?.Differential != ResolvedSnapshot?.Differential,
      _ => false
    };

    // An edit was committed in the open dialog. Apply it at once and hand the dialog back the state it does
    // not own: the dots, the save gate and the countdown all live here, where the frames arrive (§3).
    private void ParamsEditedHandler(object? sender, EventArgs e)
    {
      if (ParamsDialog == null) return;
      ApplyDialogResult(ParamsDialog);
      ParamsDialog.Refresh(BuildDialogView());
    }

    // apply the dialog result: the telemetry-format override takes a lightweight path (no pipeline rebuild,
    // future frames only); any demod-field change replaces the params and rebuilds the pipeline.
    private void ApplyDialogResult(SignalParamsDialog dlg)
    {
      if (dlg.ChangedFields.Contains("TelemetryFormat"))
      {
        FormatOverrideId = dlg.ResultFormatId;
        FormatOverride = TelemetryRegistry?.ById(FormatOverrideId);
        FormatValidated = false;
      }
      else if (dlg.ResetFields.Contains("TelemetryFormat"))
      {
        // reset back to NORAD resolution — drop the manual format override
        FormatOverride = null;
        FormatOverrideId = null;
        FormatValidated = false;
      }

      bool demodChanged = dlg.ChangedFields.Concat(dlg.ResetFields).Any(f => f != "TelemetryFormat");
      if (demodChanged)
      {
        foreach (var f in dlg.ChangedFields) if (f != "TelemetryFormat") UserChangedFields.Add(f);
        foreach (var f in dlg.ResetFields) if (f != "TelemetryFormat") UserChangedFields.Remove(f);
        // parameters the search found are applied as confirmed; a hand edit is a hypothesis until a frame
        // decodes with it.
        DemodValidated = dlg.DiscoveredApplied;
        ApplySignalParamsOverride(dlg.Result);
      }

      UpdateParamsState();
      UpdateParamsTooltip();
      // parameters entered against a blank baseline make an "unknown" transmitter decodable, so the status
      // label must be re-derived rather than left on DescribeUnsupported (§4.8)
      UpdateTxStatus();
    }

    // adopt the user-edited params and rebuild the pipeline so they take effect immediately. CreatDestroyPipeline
    // keeps the existing decoder while the transmitter is unchanged, so the decoder is torn down explicitly here
    // to force a fresh one built from the overridden params.
    private void ApplySignalParamsOverride(SignalParams newParams)
    {
      SignalParams = newParams;
      // a new set of parameters is a new claim, and none of the frames counted so far were decoded with it:
      // the evidence for saving restarts from zero (§4.1), and the uploads hold again until it is saved
      ConfirmingFrames = 0;
      OverrideSaved = false;
      UpdateUploadHold();

      if (Decoder != null)
      {
        Decoder.Purge();
        var old = Decoder;
        Decoder = null;
        CurrentDecode = null;
        old.Dispose();
      }
      CreatDestroyPipeline();
    }

    // the state shown by the gear button mirrors the dots: none with nothing to show, edited while a user override is pending a
    // confirming frame, confirmed once every pending override has produced one, or when the pipeline discovered a value
    // at run time (a locked baud/deviation, a resolved precoding) — which is itself a confirmed finding.
    private void UpdateParamsState()
    {
      bool userChange = UserChangedFields.Count > 0 || FormatOverrideId != null;
      bool pipelineFound = PipelineFound("Baud") || PipelineFound("Deviation") || PipelineFound("Differential");
      if (!userChange && !pipelineFound) { ParamsState = TelemetryParamsState.None; return; }

      bool demodOk = UserChangedFields.Count == 0 || DemodValidated;
      bool formatOk = FormatOverrideId == null || FormatValidated;
      ParamsState = demodOk && formatOk ? TelemetryParamsState.Confirmed : TelemetryParamsState.Edited;
    }

    // the upload hold's two inputs (§4.6), re-evaluated on the UI thread wherever either of them changes
    private void UpdateUploadHold() => UploadHeld = UserChangedFields.Count > 0 && !OverrideSaved;
  }
}
