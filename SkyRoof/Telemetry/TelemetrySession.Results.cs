using Serilog;
using SkyRoof.Satellites;
using VE3NEA;
using VE3NEA.Clock;
using VE3NEA.SkyFM;
using VE3NEA.SkySSTV;
using VE3NEA.SkyTlm.Audio;
using VE3NEA.SkyTlm.Core;
using VE3NEA.SkyTlm.Deframing;
using VE3NEA.SkyTlm.Imaging;
using VE3NEA.SkyTlm.Telemetry;

namespace SkyRoof
{
  // What has been received: frames, images, voice messages and speech. They are saved to the files and added to the tree
  internal partial class TelemetrySession
  {
    //----------------------------------------------------------------------------------------------
    //                                       treeview
    //----------------------------------------------------------------------------------------------
    private void LogReception(DecodeSnapshot snapshot, string name, int count = 1)
    {
      ctx.ReceptionMonitor.AddDecoded(snapshot.Satellite, snapshot.Transmitter, snapshot.Orbit, name, count);
    }

    private void AddFrame(Frame frame, DecodeSnapshot snapshot, FrameRouting routing)
    {
      var (passNode, txPassInfo) = EnsureCurrentPassNode(snapshot);

      // un-gray the pass entry once the first valid frame of the pass is decoded
      if (!txPassInfo.HasValidFrame)
      {
        txPassInfo.HasValidFrame = true;
        passNode.IsGrayed = false;
      }

      // a frame decoded with the current (overridden) pipeline confirms the demod override worked. Gated on the
      // current decoder's snapshot so a late frame from a pre-override pipeline (or a different transmitter)
      // can't confirm it. Turns the user-changed demod dots and the gear button green.
      if (ReferenceEquals(snapshot, CurrentDecode) && UserChangedFields.Count > 0 && !DemodValidated)
      {
        DemodValidated = true;
        UpdateParamsState();
      }

      var (addr, addrLen) = ExtractAddress(frame, snapshot);
      // the SSDV packet's own verdict, taken once here and used twice: it labels the tree leaf and it goes
      // into the detail text. Null on every frame that is not an SSDV packet, the whole raw-JPEG family
      // included, which is why it is not the thing that decides where the leaf is filed.
      var imageCheck = ImageAssemblerFactory.CheckImagePacket(
        snapshot.SignalParams, snapshot.Satellite?.norad_cat_id, frame);
      string nodeText = $"{ClockWidget.Stamp(DateTime.UtcNow, "HH:mm:ss")}  {frame.Length} bytes  {addr}" +
        DescribeFragmentOutcome(routing, imageCheck);
      var frameNode = new TelemetryNode(nodeText);
      string frameText = BuildFrameText(frame, snapshot, addr, addrLen, imageCheck);
      frameNode.Tag = frameText;
      txPassInfo.FrameCount++;
      if (frame.CrcValid != false) LogReception(snapshot, "frame");

      SaveFrameToFile(frame, addr, frameText, snapshot);

      // the pipeline may have locked a blind FSK burst's actual deviation/baud while decoding this frame — refresh
      // the tooltip (so it shows the values actually used) and the gear (which turns green on such a finding). only
      // for the currently selected transmitter's decoder, so a late frame from a previous transmitter can't overwrite it.
      if (ReferenceEquals(snapshot, CurrentDecode))
      {
        UpdateParamsTooltip();
        UpdateParamsState();
      }

      // An image or voice frame is filed under the picture or the message it belongs to rather than beside
      // it, which is what lets a pass of thousands of fragments read as a handful of lines. The parent is
      // the last one opened in this pass, not one looked up by id: a duplicate and a rejected fragment
      // carry no id anybody can trust, and the assemblers only ever fill one transfer at a time anyway.
      // A type-matching frame that arrives before any such node exists — the opening fragment of a picture
      // failing its CRC, say — falls back to the pass node, which is where it would have gone before.
      var parent = routing.ToImage ? txPassInfo.LastImageNode
        : routing.ToVoice ? txPassInfo.LastVoiceNode : null;
      if (parent != null) Tree.AddFragment(parent, frameNode);
      else Tree.AddLeaf(passNode, frameNode);
      UpdateContent(passNode);
    }

