using System.Windows.Threading;
using MathNet.Numerics;
using Serilog;
using SkyRoof.Satellites;
using VE3NEA;
using VE3NEA.SkyFM;
using VE3NEA.SkyTlm.Audio;
using VE3NEA.SkyTlm.Core;
using VE3NEA.SkyTlm.Discovery;
using VE3NEA.SkyTlm.Imaging;
using VE3NEA.SkyTlm.Telemetry;

namespace SkyRoof
{
  internal enum TelemetryStatus { Normal, Decoding, Error }

  // whether the signal parameters differ from those in the database, and if a frame was decoded with them
  internal enum TelemetryParamsState { None, Edited, Confirmed }

  // The telemetry decoder without its user interface. It runs the decoding pipeline of the selected transmitter
  // and puts what was received in Tree. The Telemetry panel shows the tree and the state below.
  //
  // The decoders call from their own thread, everything that touches the tree or the state is posted to the thread
  // that created the session.
  internal partial class TelemetrySession : IDisposable
  {
    private readonly Context ctx;
    private readonly Dispatcher Dispatcher = Dispatcher.CurrentDispatcher;
    private bool IsDisposed;
    internal readonly TelemetryTree Tree = new();
    private SatnogsDbSatellite? Satellite;
    // null while terrestrial: the panel declines to know about a satellite it is not decoding, so a
    // terrestrial frame cannot be filed — or uploaded — under one that was not on the air (§4.9). The
    // selector remains the source of truth, and leaving terrestrial mode restores both from it.
    private SatnogsDbTransmitter? Transmitter;
    private bool Terrestrial;
    // Terrestrial decoding has no transmitter, no orbit and no pass to be keyed on, so the tuned downlink
    // frequency is the identity instead (§4.9): it names the pass node, keys the keep-or-rebuild test and
    // heads the archive record. Zero while a satellite is selected, where the uuid and the orbit are the
    // identity as before. A dial move is therefore a new pass - but not a new set of parameters.
    private double TerrestrialHz => Terrestrial ? ctx.FrequencyControl.RadioLink.DownlinkFrequency : 0;
    internal static string DescribeTerrestrial(double hz) => $"Terrestrial {hz / 1e6:F3} MHz";
    private bool SatAboveHorizon = false;
    private SignalParams? SignalParams;
    // The ranked co-channel telemetry sibling (§2.3 of cochannel_sstv_pairing_plan) and its own freshly
    // resolved params. Non-null only when an SSTV transmitter is selected and its downlink carries a
    // decodable sibling; null in every other case, which is why nothing changes for an unpaired selection.
    // The pipeline's run-time findings (ResolvedBaud / ResolvedDeviation) are written back into this params
    // object, so it must be resolved once per transmitter change and then left alone.
    private (SatnogsDbTransmitter Transmitter, SignalParams Params)? Sibling;
    // §3: the (transmitter, params) pair that drives the telemetry pipeline — the selection itself whenever
    // the selection is telemetry-decodable (identical to today in every unpaired case), the sibling when an
    // SSTV transmitter is selected, and null for a CW / FM / unsupported selection, which never pulls in a
    // sibling. Used for two things only: constructing the StreamingPipeline and stamping the frames'
    // DecodeSnapshot. SignalParams, ResolvedSnapshot, UserChangedFields, the dots and the gear all stay
    // bound to the selection.
    // the two branches are written as statements rather than a conditional, so each converts to the
    // declared type directly: a common type inferred across them would drop the transmitter's nullability
    private (SatnogsDbTransmitter? Transmitter, SignalParams Params)? TelemetrySource
    {
      get
      {
        if (IsTelemetryDecodable()) return (Transmitter, SignalParams!);
        return Sibling;
      }
    }
    private TelemetryDecocder? Decoder;
    // the samples come from another thread, also while the decoder is being replaced or disposed
    private readonly object DecoderLock = new();
    private SatnogsUploader? SatnogsUploader;
    private TelemetryRegistry? TelemetryRegistry;
    private ILogger? FrameLogger;
    private DecodeSnapshot? CurrentDecode;

    // provenance state for the SignalParams dialog's status dots and the gear button. All of it is per
    // transmitter and reset on every transmitter change (see SetTransmitter). ResolvedSnapshot is the pristine
    // DB-resolved params captured before the pipeline writes back any finding, used to tell a pipeline-discovered
    // Differential from a curated one (Baud/Deviation carry their own ResolvedBaud/ResolvedDeviation instead).
    private SignalParams? ResolvedSnapshot;
    // names of the SignalParams fields the user has manually overridden (subset of the demod fields)
    private readonly HashSet<string> UserChangedFields = new();
    // a frame has decoded since the last demod override — turns the user-changed demod dots (and the gear) green
    private bool DemodValidated;
    // user-selected telemetry-format definition (null = resolve by NORAD) and whether a frame has parsed with it
    private TelemetryDefinition? FormatOverride;
    private string? FormatOverrideId;
    private bool FormatValidated;