    /// <summary>The suffix that says what became of an image or voice fragment, empty for an ordinary frame.
    /// Every frame of the type is filed under the picture, so without this its children cannot be read
    /// against its "n of m fragments" label — the ones that changed nothing are the whole of the difference
    /// between the two counts, and they are indistinguishable from the rest by time and length alone.</summary>
    private static string DescribeFragmentOutcome(FrameRouting routing, ImagePacketCheck? check) => routing switch
    {
      // the packet's own CRC-32 failed, so it was read and thrown away. Off air this is the difference
      // between "the satellite sent no picture" and "none of its packets survived the pass".
      { ToImage: true } when check is { Ok: false } => "  CRC FAIL",
      // it parsed, and the assembler still took nothing from it: on the SSDV family, where the CRC has
      // already spoken, a duplicate is the only thing left that it can be.
      { ToImage: true, Accepted: false } when check != null => "  duplicate",
      // the raw-JPEG family, whose fragments carry no checksum. Here the same silence may be a duplicate,
      // an offset too far out to be believed, or a transfer that is not a picture at all — USP moves logs
      // and configs down the channel it moves images down. Nothing here can separate those, so the label
      // claims no more than it knows.
      { ToImage: true, Accepted: false } => "  not used",
      { ToVoice: true, Accepted: false } => "  duplicate",
      _ => ""
    };

    /// <summary>Returns the pass node this snapshot's content belongs to, and its info, creating the node
    /// when this is the first burst or frame of a new transmitter+orbit pass. New telemetry/SSTV pass nodes
    /// are grayed until their first valid frame/image; the FM speech path passes
    /// <paramref name="grayUntilContent"/> false because its node is only ever created once there is decoded
    /// content (§10.3, operator: never grayed). Callers must add their leaf under the node returned here
    /// rather than under the most recently touched one: with a co-channel pair they are not the same.</summary>
    private (TelemetryNode Node, TxPassInfo Info) EnsureCurrentPassNode(DecodeSnapshot snapshot, bool grayUntilContent = true)
    {
      int orbit = snapshot.Orbit;

      // A co-channel pair interleaves telemetry frames and SSTV images from TWO transmitters, so the match
      // runs over the last AND second-last top-level nodes instead of the current one alone — otherwise
      // every alternation between them spawns a node. Two is exactly enough for a pair, and an A -> B -> A
      // selection change still starts a fresh node the way it does today.
      int count = Tree.Nodes.Count;
      for (int i = count - 1; i >= Math.Max(0, count - 2); i--)
      {
        var node = Tree.Nodes[i];
        if (node.Tag is TxPassInfo info && info.IsSame(snapshot.Transmitter, orbit, snapshot.TerrestrialHz)) return (node, info);
      }

      string title = snapshot.Transmitter == null ? DescribeTerrestrial(snapshot.TerrestrialHz)
        : $"{snapshot.Transmitter.Satellite.name}  {snapshot.Transmitter.description}";
      var passNode = new TelemetryNode($"{ClockWidget.Stamp(DateTime.UtcNow, "yyyy-MM-dd HH:mm")} {title}");
      if (grayUntilContent) passNode.IsGrayed = true;
      var txPassInfo = new TxPassInfo(snapshot.Transmitter, orbit, snapshot.TerrestrialHz);
      txPassInfo.SignalParams = snapshot.SignalParams;
      passNode.Tag = txPassInfo;
      Tree.AddPass(passNode);

      return (passNode, txPassInfo);
    }

    // the header source/destination address and the byte length of the address field, so the caller can label the
    // frame and drop those bytes from the ASCII/HEX payload views. AX.25 G3RUH frames, and USP frames (which
    // encapsulate an AX.25 UI frame), both begin with an AX.25 callsign address field. ("", 0) when none parses.
    // GEOSCAN is included because its beacon frames also encapsulate an AX.25 UI frame at offset 0 (e.g.
    // "RS92S5 -> BEACON"); its other flavor is raw Geoscan telemetry, which Describe rejects on its own since
    // the first byte does not shift into a plausible callsign character.
    private static (string Addr, int AddrLen) ExtractAddress(Frame frame, DecodeSnapshot snapshot)
    {
      switch (snapshot.SignalParams.Framing)
      {
        case Framing.AX25G3RUH:
        case Framing.USP:
        case Framing.GEOSCAN:
          string? addr = Ax25Address.Describe(frame.Bytes);
          return string.IsNullOrEmpty(addr) ? ("", 0) : (addr, Ax25Address.AddressFieldLength(frame.Bytes));

        default:
          return ("", 0);
      }
    }

    private string BuildFrameText(Frame frame, DecodeSnapshot snapshot, string addr, int addrLen,
      ImagePacketCheck? imageCheck)
    {
      // telemetry section: the extracted address (when any) followed by the parsed telemetry fields (when a
      // format matches). Only emitted when there is something to show.
      string fields = "";
      var def = FormatFor(snapshot);
      if (def != null)
      {
        var record = TelemetryParser.Parse(def, frame.Bytes);
        if (record != null)
        {
          fields = string.Join("", record.Fields.Select(f => $"  {f.Name}: {f.Value}{(f.Units.Length > 0 ? " " + f.Units : "")}\n"));
          // a frame parsing into fields with the manual format override confirms it — turn its dot/gear green
          if (ReferenceEquals(def, FormatOverride) && record.Fields.Count > 0 && !FormatValidated)
          {
            FormatValidated = true;
            UpdateParamsState();
          }
        }
      }

      // a GEOSCAN frame carries a header we can name even when it is not telemetry: the sending satellite,
      // the message type, and, on an image frame, where its bytes belong in the picture. Empty for the AX.25
      // beacon flavor of the same downlink, which the address and the telemetry fields already describe.
      // AO-123's frames likewise: the TM short header (spacecraft, virtual channel, counters), then the SSDV
      // packet header on an image frame or the text of a callsign beacon. CCSDS is shared by many satellites
      // with other layouts, so this one is selected by NORAD ID.
      string geo = "";
      if (snapshot.SignalParams.Framing == Framing.GEOSCAN)
        geo = string.Join("", GeoscanHeader.Describe(frame.Bytes).Select(f => $"  {f.Name}: {f.Value}\n"));
      else if (snapshot.SignalParams.Framing == Framing.CCSDS && snapshot.Satellite?.norad_cat_id == Asrtu1Header.NoradId)
        geo = string.Join("", Asrtu1Header.Describe(frame.Bytes).Select(f => $"  {f.Name}: {f.Value}\n"));

      // an SSDV packet carries a CRC-32 and RS of its own, and the framings that carry it — HADES, AO-40
      // FEC — carry no frame CRC at all, so the "CRC:" line below reads "n/a" on precisely the frames whose
      // payload can be checked. Off air that is the difference between "no image because the satellite sent
      // none" and "no image because none of the packets survived the pass", which the frame list cannot show.
      string ssdvMeta = imageCheck switch
      {
        { Ok: true, CorrectedBytes: 0 } => "  SSDV packet: CRC OK\n",
        { Ok: true } check => $"  SSDV packet: CRC OK, {check.CorrectedBytes} RS corrections\n",
        { Ok: false } => "  SSDV packet: CRC FAIL\n",
        null => ""
      };

      string tlm = "";
      if (addr.Length > 0 || geo.Length > 0 || fields.Length > 0)
      {
        tlm = "PAYLOAD:\n";
        if (addr.Length > 0) tlm += $"  Address: {addr}\n";
        tlm += geo + fields + "\n";
      }

      // ASCII and HEX are shown over the payload only — any header address bytes are removed and the HEX
      // offsets renumbered from 0
      var payload = addrLen > 0 ? frame.Bytes.Skip(addrLen).ToArray() : frame.Bytes;

      string chars = new string(payload.Select(b => b >= 0x20 && b < 0x7f ? (char)b : '.').ToArray());
      string asc = "";
      for (int i = 0; i < chars.Length; i += 28)
        asc += "  " + chars.Substring(i, Math.Min(28, chars.Length - i)) + "\n";
      asc = "ASCII:\n" + asc + "\n";

      string hex = "";
      for (int i = 0; i < payload.Length; i += 8)
        hex += $"  {i:X3}  " + string.Join(" ", payload.Skip(i).Take(8).Select(b => b.ToString("X2"))) + "\n";
      hex = "HEX:\n" + hex + "\n";

      string meta = "META:\n" +
        $"  Bytes: {frame.Length}\n" +
        $"  CFO: {frame.CfoHz:F1} Hz\n" +
        $"  SNR: {frame.SnrDb:F1} dB\n" +
        $"  CRC: {frame.CrcValid switch { true => "OK", false => "FAIL", null => "n/a" }}\n" +
        ssdvMeta +
        $"  Corrections: {frame.CorrectedBits}\n" +
        $"  Erasures: {frame.ErasedBytes}\n\n" +
        DescribeSignalParamsMeta(snapshot);

      return tlm + asc + hex + meta;
    }

    // the telemetry format for a frame: the manual override (only for the current transmitter's decoder), else
    // the format resolved from the frame's satellite and framing. A late frame from a previous transmitter
    // falls back to that same resolution.
    private TelemetryDefinition? FormatFor(DecodeSnapshot snapshot)
    {
      if (FormatOverride != null && ReferenceEquals(snapshot, CurrentDecode)) return FormatOverride;
      return ResolveFormat(snapshot.Satellite?.norad_cat_id, snapshot.SignalParams.Framing);
    }