    // parameter discovery (discover_params_plan.md): the running search and the dialog it reports to. Both
    // are null unless the operator has pressed Discover; discovery costs nothing when idle.
    private DiscoverySession? Discovery;
    private SignalParamsDialog? ParamsDialog;
    // the parameters proven enough to persist (§2). DemodValidated says one frame decoded with the params in
    // use — that is what turns the dots green. ConfirmingFrames counts the frames after it, and only when it
    // reaches ConfirmFrames may the set be written to the override file or uploaded to SatNOGS: one frame can
    // be a coincidence, three in a row cannot.
    private int ConfirmingFrames;
    private const int ConfirmFrames = 2;
    private bool DemodProven => DemodValidated && ConfirmingFrames >= ConfirmFrames;
    // SatNOGS gets frames decoded with the database's own parameters, or with a set the operator has
    // endorsed by saving it to the override file — and with nothing else. A set that merely works for one
    // pass stays local: the tree, the archive file and the KISS socket all have it, but an upload is the one
    // consequence that cannot be withdrawn, so it waits for the click rather than for the countdown (§4.6).
    // Read on the decode thread and written on the UI thread, hence volatile.
    private volatile bool UploadHeld;
    // the parameters in use are the ones written to transmitters-override.json. Cleared by any further edit:
    // a set edited after saving is unendorsed again, and holds again.
    private bool OverrideSaved;
    // bursts the running session took for analysis, so the status line can tell analyzing (one is under
    // analysis) from waiting (the search is idle between bursts): the session counts a burst as analyzed
    // only once it is done with it. A burst dropped because the previous one was still running is not
    // counted here — the analysis it would have started never began.
    private int BurstsTaken;
    // bursts a pass may produce without a valid frame before the status label suggests Discover. A few
    // marginal bursts decoding nothing is ordinary; a run of them is what wrong parameters look like.
    private const int DiscoverHintBursts = 5;
    // template width, in Bd, for a discovery detector on a transmitter whose DB row carries no rate at all
    // (CW, SSTV, FM voice). Mid-range on purpose: too wide a template sums noise across bins the signal
    // never fills, too narrow a one sits inside a fast signal and still detects it.
    private const double DefaultDetectBaud = 4800;
    // the baseline the dialog and the search start from when the transmitter has no parameters at all
    // (§4.8): every field the operator fills in reads as an override against "nothing" and gets its dot,
    // and Reset to database value clears it back to empty.
    private static readonly SignalParams BlankParams =
      new(0, Modulation.Unknown, Framing.Unknown, 48000, null);

    // the FM speech-to-text engine (integration §10). It loads a large model (~71 MB, ~1.5 s), so a single
    // instance is created lazily on first use and SHARED across transmitter changes rather than rebuilt with
    // every decoder; disposed on panel close. Null until an FM transmitter is selected with the model present.
    private SherpaOnnxEngine? FmSpeechEngine;




    //----------------------------------------------------------------------------------------------
    //                                            system
    //----------------------------------------------------------------------------------------------
    internal TelemetrySession(Context ctx)
    {
      this.ctx = ctx;

      string path = Path.Combine(Utils.GetUserDataFolder(), "TelemetryRegistry");
      TelemetryRegistry = new TelemetryRegistry(path);

      SatnogsUploader = new SatnogsUploader(ctx);
    }

    public void Dispose()
    {
      // what the decoder still sends below is saved to the files, but not shown
      IsDisposed = true;

      // stop and free the decode pipeline (joins its worker thread and releases native FFTW memory)
      DetachDecoder()?.Dispose();
      CurrentDecode = null;

      // free the shared FM speech engine (the decoder above no longer uses it)
      FmSpeechEngine?.Dispose();
      FmSpeechEngine = null;

      SatnogsUploader?.Dispose();
      SatnogsUploader = null;

      (FrameLogger as IDisposable)?.Dispose();
      FrameLogger = null;
    }

    private void BeginInvoke(Action action)
    {
      Dispatcher.BeginInvoke(() => { if (!IsDisposed) action(); });
    }




    //----------------------------------------------------------------------------------------------
    //                                            state
    //----------------------------------------------------------------------------------------------
    // one of the properties below has changed
    internal event Action? StateChanged;

    // the content of the node has changed and has to be shown again if the node is selected
    internal event Action<TelemetryNode>? ContentChanged;

    // the satellite and transmitter
    internal string Title { get; private set => SetState(ref field, value); } = "";
    internal string StatusText { get; private set => SetState(ref field, value); } = "";
    internal TelemetryStatus Status { get; private set => SetState(ref field, value); }
    internal string ParamsTooltip { get; private set => SetState(ref field, value); } = "";
    internal TelemetryParamsState ParamsState { get; private set => SetState(ref field, value); }
    internal bool CanEditParams { get; private set => SetState(ref field, value); } = true;

    private void SetState<T>(ref T field, T value)
    {
      if (EqualityComparer<T>.Default.Equals(field, value)) return;
      field = value;
      StateChanged?.Invoke();
    }

    private void UpdateContent(TelemetryNode node)
    {
      ContentChanged?.Invoke(node);
    }




    //                                     pipeline
    //----------------------------------------------------------------------------------------------
    internal void SetTransmitter()
    {
      var newSatellite = ctx.SatelliteSelector.SelectedSatellite;
      var newTransmitter = ctx.SatelliteSelector.SelectedTransmitter;
      bool newTerrestrial = ctx.FrequencyControl.RadioLink.IsTerrestrial;

      // a redundant re-selection of the same transmitter (e.g. a band switch that re-raises the event) must keep
      // the resolved params, the manual-override state and the pipeline's run-time findings intact. Otherwise the
      // panel's SignalParams is replaced by a fresh copy while the still-running decoder keeps writing findings
      // (locked baud/deviation) into the old object, so the tooltip / dialog dots / gear stop reflecting them.
      bool sameTransmitter = !newTerrestrial && !Terrestrial && Transmitter != null
        && Transmitter.uuid == newTransmitter.uuid && SignalParams != null
        // the user may have edited it
        && Transmitter.downlink_low == newTransmitter.downlink_low && Transmitter.mode == newTransmitter.mode
        && Transmitter.baud == newTransmitter.baud;
      if (sameTransmitter)
      {
        Satellite = newSatellite;
        Transmitter = newTransmitter;
        Title = $"{Satellite!.name}  {Transmitter!.description}";
        UpdateTxStatus();
        return;
      }

      // staying in terrestrial mode is the same "selection": the manual parameters live as long as
      // terrestrial mode does, and a dial move keeps them — the operator is decoding whatever is at the
      // tuned frequency, and re-typing the parameters at every dial move would be absurd (§4.9). The
      // frequency is the terrestrial pass identity, so UpdateTxStatus's rebuild opens a new pass node.
      if (newTerrestrial && Terrestrial)
      {
        UpdateTxStatus();
        return;
      }

      // while terrestrial the panel holds no selection at all (§4.9): what the selector still points at is
      // not what the radio is tuned to, and copying it here is what would misfile a terrestrial frame.
      Satellite = newTerrestrial ? null : newSatellite;
      Transmitter = newTerrestrial ? null : newTransmitter;
      Terrestrial = newTerrestrial;

      // a new transmitter discards any manual override / provenance state and resets the gear button color
      UserChangedFields.Clear();
      DemodValidated = false;
      ConfirmingFrames = 0;
      FormatOverride = null;
      FormatOverrideId = null;
      FormatValidated = false;
      OverrideSaved = false;
      UpdateUploadHold();
      ParamsState = TelemetryParamsState.None;

      if (Terrestrial) Title = "Terrestrial";
      else Title = $"{Satellite!.name}  {Transmitter!.description}";

      ResolveSignalParams();
      UpdateTxStatus();
      CreatDestroyPipeline();
    }