    // id of the shared Sputnix USP telemetry definition (usp.json), applied to any USP-framed signal.
    private const string UspFormatId = "usp";

    // resolve the telemetry definition for a satellite: an explicit NORAD mapping wins; otherwise a signal
    // decoded with USP framing gets the shared USP definition, since USP framing carries USP telemetry even
    // for satellites not listed in usp.json.
    private TelemetryDefinition? ResolveFormat(int? noradId, Framing framing)
    {
      return TelemetryRegistry?.ForNorad(noradId)
        ?? (framing == Framing.USP ? TelemetryRegistry?.ById(UspFormatId) : null);
    }

    internal string DescribePass(TxPassInfo info)
    {
      return info.Describe(DescribeSignalParamsOrUnknown(info.SignalParams));
    }




    //----------------------------------------------------------------------------------------------
    //                                      sstv images
    //----------------------------------------------------------------------------------------------
    // called on the decode worker thread (or on the UI thread when a disposed decoder flushes); the
    // finalized image is auto-saved here, before marshaling, so a pass ending with the panel closing
    // cannot lose it
    private void SstvImageHandler(SstvImageEvent evt, DecodeSnapshot snapshot, Dictionary<int, TelemetryNode> imageNodes)
    {
      // the finalized image is filtered once, here, with the auto-save filter from the settings, so the
      // picture on display and the picture on disk are the same one
      var rendering = evt.Image;
      string? filter = null;
      if (evt.Final) (rendering, filter) = TelemetryFiles.ApplySaveFilter(evt, ctx.Settings.Telemetry.SstvSaveFilter);

      string? savedPath = evt.Final && evt.ValidRows > 0 ? TelemetryFiles.SaveImageToFile(evt, rendering, snapshot) : null;
      BeginInvoke(() => ShowImage(evt, rendering, filter, snapshot, imageNodes, savedPath));
    }

    private void ShowImage(SstvImageEvent evt, RgbImage rendering, string? filter, DecodeSnapshot snapshot,
      Dictionary<int, TelemetryNode> imageNodes, string? savedPath)
    {
      var (passNode, txPassInfo) = EnsureCurrentPassNode(snapshot);

      bool isNew = !imageNodes.TryGetValue(evt.ImageId, out TelemetryNode? node);
      if (isNew)
      {
        node = new TelemetryNode();
        node.Tag = new SstvImageInfo(snapshot, evt);
        imageNodes[evt.ImageId] = node;
        txPassInfo.ImageCount++;
        Tree.AddLeaf(passNode, node);
      }

      // swap in the new reconstruction
      var info = (SstvImageInfo)node!.Tag!;
      info.Event = evt;
      // the new reconstruction is what is now on display; any filtered rendering described the previous one.
      // On the final event it is the auto-save rendering, until the operator filters it by hand.
      info.Rendering = rendering;
      info.Filter = filter;
      info.Bitmap = rendering.ToBitmapSource();
      if (savedPath != null) info.SavedPath = savedPath;
      node.Text = $"{ClockWidget.Stamp(info.FirstSeen, "HH:mm:ss")}  {evt.Mode}  {evt.ValidRows}/{evt.Image.Height} rows";

      // an accepted image train is real content: un-gray the pass entry the way a valid frame does
      if (!txPassInfo.HasValidFrame)
      {
        txPassInfo.HasValidFrame = true;
        passNode.IsGrayed = false;
      }

      if (!evt.Final) SetStatus("DECODING...", TelemetryStatus.Decoding);
      else if (evt.ValidRows > 0) LogReception(snapshot, "SSTV image");

      UpdateContent(node);
      UpdateContent(passNode);

      // last, so the tree and the picture are fully drawn before the modal report dialog can appear
      CheckSendAmsatReport(snapshot, evt);
    }

    // an SSTV image is being received from this satellite, offer to report it
    internal event Action<SatnogsDbSatellite>? ReportOffered;

    // ask once per pass, keyed the way LoggerInterface.CheckSendAmsatStatus keys its own prompt
    private (string SatName, int Orbit) LastAmsatReport = ("", 0);