    private void ResolveSignalParams()
    {
      if (Terrestrial)
      {
        // entering terrestrial mode starts from nothing; the set the operator then enters by hand is never
        // resolved over, because a re-tune inside terrestrial mode does not reach here at all (§4.9)
        SignalParams = null;
        Sibling = null;
        return;
      }

      SignalParams = SignalParamsResolver.Resolve(Transmitter!);
      // snapshot the pristine DB-resolved params before the pipeline writes any finding back into SignalParams
      ResolvedSnapshot = SignalParams is null ? null : SignalParams with { };
      ResolveSibling();
      UpdateParamsTooltip();
    }

    // Resolve the co-channel transmitter that drives telemetry when the selection cannot (§2.2 rows 2
    // and 4): an SSTV or SSDV selection borrows the top-ranked decodable transmitter on its own downlink.
    // A selection that is telemetry-decodable already is its own source and needs no sibling, and a CW /
    // FM / unsupported one deliberately gets none — those two are the only pairings this feature makes.
    private void ResolveSibling()
    {
      Sibling = null;
      if (IsTelemetryDecodable()) return;
      if (!IsSstvDecodable() && !SignalParamsResolver.HasSsdv(Transmitter)) return;

      var tx = CoChannel.RankedTelemetrySibling(Satellite, Transmitter);
      if (tx != null && SignalParamsResolver.Resolve(tx) is SignalParams p) Sibling = (tx, p);
    }

    /// <summary>Refresh the params tooltip of the status labels with the same "name: value" fields the Signal
    /// Details dialog shows (the values actually used for decoding, so the pipeline's locked deviation/baud
    /// replace the curated ones once found), plus the telemetry format its frames are parsed with. Re-called
    /// when a frame arrives so the actual values replace the initial ones once the pipeline locks them.</summary>
    private void UpdateParamsTooltip()
    {
      // pass the pristine DB snapshot so a pipeline-discovered precoding (Differential, overwritten in place with
      // no self-contained flag) is asterisked here too, the same way baud/deviation are
      string tooltip = DescribeSignalParamsOrUnknown(SignalParams, ResolvedSnapshot);
      // §4: with the gear hidden while a sibling drives telemetry, the tooltip is the only place its
      // parameters are visible — append its block, under its own transmitter description so the two blocks
      // cannot be confused, below the selected transmitter's.
      if (Sibling is { } sibling)
        tooltip += $"\n\n{sibling.Transmitter.description}\n{DescribeSignalParams(sibling.Params)}";
      ParamsTooltip = tooltip;
    }

    // the tooltip-style params text, or "Parameters unknown" when there are none. db is the pristine DB-resolved
    // baseline used to flag a pipeline-discovered precoding; null (the pass-summary callers) leaves it unflagged.
    private string DescribeSignalParamsOrUnknown(SignalParams? p, SignalParams? db = null) =>
      p == null ? "Parameters unknown" : DescribeSignalParams(p, db);

    // the dialog's fields as "name: value" lines. Baud/Deviation show the pipeline finding when present, else the
    // curated value; the telemetry format is the manual override when set, else the NORAD-resolved definition.
    // Fields without a value (unknown enums, null numerics, tri-states left on Auto, an unresolved format) are omitted.
    private string DescribeSignalParams(SignalParams p, SignalParams? db = null)
    {
      // baud/deviation carry their own run-time-vs-curated flag (self-contained); precoding needs the db baseline
      // to detect a run-time change. A changed value shows with an asterisk the same way the META block marks it.
      var lines = EnumSignalParamFields(p, db).Select(f => $"{f.Name}: {f.Value}{(f.Changed ? " *" : "")}").ToList();
      string? format = FormatOverrideId ?? ResolveFormat(Satellite?.norad_cat_id, p.Framing)?.Id;
      if (!string.IsNullOrEmpty(format)) lines.Add($"Telemetry format: {format}");
      return string.Join("\n", lines);
    }