    /// <summary>The first SSTV image of a pass is a confirmed reception, so offer the AMSAT status report the
    /// same way a logged QSO does (<c>LoggerInterface.CheckSendAmsatStatus</c>), with the satellite's SSTV
    /// entry preselected. Fires on the first decoded rows, NOT on image completion: an image runs the length
    /// of the transmission (~36 s for Robot 36), and waiting for it put the dialog half a minute behind the
    /// reception it is reporting. One decoded row is already the app's own test for real content — it is
    /// what un-grays the pass node — so the picture goes on rendering behind the dialog.</summary>
    private void CheckSendAmsatReport(DecodeSnapshot snapshot, SstvImageEvent evt)
    {
      if (evt.ValidRows == 0) return;

      var sat = snapshot.Satellite;
      if (sat == null || sat.AmsatEntries.Count == 0) return;
      // an unprompted dialog with no callsign to send the report under would only be a dead end
      if (string.IsNullOrEmpty(ctx.Settings.User.Call)) return;

      // the snapshot's orbit, not a fresh GetNextPass: that rolls to the next pass the moment this one ends,
      // which would make the decoder's own flush look like a new pass and raise a second dialog at LOS
      var info = (sat.name, snapshot.Orbit);
      if (info == LastAmsatReport) return;
      // set the guard BEFORE showing the dialog: its message loop keeps pumping, so the image events that
      // arrive while it is open re-enter here and would each open another one
      LastAmsatReport = info;

      ReportOffered?.Invoke(sat);
    }

    // The operator has filtered the image in the denoise dialog
    internal void SetRendering(SstvImageInfo info, RgbImage rendering, SstvDenoiseOptions options)
    {
      info.Rendering = rendering;
      info.Filter = TelemetryFiles.DescribeFilter(options);
      info.Bitmap = info.Rendering.ToBitmapSource();

      // the auto-saved PNG is the pass's record of this image, so it follows the display rather than
      // preserving a rendering the operator has just rejected
      if (info.SavedPath != null)
      {
        try { info.Rendering.SavePng(info.SavedPath); }
        catch (Exception ex) { Log.Error(ex, "Failed to re-save denoised SSTV image"); }
      }
    }




    //----------------------------------------------------------------------------------------------
    //                                      ssdv images
    //----------------------------------------------------------------------------------------------
    // called on the decode worker thread (or on the UI thread when a disposed decoder flushes); the
    // finalized image is auto-saved here, before marshaling, so a pass ending with the panel closing
    // cannot lose it. final says the assembler will send nothing further for this image — which is not the
    // same as the image being whole, and off air it usually is not.
    private void SsdvImageHandler(ImageProduct product, DecodeSnapshot snapshot, Dictionary<int, TelemetryNode> imageNodes, bool final)
    {
      var saved = final && TelemetryFiles.ShouldSaveImage(product) ? TelemetryFiles.SaveImageToFile(product, snapshot) : default;
      BeginInvoke(() => ShowSsdvImage(product, snapshot, imageNodes, saved, final));
    }

    // how often a filling-in image is re-decoded and put back on screen — see ShowSsdvImage
    private static readonly TimeSpan RenderInterval = TimeSpan.FromSeconds(1);