    // the "  name: value" signal-param lines for the META block: same fields, indented, and any value the
    // pipeline resolved at run time to something other than the DB-resolved value flagged with a trailing '*'.
    private string DescribeSignalParamsMeta(DecodeSnapshot snapshot)
    {
      var p = snapshot.SignalParams;
      // the pristine DB snapshot is only known for the currently selected transmitter's decoder — and it
      // describes the SELECTION, so it is no baseline for a sibling's frames or a co-channel SSTV image
      var db = ReferenceEquals(snapshot, CurrentDecode) && ReferenceEquals(snapshot.Transmitter, Transmitter)
        ? ResolvedSnapshot : null;

      var lines = EnumSignalParamFields(p, db)
        .Select(f => $"  {f.Name}: {f.Value}{(f.Changed ? " *" : "")}").ToList();

      string? usedFormat = FormatFor(snapshot)?.Id;
      if (!string.IsNullOrEmpty(usedFormat))
      {
        string? dbFormat = ResolveFormat(snapshot.Satellite?.norad_cat_id, p.Framing)?.Id;
        lines.Add($"  Telemetry format: {usedFormat}{(usedFormat != dbFormat ? " *" : "")}");
      }
      return lines.Count == 0 ? "" : string.Join("\n", lines) + "\n";
    }

    // the valued signal-param fields as (name, value, changed) tuples, skipping any field without a value. When
    // a DB-resolved snapshot is supplied, Changed marks a value the pipeline discovered at run time that differs
    // from the curated one (a run-time baud/deviation lock, or a discovered precoding mode).
    private IEnumerable<(string Name, string Value, bool Changed)> EnumSignalParamFields(SignalParams p, SignalParams? db)
    {
      if (p.Modulation != Modulation.Unknown)
        yield return ("Modulation", IsOrbcomm(p) ? "SDPSK (Orbcomm)" : p.Modulation.ToString(), false);
      if (p.Framing != Framing.Unknown)
        yield return ("Framing", p.Framing.ToString(), false);

      double baud = p.ResolvedBaud ?? p.Baud;
      if (baud != 0)
        yield return ("Baud rate", FormatTlmNumber(baud), p.ResolvedBaud != null && p.ResolvedBaud != p.Baud);

      double? deviation = p.ResolvedDeviation ?? p.Deviation;
      if (deviation is double dev)
        yield return ("Deviation, Hz", FormatTlmNumber(dev), p.ResolvedDeviation != null && p.ResolvedDeviation != p.Deviation);

      if (p.AfCarrier is double afCarrier)
        yield return ("AF carrier, Hz", FormatTlmNumber(afCarrier), false);

      if (p.Manchester is bool manchester)
        yield return ("Manchester", manchester ? "On" : "Off", false);

      if (p.Differential is bool differential)
        yield return ("Precoding (diff.)", differential ? "On" : "Off", db != null && differential != db.Differential);
    }

    private static string FormatTlmNumber(double value) =>
      value.ToString("0.###", System.Globalization.CultureInfo.CurrentCulture);

    private static string FormatTlmNullable(double? value) => value is double v ? FormatTlmNumber(v) : "";

    private static string FormatTriState(bool? value) => value switch { true => "On", false => "Off", null => "Auto" };