    private void ShowSsdvImage(ImageProduct product, DecodeSnapshot snapshot, Dictionary<int, TelemetryNode> imageNodes,
      SavedImage saved, bool final)
    {
      var (passNode, txPassInfo) = EnsureCurrentPassNode(snapshot);

      bool isNew = !imageNodes.TryGetValue(product.ImageId, out TelemetryNode? node);
      if (isNew)
      {
        node = new TelemetryNode();
        node.Tag = new SsdvImageInfo(snapshot, product);
        imageNodes[product.ImageId] = node;
        txPassInfo.ImageCount++;
        // added but not followed: a node created on its first fragment has nothing to show, and until
        // this capture the tree followed it anyway — which is how a good picture was replaced on screen
        // by a blank rectangle at the exact instant it was written to disk. See TrackNewNode below.
        Tree.AddLeaf(passNode, node, track: false);
        LogReception(snapshot, product.Text != null ? "text message" : "image");
        // from here on this pass's image fragments are filed under this node — see AddFrame. Set for the
        // SSDV and raw-JPEG families only: an SSTV image is built from audio and has no frames to adopt.
        txPassInfo.LastImageNode = node;
      }

      // take in the new reconstruction of this pass; RenderImage below swaps the picture on screen for it
      var info = (SsdvImageInfo)node!.Tag!;
      info.PassProduct = product;
      info.Final |= final;
      if (saved.JpegPath != null) info.SavedPath = saved.JpegPath;
      if (saved.SidecarPath != null) info.SidecarPath = saved.SidecarPath;
      // the tree label always counts what THIS pass heard, combined or not — it is the pass that the node
      // is a record of, and a label that changed under a toggle would make two nodes incomparable
      node.Text = product.Text != null
        ? $"{ClockWidget.Stamp(info.FirstSeen, "HH:mm:ss")}  Message {product.ImageId}"
        : $"{ClockWidget.Stamp(info.FirstSeen, "HH:mm:ss")}  Image {product.ImageId}  " +
          $"{product.FragmentsReceived}/{product.FragmentsExpected} fragments";

      // Coalesce the decodes. A Geoscan pass delivers around nine fragments a second and every one of
      // them used to cost a full 800x600 JPEG decode on the UI thread. One picture a second is as fast
      // as a filling-in image can be read, and the final reconstruction is rendered whatever the clock
      // says, so nothing is ever left showing a stale picture.
      if (final || DateTime.UtcNow - info.LastRendered >= RenderInterval)
      {
        info.LastRendered = DateTime.UtcNow;
        // combining stays live: the archived fragments are already cached, so the merge is redone with
        // the fragments that just arrived and the combined picture fills in during the pass like any
        // other. It is inside the gate because it costs more than the decode does — a raw-JPEG merge
        // rewrites every fragment of every reception — and there is no point merging what is not shown.
        if (info.Combined) TelemetryFiles.Recombine(info);
        // and the unrepaired rebuild goes stale on the same fragments, so it fills in live beside them
        if (!info.Repaired) TelemetryFiles.RebuildUnrepaired(info);
        RenderImage(info);
      }

      // now that it has been rendered, offer it the selection — once, and only if there is something to
      // see. A picture joined mid-transfer and an ASCII slide both reach here with no bitmap; the slide
      // has its text instead, and the mid-transfer run has nothing until a later pass fills in its head.
      if (!info.Tracked && (info.Bitmap != null || product.Text != null))
      {
        info.Tracked = true;
        Tree.TrackNewNode(node);
      }

      // an accepted image fragment is real content: un-gray the pass entry the way a valid frame does
      if (!txPassInfo.HasValidFrame)
      {
        txPassInfo.HasValidFrame = true;
        passNode.IsGrayed = false;
      }

      if (!final) SetStatus("DECODING...", TelemetryStatus.Decoding);

      UpdateContent(node);
      UpdateContent(passNode);
    }

    // Re-render the node's currently displayed reconstruction — this pass's, or the combined one —. A JPEG the OS decoder refuses, which the first fragments of an image legitimately can be, leaves the previous rendering on
    // screen rather than blanking it.
    // That rule is for a picture filling in, where the next arrival can only improve what is on screen. It
    // is wrong when the reconstruction being shown is swapped for a different one, because then a refused
    // JPEG is the answer rather than a hiccup: turning Combine off on an image whose own pass never carried
    // a file header left the combined picture on screen, beside the text saying there was no picture. Such
    // a caller passes keepOnFailure: false and gets the empty pane that this pass alone actually has.
    private static void RenderImage(SsdvImageInfo info, bool keepOnFailure = true)
    {
      var bitmap = TelemetryImages.DecodeJpeg(info.Product.Jpeg);
      if (bitmap != null || !keepOnFailure) info.Bitmap = bitmap;
    }

    internal void ToggleCombined(SsdvImageInfo info)
    {
      if (info.Combined) info.Combined = false;
      else
      {
        if (!TelemetryFiles.CanCombine(info)) return;
        info.Combined = true;
        TelemetryFiles.Recombine(info);
      }

      // the unrepaired rebuild is of the receptions now on display, so it is stale the moment that set
      // changes — exactly as MergedProduct is
      if (!info.Repaired) TelemetryFiles.RebuildUnrepaired(info);

      RenderImage(info, keepOnFailure: false);
    }

    // The escape hatch for a resync the walker got wrong (B6): the repair is automatic and has no tunable,
    // so what the operator judges is the result rather than any parameter, and the switch is a plain
    // checkable item rather than a dialog. The auto-saved .jpg follows the display the way
    // the PNG in SetRendering does, so the file on disk stays the picture that was accepted.
    internal void ToggleRepaired(SsdvImageInfo info)
    {
      info.Repaired = !info.Repaired;
      if (!info.Repaired)
      {
        TelemetryFiles.RebuildUnrepaired(info);
        // nothing came of the rebuild, so there is no unrepaired picture to switch to. Put the switch back
        // rather than leave the repaired one on screen under an unchecked menu item.
        if (info.UnrepairedProduct == null) info.Repaired = true;
      }

      RenderImage(info, keepOnFailure: false);
      TelemetryFiles.ResaveImage(info);
    }