    private void CreatDestroyPipeline()
    {
      // terrestrial has no horizon and no pass to gate on: the manual parameters are the whole precondition
      // there — or a running search, which is how a terrestrial signal with no parameters at all is reached
      // (§4.8) — while a satellite still needs its pass (§4.9)
      bool decodeWanted = Terrestrial ? SignalParams != null || Discovery != null : SatAboveHorizon;
      // §2.2: the telemetry branch follows the resolved telemetry source, which is the selection itself
      // unless an SSTV transmitter is selected; the SSTV branch follows the whole downlink, not the
      // selection. Both may name a transmitter other than the selected one.
      var telemetrySource = TelemetrySource;
      bool telemetry = telemetrySource != null;
      bool sstv = IsSstvBranchWanted();
      bool orbcomm = IsOrbcommDecodable();
      // the FM branch runs only with the model downloaded; the engine loads lazily here (once per session,
      // then shared) so an FM transmitter with no model simply builds no FM branch (status reflects it)
      var fmEngine = decodeWanted && IsFmDecodable() ? EnsureFmEngine() : null;
      // a discovery session needs a burst source. The telemetry pipeline is one, but it does not exist when
      // the transmitter is CW/SSTV/FM or its format is unsupported — exactly the cases the operator reaches
      // for Discover in — so the search brings its own detection-only pipeline (§4.1).
      var detectParams = Discovery != null && !telemetry ? DiscoveryDetectorParams() : null;
      bool needPipeline = decodeWanted && (telemetry || sstv || orbcomm || fmEngine != null || detectParams != null);

      // keep the existing decoder only if it was built for the currently selected transmitter. a transmitter
      // change must rebuild the pipeline: otherwise it keeps decoding with the previous transmitter's params
      // and its frames get attributed to the newly selected transmitter (wrong sat/norad/telemetry parser).
      // starting or ending a search changes which branches the decoder carries, so it rebuilds for that too.
      // the identity that matters is the TELEMETRY SOURCE's, not the selection's: switching between the two
      // members of a co-channel pair resolves to the same pair of branches, and tearing the decoder down
      // would throw away a locked baud and the in-progress SSTV image for no gain.
      // a terrestrial decode has no uuid to compare, so the tuned frequency answers for it: a dial move
      // rebuilds the pipeline and opens a new pass node, while the manual parameters survive it (§4.9)
      var identity = telemetrySource?.Transmitter ?? Transmitter;
      bool matches = Decoder != null && CurrentDecode != null
        && (identity == null
          ? CurrentDecode.Transmitter == null && CurrentDecode.TerrestrialHz == TerrestrialHz
          : CurrentDecode.Transmitter?.uuid == identity.uuid)
        && (Decoder.Sstv != null) == sstv
        && (Decoder.Orbcomm != null) == orbcomm
        && (Decoder.Detector != null) == (detectParams != null);

      if (needPipeline && matches)
      {
        // A kept decoder goes on writing its run-time findings (a locked baud / deviation) into the params
        // object it was BUILT with. When the selection has just moved onto that decoder's own telemetry
        // source — the other member of a co-channel pair — ResolveSignalParams has meanwhile replaced
        // SignalParams with a fresh resolution of the same transmitter, which carries none of those
        // findings. Adopt the running object so the tooltip, the dots and the gear keep showing the values
        // the pipeline is actually using (§3). ResolvedSnapshot is left alone: it is the pristine DB
        // baseline, and that is exactly what the asterisks are measured against.
        if (CurrentDecode != null && ReferenceEquals(CurrentDecode.Transmitter, Transmitter)
          && !ReferenceEquals(CurrentDecode.SignalParams, SignalParams))
        {
          SignalParams = CurrentDecode.SignalParams;
          UpdateParamsTooltip();
          UpdateParamsState();
        }
        return;
      }
      if (!needPipeline && Decoder == null) return;

      // destroy the existing decoder: purge its queued IQ (recorded for the old transmitter / tuning) so the
      // backlog is discarded rather than decoded and mis-attributed, then dispose it
      var old = DetachDecoder();
      if (old != null)
      {
        old.Purge();
        CurrentDecode = null;
        old.Dispose();
      }

      // create the new decoder, binding the current selection to its handlers so every frame it emits is
      // attributed to this transmitter even if the selection changes while the frame is in flight
      if (needPipeline)
      {
        // one decoder, but up to two identities in it: telemetry events are attributed to the telemetry
        // source and SSTV events to the transmitter that advertises SSTV. In the unpaired case both are the
        // selection and this is exactly the single snapshot of before.
        var snapshot = new DecodeSnapshot(Satellite, telemetrySource?.Transmitter ?? Transmitter,
          telemetrySource?.Params ?? SignalParams!, ctx.SdrPasses.GetCurrentOrNextPass(Satellite)?.OrbitNumber ?? -1,
          TerrestrialHz);
        var sstvSnapshot = SstvSnapshot(snapshot);
        CurrentDecode = snapshot;
        Decoder = new(snapshot.SignalParams, snapshot.Satellite?.norad_cat_id, telemetry, sstv, fmEngine, detectParams, orbcomm);
        // shared by the frame handler and the two assembler subscriptions below, all of which run on the
        // decode thread and none of which outlive this decoder
        var pushed = new PushOutcome();
        if (Decoder.Pipeline != null)
        {
          // the image assembler is fed from the frame handler, and is captured here rather than read off
          // the Decoder field when a frame surfaces: by then the field may already hold the next
          // transmitter's decoder, and this decoder's frames must never reach that one's assembler.
          var images = Decoder.Images;
          var voice = Decoder.Voice;
          Decoder.Pipeline.FrameDecoded += frame => FrameDecodedHandler(frame, snapshot, images, voice, pushed);
          Decoder.Pipeline.BurstDecoded += report => BurstDecodedHandler(report, snapshot);
        }
        if (Decoder.Images != null)
        {
          // the image-id → tree-node map lives in the subscription closure, the same way the SSTV one
          // does, so an image finalized by a disposed decoder's flush can never collide with an id of the
          // next decoder's images. Images ride the telemetry frames, so they carry the TELEMETRY
          // snapshot's identity — there is no third snapshot here.
          var imageNodes = new Dictionary<int, TelemetryNode>();
          // ImageUpdated fires once per fragment the assembler took in, synchronously inside the Push the
          // frame handler is sitting in, which is what makes the flag readable there. ImageCompleted does
          // not set it: it also fires for the image the sender has just moved off, which this frame did
          // not go into.
          Decoder.Images.ImageUpdated += product => { pushed.Accepted = true; SsdvImageHandler(product, snapshot, imageNodes, false); };
          Decoder.Images.ImageCompleted += product => SsdvImageHandler(product, snapshot, imageNodes, true);
        }
        if (Decoder.Voice != null)
        {
          // one node per message, keyed the way the images are — but a voice message has no id of its own,
          // so the key is the message's first sub-frame number, which is what the assembler segments on and
          // is stable for the life of a message. The closure keeps a disposed decoder's flush out of the
          // next decoder's nodes, exactly as above.
          var voiceNodes = new Dictionary<int, TelemetryNode>();
          // sets the accept flag on the same terms as the image subscription above
          Decoder.Voice.VoiceUpdated += product => { pushed.Accepted = true; VoiceMessageHandler(product, snapshot, voiceNodes, false); };
          Decoder.Voice.VoiceCompleted += product => VoiceMessageHandler(product, snapshot, voiceNodes, true);
        }
        // the detection-only branch exists for the search alone: its bursts go to the session and nowhere
        // else — no frames, no tree entry, no status label, because nothing here was decoded.
        if (Decoder.Detector != null) Decoder.Detector.BurstDecoded += OfferToDiscovery;
        if (Decoder.Sstv != null)
        {
          // the image-id → tree-node map lives in the subscription closure, so images from a disposed
          // decoder's flush can never collide with ids of the next decoder's images
          var imageNodes = new Dictionary<int, TelemetryNode>();
          Decoder.Sstv.ImageUpdated += evt => SstvImageHandler(evt, sstvSnapshot, imageNodes);
          Decoder.Sstv.ImageCompleted += evt => SstvImageHandler(evt, sstvSnapshot, imageNodes);
        }
        if (Decoder.Fm != null)
        {
          // the single "FM Speech" leaf's state lives in this closure, so a disposed decoder's flush lines
          // can never land in the next decoder's transcript node
          var fm = Decoder.Fm;
          var info = new FmTranscriptInfo(snapshot, fm, fm.OutputSampleRate);
          fm.LineCompleted += (line, index) => FmLineCompletedHandler(fm, line, info);
          fm.LineUpdated += line => BeginInvoke(() => UpdateFmPending(line, info));
        }
        if (Decoder.Orbcomm != null)
        {
          // the single leaf of this decoder, for the same reason as above
          var info = new OrbcommInfo(snapshot);
          Decoder.Orbcomm.ReportUpdated += report => BeginInvoke(() => ShowOrbcomm(report, info, false));
          Decoder.Orbcomm.ReportCompleted += report => OrbcommCompletedHandler(report, info);
        }
      }
    }