    //----------------------------------------------------------------------------------------------
    //                                      codec2 voice
    //----------------------------------------------------------------------------------------------
    // called on the decode worker thread (or on the UI thread when a disposed decoder flushes); the
    // finalized message is auto-saved here, before marshaling, so a pass ending with the panel closing
    // cannot lose it. final says the assembler will send nothing further for this message.
    private void VoiceMessageHandler(VoiceProduct product, DecodeSnapshot snapshot,
      Dictionary<int, TelemetryNode> voiceNodes, bool final)
    {
      string? savedPath = final && TelemetryFiles.ShouldSaveVoice(product) ? TelemetryFiles.SaveVoiceToFile(product, snapshot) : null;
      BeginInvoke(() => ShowVoiceMessage(product, snapshot, voiceNodes, savedPath, final));
    }

    private void ShowVoiceMessage(VoiceProduct product, DecodeSnapshot snapshot,
      Dictionary<int, TelemetryNode> voiceNodes, string? savedPath, bool final)
    {
      var (passNode, txPassInfo) = EnsureCurrentPassNode(snapshot);

      bool isNew = !voiceNodes.TryGetValue(product.FirstNumber, out TelemetryNode? node);
      if (isNew)
      {
        node = new TelemetryNode();
        node.Tag = new VoiceMessageInfo(snapshot, product);
        voiceNodes[product.FirstNumber] = node;
        LogReception(snapshot, "voice message");
        Tree.AddLeaf(passNode, node);
        // from here on this pass's voice sub-frames are filed under this node — see AddFrame
        txPassInfo.LastVoiceNode = node;
      }

      var info = (VoiceMessageInfo)node!.Tag!;
      info.Product = product;
      info.Final |= final;
      if (savedPath != null) info.SavedPath = savedPath;
      // no "of N": nothing on air says how long a message is, so the label counts what arrived and how long
      // the reconstruction plays, and claims nothing more
      node.Text = $"{ClockWidget.Stamp(info.FirstSeen, "HH:mm:ss")}  Voice  " +
        $"{product.SubFramesReceived} sub-frames, {product.DurationSeconds:0.0} s";

      // an accepted sub-frame is real content: un-gray the pass entry the way a valid frame does
      if (!txPassInfo.HasValidFrame)
      {
        txPassInfo.HasValidFrame = true;
        passNode.IsGrayed = false;
      }

      if (!final) SetStatus("DECODING...", TelemetryStatus.Decoding);

      UpdateContent(node);
      UpdateContent(passNode);
    }




    //----------------------------------------------------------------------------------------------
    //                                          fm speech
    //----------------------------------------------------------------------------------------------
    // a transcript line closed (decode worker thread): capture its 16 kHz audio now, while the decoder still
    // holds the pass voice (§10.4 click-to-play), then marshal the completed line to the UI
    private void FmLineCompletedHandler(SkySpeechDecoder fm, FmTranscriptLine line, FmTranscriptInfo info)
    {
      float[] audio = fm.GetAudio(line.StartSeconds, line.EndSeconds);
      var entry = new FmLineEntry(line.Text, line.StartSeconds, audio);
      BeginInvoke(() => AddFmLine(entry, info));
    }

    private void AddFmLine(FmLineEntry entry, FmTranscriptInfo info)
    {
      EnsureFmLeaf(info);
      info.Lines.Add(entry);
      info.Pending = null;   // the open line just closed into this completed entry
      UpdateContent(info.Node!);
    }

    private void UpdateFmPending(FmTranscriptLine pending, FmTranscriptInfo info)
    {
      EnsureFmLeaf(info);
      info.Pending = pending;
      UpdateContent(info.Node!);
    }

    // create the pass node and the single "FM Speech" leaf on the first decoded content (§10.3). The FM pass
    // node is never grayed (operator decision) — it exists only once there is content
    private void EnsureFmLeaf(FmTranscriptInfo info)
    {
      var (passNode, txPassInfo) = EnsureCurrentPassNode(info.Snapshot, grayUntilContent: false);
      if (info.Node == null)
      {
        info.Node = new TelemetryNode("FM Speech") { Tag = info };
        Tree.AddLeaf(passNode, info.Node);
      }
      txPassInfo.HasValidFrame = true;
      SetStatus("DECODING...", TelemetryStatus.Decoding);
    }




    //----------------------------------------------------------------------------------------------
    //                                           orbcomm
    //----------------------------------------------------------------------------------------------
    // called when the decoder is disposed. The report is saved here, not in the call that is posted: at the end of the
    // session nothing posted is executed anymore. The packets do not go to the KISS clients nor to SatNOGS, they
    // include the private messages of the subscribers
    private void OrbcommCompletedHandler(OrbcommReport report, OrbcommInfo info)
    {
      info.Report = report;
      info.Final = true;
      CheckOrbcommPosition(info);
      SaveToFile(info.Snapshot, $"Orbcomm: {report.PacketCount} packets", info.Describe());
      BeginInvoke(() => ShowOrbcomm(report, info, true));
    }

    private void ShowOrbcomm(OrbcommReport report, OrbcommInfo info, bool final)
    {
      // an update that was posted before the decoder was disposed
      if (info.Final && !final) return;

      var (passNode, txPassInfo) = EnsureCurrentPassNode(info.Snapshot);
      if (info.Node == null)
      {
        info.Node = new TelemetryNode { Tag = info };
        Tree.AddLeaf(passNode, info.Node);
      }
      txPassInfo.HasValidFrame = true;
      passNode.IsGrayed = false;

      // the same transmitter may be selected more than once during the pass, each time with a new decoder
      txPassInfo.FrameCount += report.PacketCount - info.CountedPackets;
      LogReception(info.Snapshot, "Orbcomm packet", report.PacketCount - info.CountedPackets);
      info.CountedPackets = report.PacketCount;
      if (double.IsNaN(txPassInfo.MaxSnrDb) || report.SnrDb > txPassInfo.MaxSnrDb) txPassInfo.MaxSnrDb = report.SnrDb;

      info.Report = report;
      CheckOrbcommPosition(info);
      info.Node.Text = $"{ClockWidget.Stamp(report.StartUtc, "HH:mm:ss")}  Orbcomm  {report.PacketCount} packets";
      if (!final) SetStatus("DECODING...", TelemetryStatus.Decoding);

      UpdateContent(info.Node);
      UpdateContent(passNode);
    }

    // The satellite tells where it is. That shows how good the orbital elements are, and which of the satellites
    // is being received: several of them use the same frequencies
    private void CheckOrbcommPosition(OrbcommInfo info)
    {
      const double maxErrorKm = 200;

      if (info.Report.Ephemeris is not { } ephemeris || ephemeris == info.CheckedEphemeris) return;
      info.CheckedEphemeris = ephemeris;
      info.PositionCheck = "";

      double? distance = DistanceFrom(ephemeris, info.Snapshot.Satellite);
      if (distance == null) return;
      info.PositionCheck = $"  Distance from the orbital elements: {distance:F0} km\n";
      if (distance <= maxErrorKm) return;

      var other = ctx.SatnogsDb.Satellites.Where(SignalParamsResolver.IsOrbcommSatellite)
        .Select(sat => (Name: sat.name, Distance: DistanceFrom(ephemeris, sat) ?? double.MaxValue)).MinBy(sat => sat.Distance);
      info.PositionCheck += "  This is another satellite" + (other.Distance <= maxErrorKm ? $": {other.Name}\n" : "\n");
    }

    private static double? DistanceFrom(OrbcommEphemeris ephemeris, SatnogsDbSatellite? satellite)
    {
      if (satellite?.Tle == null) return null;
      var position = satellite.Tracker.Predict(ephemeris.Utc);
      return position == null ? null
        : ephemeris.DistanceTo(position.Latitude.Degrees, position.Longitude.Degrees, position.Altitude);
    }




    //----------------------------------------------------------------------------------------------
    //                                         save to file
    //----------------------------------------------------------------------------------------------
    // mirror everything shown in the tree to the file: the date and time, satellite, transmitter
    // and frame length in the header, the frame address (if any), then the frame detail shown in the
    // right pane
    private void SaveFrameToFile(Frame frame, string addr, string frameText, DecodeSnapshot snapshot)
    {
      SaveToFile(snapshot, $"Frame: {frame.Length} bytes" + (addr.Length > 0 ? $"  Addr: {addr}" : ""), frameText);
    }

    private void SaveToFile(DecodeSnapshot snapshot, string title, string text)
    {
      if (!ctx.Settings.Telemetry.ArchiveToFile) return;

      FrameLogger ??= TelemetryFiles.CreateFrameLogger();

      string identity = snapshot.Transmitter == null ? DescribeTerrestrial(snapshot.TerrestrialHz)
        : $"Sat: {snapshot.Transmitter.Satellite.name}  Tx: \"{snapshot.Transmitter.description}\"  Uuid: {snapshot.Transmitter.uuid}";
      FrameLogger.Information("{Header}\n{Body}", $"{identity}  {title}", text);
    }

  }
}