    private bool IsDecodable()
    {
      return IsTelemetryDecodable() || IsSstvDecodable() || IsSsdvDecodable() || IsFmDecodable() || IsOrbcommDecodable();
    }

    private bool IsOrbcommDecodable() => IsOrbcomm(SignalParams);

    // the resolver gives this modulation to the Orbcomm transmitters only
    private static bool IsOrbcomm(SignalParams? p) => p?.Modulation == Modulation.Other;

    // FM voice is decodable to a speech transcript (§10) when the transmitter's mode is FM. Whether the
    // decoder actually runs also needs the downloaded model (see FmModelPresent / EnsureFmEngine).
    private bool IsFmDecodable()
    {
      return SignalParams?.Modulation == Modulation.FM;
    }

    private bool IsTelemetryDecodable()
    {
      return SignalParamsResolver.IsTelemetryDecodable(SignalParams);
    }

    // SSTV needs no framing or baud: the VIS header / sync cadence in the demod domain carries the mode.
    // HasSstv also catches mixed FSK+SSTV transmitters (UmKA-1) that classify as FSK — for
    // those BOTH decoders run concurrently and self-gate on their own signatures.
    private bool IsSstvDecodable()
    {
      if (SignalParams == null) return false;
      return SignalParams.Modulation == Modulation.SSTV || SignalParamsResolver.HasSstv(Transmitter);
    }

    // §2.2 row 4: an SSDV row is not a transmitter at all but a payload type carried inside a telemetry
    // stream — HADES-SA's "SSDV" row and its "FSK 800 bps" row are the same 436.875 MHz signal — so it
    // resolves to Modulation.Unknown and can never build a pipeline of its own. Yet it is the row an
    // operator naturally picks, and it must not be a dead end: it decodes whenever the co-channel sibling
    // that actually carries it does, which is exactly what makes the selection worth calling decodable.
    // Whether that sibling's frames really yield images is the assembler factory's answer, not a mode
    // string's — see IsImagingWanted.
    private bool IsSsdvDecodable()
    {
      return SignalParamsResolver.HasSsdv(Transmitter) && TelemetrySource != null;
    }

    // Whether the resolved telemetry source's frames carry images this build can reconstruct. Asked of the
    // factory, which is the single place that maps a framing to an assembler, so the status line cannot
    // drift from what the decoder actually builds. It allocates one throwaway assembler per call, which is
    // a small object and is only asked on a selection or horizon change.
    private bool IsImagingWanted()
    {
      return TelemetrySource is { } source
        && ImageAssemblerFactory.Create(source.Params, Satellite?.norad_cat_id) != null;
    }

    // §2.2: the SSTV branch runs whenever ANY transmitter on this downlink advertises SSTV, whatever is
    // selected and whatever the DB alive flags say — the decoder self-gates on VIS/sync, so an inactive
    // transmitter costs only filter CPU. IsSstvDecodable stays in the union because it also catches a
    // selection whose resolved modulation is SSTV through a layer HasSstv does not read.
    private bool IsSstvBranchWanted()
    {
      // no terrestrial early-out: with the selection cleared while terrestrial (§4.9),
      // HasCoChannelSstv(null, null) is false and HasSstv(null) is false, so the rule reduces by itself to
      // SignalParams?.Modulation == Modulation.SSTV - choosing SSTV in the combo is all it takes to start
      // the decoder, terrestrial or not, and co-channel pairing stays satellite-only without a guard.
      return IsSstvDecodable() || CoChannel.HasCoChannelSstv(Satellite, Transmitter);
    }

    // The identity SSTV images are attributed to: the co-channel transmitter that advertises SSTV, which may
    // be the selection, a sibling, or (when the branch runs only because the selection resolved to
    // Modulation.SSTV) neither, in which case the telemetry snapshot's identity is reused unchanged.
    private DecodeSnapshot SstvSnapshot(DecodeSnapshot telemetrySnapshot)
    {
      var tx = CoChannel.SstvTransmitter(Satellite, Transmitter);
      if (tx == null || ReferenceEquals(tx, telemetrySnapshot.Transmitter)) return telemetrySnapshot;
      // the same orbit: both branches belong to the one pass this decoder was built for
      return new DecodeSnapshot(Satellite, tx, SignalParamsResolver.Resolve(tx) ?? telemetrySnapshot.SignalParams,
        telemetrySnapshot.Orbit);
    }

    private void BurstDecodedHandler(StreamingBurstReport report, DecodeSnapshot snapshot)
    {
      // hand the burst to a running discovery search (§4.1). Offer returns immediately and drops the burst
      // if the previous one is still under analysis, so this stays free on the decode thread.
      OfferToDiscovery(report);

      BeginInvoke(() =>
        {
          // create the pass entry on the first burst (grayed until a valid frame arrives), not on the first frame
          var (passNode, txPassInfo) = EnsureCurrentPassNode(snapshot);
          txPassInfo.BurstCount++;
          SetStatus("DECODING...", TelemetryStatus.Decoding);
          if (double.IsNaN(txPassInfo.MaxSnrDb) || report.Burst.SnrDb > txPassInfo.MaxSnrDb)
            txPassInfo.MaxSnrDb = report.Burst.SnrDb;
          UpdateContent(passNode);
        }
       );
    }

    private void FrameDecodedHandler(Frame frame, DecodeSnapshot snapshot, IImageAssembler? images,
      IAudioAssembler? voice, PushOutcome pushed)
    {
      ctx.KissServer.SendToAll(frame);
      // held frames are dropped, not queued: uploading starts at the Save click and runs forward from there
      // (§4.6). Parameters that were never edited are never held — the plain database path is untouched.
      if (!UploadHeld && snapshot.Satellite?.norad_cat_id is int norad) SatnogsUploader?.Submit(frame, norad);
      // Which tree node the frame's leaf will go under, asked BEFORE the Push that may answer it: these are
      // the assemblers' own structural gates, and they are true for a fragment the Push then throws away —
      // a failed checksum, a duplicate, an offset that cannot be placed. Those are exactly the frames a
      // picture's child list would otherwise be missing, and nothing downstream can recover them, since
      // only the fragments that survived raise an event.
      bool toImage = images?.IsImageFrame(frame) == true;
      bool toVoice = voice?.IsVoiceFrame(frame) == true;
      pushed.Accepted = false;
      // Images ride the telemetry frames, so every frame is offered unconditionally and the assembler's
      // own source parser drops the ones that are not image fragments — on HADES-SA, where the SSDV
      // packets are interleaved with telemetry on one downlink, that is most of them. Re-transcoding the
      // whole image per accepted fragment costs microseconds, so this stays on the decode thread.
      images?.Push(frame);
      // voice rides the same frames as images, and is offered on the same terms — the assembler's own gate
      // drops everything that is not a codec2 sub-frame, which on this downlink is most frames. Re-decoding
      // the whole message per sub-frame is under a millisecond, so it too stays on the decode thread.
      voice?.Push(frame);
      // Read after both Pushes and before the marshal below, which is what puts the tree in the right order:
      // a fragment that opens a picture reaches ShowSsdvImage through a BeginInvoke queued INSIDE the Push
      // above, so the node it is filed under is already on the tree by the time AddFrame runs. Moving either
      // Push below this marshal would silently leave every first fragment parentless.
      var routing = new FrameRouting(toImage, toVoice, pushed.Accepted);
      BeginInvoke(() =>
      {
        // read before AddFrame, which may set DemodValidated on this very frame: that frame is the one that
        // made the parameters found, and what the save gate asks for is 2 MORE of them (§4.2).
        bool wasValidated = DemodValidated;
        AddFrame(frame, snapshot, routing);
        // frames decoded AFTER the parameters went green are the evidence the save decision rests on (§2).
        // The increment is kept out of the null-conditional call so that it also runs with the dialog closed
        // — the count must survive the operator closing the dialog and letting the pass run. Gated on the
        // current decoder's snapshot like the validation in AddFrame, so a late frame from a pre-override
        // pipeline cannot prove parameters it was never decoded with.
        if (frame.CrcValid == true && ReferenceEquals(snapshot, CurrentDecode) && DemodValidated)
        {
          // the frame that first validates the set does not count toward the two that must follow it, but it
          // must still turn the dots green and put the countdown on screen. Without this a hand edit showed
          // nothing at all until its second frame, while a discovered set showed "2 more frames to save" the
          // instant it was applied - the same moment reported two different ways (§4.2).
          if (wasValidated) ConfirmingFrames++;
          UpdateParamsState();
          if (wasValidated) ParamsDialog?.ShowConfirmingFrames(ConfirmingFrames, ConfirmFrames);
          else ParamsDialog?.Refresh(BuildDialogView());
        }
      });
    }




    //----------------------------------------------------------------------------------------------
    //                                            status
    //----------------------------------------------------------------------------------------------
    internal void UpdateTxStatus()
    {
      bool wasAbove = SatAboveHorizon;
      // the horizon is an instantaneous property, so read the elevation rather than search for a pass to test:
      // a search started at "now" is blind to the last seconds of the pass it is already inside (see
      // GetCurrentOrNextPass) and would report LOS ~10 s early, tearing the pipeline down before the pass ends.
      // this also keeps a 1-Hz tick from re-predicting a day of passes on the UI thread
      SatAboveHorizon = ctx.SdrPasses.ObserveSatellite(Satellite, DateTime.UtcNow)?.Elevation.Degrees > 0;
      // LOS ends a running search (§4.6a): no further burst can arrive, so the session must not be left
      // running with the progress line sitting on "waiting" until the operator closes the dialog
      if (!Terrestrial && !SatAboveHorizon && Discovery != null) StopDiscoveryAtLos();
      // LOS also ends the evidence (§4.10). The parameters and their green dots survive — they are still the
      // parameters in use and they still worked — but a frame from last week's pass plus one from this one is
      // not "two frames in a row with these parameters", so a Save left unclicked needs two fresh frames.
      // An override already saved is untouched: that is a database correction, not a per-pass finding.
      if (wasAbove && !SatAboveHorizon && ConfirmingFrames > 0)
      {
        ConfirmingFrames = 0;
        UpdateParamsState();
        ParamsDialog?.ShowConfirmingFrames(ConfirmingFrames, ConfirmFrames);
      }
      CreatDestroyPipeline();

      // §4: no parameter editing, no Discover and no Save-to-override for a transmitter the user did not
      // select, so the gear disappears while a sibling drives telemetry. To correct a wrong rank pick the
      // operator selects that telemetry transmitter, which re-adds the SSTV branch anyway (§2.2 row 1).
      // Nor is there anything to edit for Orbcomm, all its satellites send the same signal.
      CanEditParams = Sibling == null && !IsOrbcommDecodable();

      // terrestrial is no longer a refusal: with parameters it decodes like any other signal (§4.9), so
      // only the state before the operator has entered any is reported as such
      if (Terrestrial && SignalParams == null) SetStatus("terrestrial, signal parameters not set", TelemetryStatus.Error);
      else if (!IsDecodable()) SetStatus(DescribeUnsupported(), TelemetryStatus.Error);
      // an FM-only transmitter with no FM artefact unzipped into the installation folder reads as
      // unsupported, silently - the user installs it manually, there is no in-app prompt or download
      else if (IsFmDecodable() && !IsTelemetryDecodable() && !IsSstvDecodable() && !FmModelPresent)
        SetStatus(DescribeUnsupported(), TelemetryStatus.Error);
      else if (!Terrestrial && !SatAboveHorizon) SetStatus("satellite below horizon", TelemetryStatus.Normal);
      else SetStatus($"ready to decode{DescribeBranches()}", TelemetryStatus.Normal);
    }

    // Name what is actually unsupported about the SELECTED transmitter instead of blaming the telemetry
    // format for everything: a CW transmitter has no telemetry format to fail on, and an FM one usually only
    // lacks its speech model. The verdict covers the selection alone — a co-channel SSTV image, or an FM
    // transcript, may well be decoding while one of these is on the label.
    private string DescribeUnsupported()
    {
      return SignalParams?.Modulation switch
      {
        Modulation.CW => "CW decoding not supported",
        // reached only via the ladder's FM branch, i.e. the modulation is supported but the model is absent
        Modulation.FM => "FM decoding not supported",
        null => "signal parameters unknown",
        _ => "telemetry format not supported"
      };
    }

    // The branches that will run, named after the ladder has decided the selection is decodable at all —
    // "ready to decode: SSTV + GMSK 9k6 (USP)". Worth naming because with pairing the running branches are
    // no longer implied by the selected transmitter's own description.
    private string DescribeBranches()
    {
      var names = new List<string>();
      if (IsSstvBranchWanted()) names.Add("SSTV");
      if (TelemetrySource is { } source) names.Add(DescribeBranchParams(source.Params));
      // Imaging is a consumer of the telemetry frames, not a decoder of its own, and it is built on every
      // satellite whose framing has an assembler — 100-odd USP birds that have never sent a picture
      // included. Naming it there would be noise, so it is named only where the operator asked for it by
      // selecting the SSDV row and the parameters it resolved to would otherwise not mention it.
      if (IsSsdvDecodable() && IsImagingWanted()) names.Add("images");
      if (IsFmDecodable() && FmModelPresent) names.Add("FM speech");
      if (IsOrbcommDecodable()) names.Add("Orbcomm");
      return names.Count == 0 ? "" : ": " + string.Join(" + ", names);
    }

    // a telemetry branch in the DB's own spelling: "GMSK 9k6 (USP)"
    private static string DescribeBranchParams(SignalParams p)
    {
      double baud = p.ResolvedBaud ?? p.Baud;
      return $"{p.Modulation} {FormatBaudToken(baud)} ({p.Framing})";
    }

    // 9600 -> "9k6", 19200 -> "19k2", 1200 -> "1k2", 9600000 -> "9600k", 300 -> "300". Invariant on purpose:
    // the 'k' replaces the decimal point, so a culture that writes a comma must not leave one behind.
    private static string FormatBaudToken(double baud)
    {
      if (baud < 1000) return FormatTlmNumber(baud);
      string text = (baud / 1000).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture).Replace(".", "k");
      return text.Contains('k') ? text : text + "k";
    }

    private void SetStatus(string text, TelemetryStatus status)
    {
      Status = status;
      StatusText = text;
    }

    internal void ProcessSamples(DataEventArgs<Complex32> e)
    {
      lock (DecoderLock)
      {
        // the slicer moves the signal by the offset of the mode
        if (Decoder?.Orbcomm is { } orbcomm && ctx.Slicer is { } slicer) orbcomm.ExpectedHz = -slicer.GetModeoffset();
        Decoder?.StartProcessing(e);
      }
    }

    // waits for the samples that are coming in right now, after that the decoder gets no more of them
    // and may be disposed. It is disposed outside the lock, so that the SDR thread does not wait for it
    private TelemetryDecocder? DetachDecoder()
    {
      lock (DecoderLock)
      {
        var decoder = Decoder;
        Decoder = null;
        return decoder;
      }
    }



    //----------------------------------------------------------------------------------------------
    //                                      fm speech
    //----------------------------------------------------------------------------------------------
    // the SkyFM DLLs and sherpa model-pack files, manually unzipped by the user into the installation folder
    // (they are no longer part of the SkyRoof installer - see install\SkyRoof.iss)
    private static string FmModelDir => Path.Combine(AppContext.BaseDirectory, "ASR_models");

    // whether the FM speech model has been unzipped into place (all pack files present). Also false, rather
    // than throwing, when VE3NEA.SkyFM.dll itself is missing (the whole FM artefact was never installed).
    private static bool FmModelPresent
    {
      get
      {
        try { return SherpaModelPack.IsPresent(FmModelDir); }
        catch { return false; }
      }
    }

    // lazily load the single shared FM speech engine (~71 MB model, ~1.5 s the first time). Null when the
    // FM artefact (SkyFM DLLs and/or model files) was not unzipped into the installation folder, or fails to
    // load. Shared across transmitter changes so it loads at most once per session; disposed on panel close.
    private SherpaOnnxEngine? EnsureFmEngine()
    {
      if (FmSpeechEngine != null) return FmSpeechEngine;
      try
      {
        if (!FmModelPresent) return null;
        SherpaOnnxEngine.ModelDirectory = FmModelDir;
        FmSpeechEngine = SherpaOnnxEngine.Hotwords(int8: true, modelDir: FmModelDir);
        Log.Information("Loaded FM speech model from {Dir}", FmModelDir);
      }
      catch (Exception e)
      {
        Log.Error(e, "Failed to load FM speech model");
        FmSpeechEngine = null;
      }
      return FmSpeechEngine;
    }
  }
}
