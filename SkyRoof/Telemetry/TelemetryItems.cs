using System.Text;
using System.Windows.Media.Imaging;
using VE3NEA.Clock;
using VE3NEA.SkyFM;
using VE3NEA.SkySSTV;
using VE3NEA.SkyTlm.Audio;
using VE3NEA.SkyTlm.Core;
using VE3NEA.SkyTlm.Imaging;

namespace SkyRoof
{
  // What the nodes of the telemetry tree stand for: a pass, an image, a voice message, a speech transcript.
  // A decoded frame is just the text that describes it.

  // Identity of the transmitter a decoder was built for, captured when the pipeline is created and bound to
  // that pipeline's event handlers. Frames surface on the decode worker thread, possibly after the user has
  // switched to a different transmitter; carrying the snapshot with the frame keeps it attributed to the
  // transmitter that actually produced it instead of to whatever is selected when the frame arrives.
  internal sealed class DecodeSnapshot
  {
    internal readonly SatnogsDbSatellite? Satellite;
    internal readonly SatnogsDbTransmitter? Transmitter;
    internal readonly SignalParams SignalParams;
    // The orbit the decoder was built in, captured here rather than re-queried when an event arrives.
    // GetNextPass returns the first pass starting from *now*, so it rolls to the NEXT orbit the instant the
    // current pass ends — and the events that arrive at exactly that moment are the decoder's own flush.
    // Re-deriving the orbit there files them under a pass that has not happened yet.
    internal readonly int Orbit;
    // the tuned frequency a terrestrial decode is identified by (§4.9); zero when Transmitter is set
    internal readonly double TerrestrialHz;

    internal DecodeSnapshot(SatnogsDbSatellite? satellite, SatnogsDbTransmitter? transmitter, SignalParams signalParams, int orbit,
      double terrestrialHz = 0)
    {
      Satellite = satellite;
      Transmitter = transmitter;
      SignalParams = signalParams;
      Orbit = orbit;
      TerrestrialHz = terrestrialHz;
    }
  }

  // The two kinds of image a tree leaf can hold: an SSTV frame-by-frame reconstruction and an SSDV /
  // raw-JPEG one. They share only the three places that do not care which they are looking at — the
  // right-hand pane, the image context menu and the tree selection handler — so the interface is what
  // those need and nothing more. Everything about how the two arrive, and how they are written to disk,
  // differs.
  internal interface IImageNodeInfo
  {
    BitmapSource? Bitmap { get; }
    // The transfer read as text, when it is text rather than a picture — the Geoscan playlist
    // interleaves photographs with one-fragment ASCII slides. Such a node has no bitmap and never
    // will, so it is shown as text instead of as an empty picture box. Null for everything else.
    string? Text { get; }
    string? SavedPath { get; }
    string Describe();
    // "Save Image As...": the dialog's filter and suggested name, and the write itself. SSTV saves the
    // rendered pixels as PNG; an SSDV image saves the received JPEG file verbatim.
    string SaveFilter { get; }
    string SaveFileName { get; }
    void SaveAs(string path);
    // whether there is anything to write. False grays "Save As..." rather than letting it produce an
    // empty file, which is what an SSDV transfer whose file header never arrived has to offer.
    bool CanSave { get; }
  }

  // one progressively-built SSTV image: the tree node's Tag, updated in place as ImageUpdated events
  // re-render lines, finalized (and auto-saved) on ImageCompleted
  internal sealed class SstvImageInfo : IImageNodeInfo
  {
    internal readonly DecodeSnapshot Snapshot;
    internal readonly DateTime FirstSeen = DateTime.UtcNow;
    internal SstvImageEvent Event;
    public BitmapSource? Bitmap { get; set; }
    // SSTV is always a picture: there is no text-carrying flavour of it
    public string? Text => null;
    public string? SavedPath { get; set; }

    // The picture currently on display, which is the decoder's own image until the denoise dialog
    // replaces it. Everything that shows, copies or writes the image reads this rather than
    // Event.Image, so "Save Image As..." writes what the operator is looking at (denoise plan §8).
    // Reset whenever a new event arrives, because a filtered rendering describes the reconstruction
    // it was computed from and not the one that just replaced it.
    internal RgbImage Rendering;

    // how Rendering was produced, for the info pane; null while it is the unfiltered reconstruction
    internal string? Filter;

    internal SstvImageInfo(DecodeSnapshot snapshot, SstvImageEvent evt)
    {
      Snapshot = snapshot;
      Event = evt;
      Rendering = evt.Image;
    }

    public string Describe()
    {
      return
        $"Sat: {Snapshot.Transmitter?.Satellite?.name ?? "Unknown"}\r\n" +
        $"Tx: {Snapshot.Transmitter?.description}\r\n" +
        $"Mode: {Event.Mode}\r\n" +
        $"VIS: {(Event.FromVis ? "decoded" : "not decoded, mode from sync cadence")}\r\n" +
        $"Rows: {Event.ValidRows} of {Event.Image.Height}\r\n" +
        $"Status: {(Event.Final ? "complete" : "receiving...")}\r\n" +
        (Filter != null ? $"Filter: {Filter}\r\n" : "") +
        (SavedPath != null ? $"Saved: {SavedPath}\r\n" : "");
    }

    public string SaveFilter => "PNG Image|*.png";
    // saved file names stay in local time whatever the clock widget shows, see NameMatches
    public string SaveFileName => $"{FirstSeen.ToLocalTime():yyyyMMdd_HHmmss}_{Event.Mode}.png";
    public void SaveAs(string path) => Rendering.SavePng(path);
    // a node exists only once the decoder has a reconstruction, so there is always a picture to write
    public bool CanSave => true;
  }

  // one progressively-built SSDV / raw-JPEG image: the tree node's Tag, updated in place as fragments
  // arrive, finalized (and auto-saved) when the assembler announces that nothing further is coming.
  // SkyTlm hands out JPEG bytes rather than pixels — that is what keeps System.Drawing out of the
  // library — so the decoding to a Bitmap happens here, in the app.
  internal sealed class SsdvImageInfo : IImageNodeInfo
  {
    internal readonly DecodeSnapshot Snapshot;
    internal readonly DateTime FirstSeen = DateTime.UtcNow;
    // what this pass heard, and nothing else. It is what the tree label counts and what is written to
    // disk, so the sidecar stays a record of one reception rather than a record of a merge.
    internal ImageProduct PassProduct;
    // the same picture rebuilt from this pass plus the archived receptions in Archived, or null when
    // the operator has not asked for that. Recomputed as fragments arrive, so it keeps filling in live.
    internal ImageProduct? MergedProduct;
    // the displayed reconstruction rebuilt with the entropy repair switched off, or null when the
    // operator has not asked for that. A third product rather than a flag on the other two, because the
    // repair happens inside emission: the unrepaired picture can only be produced by building it again
    // from the fragments, and it therefore goes stale exactly where MergedProduct does.
    internal ImageProduct? UnrepairedProduct;
    // earlier receptions of this picture, read out of their sidecars and cached on the first combine so
    // that re-merging on every arriving fragment costs no disk
    internal List<ArchivedPass>? Archived;
    // whether the merged reconstruction is the one on display. Everything that shows or saves the image
    // reads Product, so this one flag is the whole toggle.
    internal bool Combined;
    // whether the entropy repair's answer is the one on display. On by default, because the repair is
    // automatic and runs inside emission — this is the escape hatch for a wrong resync, not an opt-in.
    internal bool Repaired = true;
    // the assembler has announced this image as over. Not the same as Product.Complete: a pass that ends
    // mid-image finalizes what arrived, which off air is the normal case rather than the exception.
    internal bool Final;
    // when the picture on screen was last decoded, so the renders can be coalesced — see ShowSsdvImage
    internal DateTime LastRendered;
    // whether this node has ever had something to show, and so has been offered the tree selection
    internal bool Tracked;
    public BitmapSource? Bitmap { get; set; }
    public string? Text => Product.Text;
    // the auto-saved .jpg, or null when this reception had no picture to write. "Open in Viewer" and
    // the Saved: line both key off it, so both stay silent rather than pointing at a file that is not
    // a picture — which is how the 2026-09-13 header-loss defect reached the operator.
    public string? SavedPath { get; set; }
    // the auto-saved .json, which is written whenever there are fragments to archive and so can be
    // present with no SavedPath beside it. Kept rather than derived from SavedPath by extension for
    // exactly that reason — see FindArchivedPasses, which has to know its own sidecar.
    internal string? SidecarPath;

    internal SsdvImageInfo(DecodeSnapshot snapshot, ImageProduct product)
    {
      Snapshot = snapshot;
      PassProduct = product;
    }

    /// <summary>The repaired reconstruction: the merge when combining is on, this pass's otherwise.
    /// Toggling off is exact rather than approximate — the pass product was never altered.
    /// <para>Kept apart from <see cref="Product"/> because the repair switch has to be judged against
    /// what the repair found, which the unrepaired product by definition does not carry.</para></summary>
    internal ImageProduct RepairedProduct => Combined && MergedProduct != null ? MergedProduct : PassProduct;

    /// <summary>The reconstruction currently on display. The unrepaired rebuild wins when the operator
    /// has asked for it, and a rebuild that yielded nothing falls back to the repaired picture rather
    /// than to an empty pane — the same rule MergedProduct follows.</summary>
    internal ImageProduct Product => !Repaired && UnrepairedProduct != null ? UnrepairedProduct : RepairedProduct;

    public string Describe()
    {
      // a text transfer has no geometry, no gap boundary and nothing to render, so none of the lines
      // below say anything about it. The content is the point, and it is short enough to just show.
      if (Product.Text != null)
        return
          $"Sat: {Snapshot.Transmitter?.Satellite?.name ?? "Unknown"}\r\n" +
          $"Tx: {Snapshot.Transmitter?.description}\r\n" +
          $"Message: {Product.ImageId}\r\n" +
          (Product.Source != null ? $"Source: {Product.Source}\r\n" : "") +
          $"\r\n{Product.Text}\r\n";

      return
        $"Sat: {Snapshot.Transmitter?.Satellite?.name ?? "Unknown"}\r\n" +
        $"Tx: {Snapshot.Transmitter?.description}\r\n" +
        $"Image: {Product.ImageId}\r\n" +
        (Product.Source != null ? $"Source: {Product.Source}\r\n" : "") +
        $"Size: {Product.Width} x {Product.Height}\r\n" +
        // the fragment counts are shown as two lines rather than one merged number: what this pass
        // heard is a fact about the reception, and what the combination adds is a fact about the
        // archive, and an operator judging the pass needs to see them apart.
        $"Fragments: {PassProduct.FragmentsReceived} of {PassProduct.FragmentsExpected}\r\n" +
        (Combined && MergedProduct != null
          ? $"Combined: {MergedProduct.FragmentsReceived} of {MergedProduct.FragmentsExpected}" +
            $" (with {Archived!.Count} earlier {(Archived.Count == 1 ? "pass" : "passes")})\r\n"
          : "") +
        // only the raw-JPEG family has such a boundary: one lost fragment desynchronizes the entropy
        // stream and everything past it is noise, so the operator has to be told where truth stops.
        // -1 means the concept does not apply, which is SSDV, where a lost packet costs its own MCUs
        // and nothing else.
        (Product.FirstGapOffset >= 0 ? $"Intact to: {Product.FirstGapOffset} bytes\r\n" : "") +
        // what the entropy repair recovered past that boundary, which is the whole reason the boundary
        // is no longer where the picture stops being useful
        DescribeRepair(Product.Repair) +
        $"Status: {(Product.Complete ? "complete" : Final ? "incomplete" : "receiving...")}\r\n" +
        (SavedPath != null ? $"Saved: {SavedPath}\r\n" : "") +
        // saying which of the two files was written, because they are two decisions. A reception whose
        // JPEG header did not arrive has nothing a decoder could open, and the fragments are still
        // worth keeping — the next pass over this picture is what turns them into one.
        (SavedPath == null && SidecarPath != null
          ? $"No picture: the file header did not arrive.\r\nFragments archived: {SidecarPath}\r\n"
          : "");
    }

    /// <summary>
    /// What the entropy repair made of this reception, or nothing at all when it did not run — a
    /// complete file, a progressive one, an SSDV picture, or the repair switched off. Runs are reported
    /// separately from the total because they are different facts: a run is a piece of the scan put back
    /// where the encoder wrote it, and a declined run is one whose MCU count is known exactly and whose
    /// position is not, which is a refusal rather than a failure and is worth saying out loud.
    /// </summary>
    private static string DescribeRepair(JpegRepair? repair)
    {
      if (repair == null) return "";

      string counts = repair.PlacedMcus.Count == 2
        ? $"{repair.PlacedMcus[0]} and {repair.PlacedMcus[1]}"
        : string.Join(", ", repair.PlacedMcus);

      string placed = repair.PlacedMcus.Count switch
      {
        0 => "nothing placed",
        1 => $"1 run placed ({counts} MCUs)",
        _ => $"{repair.PlacedMcus.Count} runs placed ({counts} MCUs)"
      };

      return $"Repair: {repair.Gaps} {(repair.Gaps == 1 ? "gap" : "gaps")}, {placed}" +
        (repair.DeclinedRuns > 0 ? $", {repair.DeclinedRuns} declined" : "") +
        $" — {repair.RecoveredMcus} of {repair.McuCount} MCUs recovered\r\n";
    }

    public string SaveFilter => Product.Text != null ? "Text File|*.txt" : "JPEG Image|*.jpg";
    // saved file names stay in local time whatever the clock widget shows, see NameMatches
    public string SaveFileName =>
      $"{FirstSeen.ToLocalTime():yyyyMMdd_HHmmss}_{Product.ImageId}{(Product.Text != null ? ".txt" : ".jpg")}";
    // nothing to write when the reconstruction on display has no picture and no text: the emitter
    // returns no bytes at all for a transfer whose header did not arrive, and a zero-byte .jpg on disk
    // is worse than a grayed menu item. Reads Product, so it follows the Combine toggle.
    public bool CanSave => Product.Text != null || Product.Jpeg.Length > 0;
    public void SaveAs(string path)
    {
      if (Product.Text != null) File.WriteAllText(path, Product.Text);
      else File.WriteAllBytes(path, Product.Jpeg);
    }
  }

  // One received codec2 voice message: the tree node's Tag, updated in place as sub-frames arrive and
  // finalized (and auto-saved) when the assembler announces the message is over. Deliberately NOT an
  // IImageNodeInfo: that interface is built around a Bitmap and a picture pane, and a voice node has
  // neither — what it shares with the images is the shape of the lifecycle, not the presentation.
  internal sealed class VoiceMessageInfo
  {
    internal readonly DecodeSnapshot Snapshot;
    internal readonly DateTime FirstSeen = DateTime.UtcNow;
    internal VoiceProduct Product;
    // the assembler will send nothing further for this message. Off air the normal case is a message the
    // pass ended in the middle of, so this is not the same as having heard the whole thing — and unlike
    // an image there is no way to know how much was missed, because nothing on air says how long a
    // message is.
    internal bool Final;
    internal string? SavedPath;

    internal VoiceMessageInfo(DecodeSnapshot snapshot, VoiceProduct product)
    {
      Snapshot = snapshot;
      Product = product;
    }

    internal string Describe()
    {
      return
        $"Sat: {Snapshot.Transmitter?.Satellite?.name ?? "Unknown"}\r\n" +
        $"Tx: {Snapshot.Transmitter?.description}\r\n" +
        $"Duration: {Product.DurationSeconds:0.0} s\r\n" +
        // "of N" is deliberately absent: N is the span of what arrived, not the length of what was sent,
        // and presenting it as a denominator would claim knowledge the downlink does not carry.
        $"Sub-frames: {Product.SubFramesReceived} received, {Product.SubFramesExpected} spanned\r\n" +
        $"Numbered: {Product.FirstNumber}..{Product.LastNumber}\r\n" +
        $"Gaps: {(Product.Complete ? "none" : $"{Product.SubFramesExpected - Product.SubFramesReceived} sub-frames, played as silence")}\r\n" +
        $"Status: {(Final ? "complete" : "receiving...")}\r\n" +
        (SavedPath != null ? $"Saved: {SavedPath}\r\n" : "") +
        "\r\nClick here to play.";
    }

    // saved file names stay in local time whatever the clock widget shows, see NameMatches
    internal string SaveFileName =>
      $"{FirstSeen.ToLocalTime():yyyyMMdd_HHmmss}_{Snapshot.Satellite?.name ?? "Unknown"}_voice.wav";
  }

  // one FM-speech transcript, the Tag of the single "FM Speech" leaf node (§10.3): the pass's decoded
  // lines appended in place, plus the in-progress open line. Each completed line carries the 16 kHz audio
  // fragment that produced it (captured on the decode thread while the decoder is alive) so click-to-play
  // works independently of the decoder's lifetime (§10.4).
  internal sealed class FmTranscriptInfo
  {
    internal readonly DecodeSnapshot Snapshot;
    // retained even after the decoder that produced it is disposed (its accumulated audio buffer isn't
    // freed by Dispose), so the still-open line's audio can be fetched on demand at click time
    internal readonly SkySpeechDecoder Engine;
    internal readonly int SampleRate;
    internal TelemetryNode? Node;
    internal readonly List<FmLineEntry> Lines = new();
    internal FmTranscriptLine? Pending;
    // char-range → audio map for the rendered text, rebuilt on each render (completed lines only)
    internal readonly List<(int Start, int End, FmLineEntry Line)> Spans = new();
    // char-range of the in-progress line's text, rebuilt on each render; null when no line is open
    internal (int Start, int End)? PendingSpan;

    internal FmTranscriptInfo(DecodeSnapshot snapshot, SkySpeechDecoder engine, int sampleRate)
    {
      Snapshot = snapshot;
      Engine = engine;
      SampleRate = sampleRate;
    }
  }

  // one completed transcript line: the display text, its time since decode start (for the MM:SS column),
  // and the true-peak-normalized 16 kHz audio fragment that produced it
  internal sealed class FmLineEntry
  {
    internal readonly string Text;
    internal readonly double StartSeconds;
    internal readonly float[] Audio;
    internal FmLineEntry(string text, double startSeconds, float[] audio)
    {
      Text = text;
      StartSeconds = startSeconds;
      Audio = audio;
    }
  }

  /// <summary>What an Orbcomm satellite has sent during the pass: the tree node's Tag. The satellite sends 50 packets
  /// a second, so they are summed up in one leaf</summary>
  internal sealed class OrbcommInfo(DecodeSnapshot snapshot)
  {
    internal readonly DecodeSnapshot Snapshot = snapshot;
    internal TelemetryNode? Node;
    internal OrbcommReport Report = new();
    internal bool Final;
    // how many packets are already in the total of the pass
    internal int CountedPackets;
    // the comparison of the last ephemeris with the orbital elements
    internal OrbcommEphemeris? CheckedEphemeris;
    internal string PositionCheck = "";

    private double PacketsTotal => Report.PacketCount + Report.BadCount;

    internal string Describe()
    {
      var text = new StringBuilder();
      text.Append($"Sat: {Snapshot.Transmitter?.Satellite?.name ?? "Unknown"}\n");
      text.Append($"Tx: {Snapshot.Transmitter?.description}\n");
      text.Append($"First packet: {ClockWidget.Stamp(Report.StartUtc, "yyyy-MM-dd HH:mm:ss")}\n");
      text.Append($"Last packet: {ClockWidget.Stamp(Report.LastUtc, "yyyy-MM-dd HH:mm:ss")}\n");
      text.Append($"Status: {(Final ? "complete" : "receiving...")}\n\n");

      text.Append("SIGNAL:\n");
      text.Append($"  SNR: {Report.SnrDb:F1} dB, best {Report.BestSnrDb:F1} dB\n");
      if (Report.Channel is int channel) text.Append($"  Channel: {OrbcommPacket.DownlinkChannelToMHz(channel):F4} MHz\n");
      text.Append($"  Frequency error: {Report.OffsetHz:+0;-0;0} Hz\n");
      text.Append($"  Packets: {Report.PacketCount}, repaired {Report.RepairedCount}, lost {Report.BadCount}");
      text.Append($" ({100 * Report.BadCount / Math.Max(1, PacketsTotal):F1}%)\n\n");

      if (Report.SpacecraftId != null || Report.Ephemeris != null) text.Append("SATELLITE:\n");
      if (Report.SpacecraftId is int id) text.Append($"  Spacecraft ID: {id}\n");
      if (Report.Ephemeris is { } ephemeris)
      {
        var (latitude, longitude, altitude) = ephemeris.ToGeodetic();
        text.Append($"  Time: {ephemeris.Utc:yyyy-MM-dd HH:mm:ss} UTC\n");
        text.Append($"  Latitude: {Math.Abs(latitude):F2}\u00B0 {(latitude < 0 ? "S" : "N")}\n");
        text.Append($"  Longitude: {Math.Abs(longitude):F2}\u00B0 {(longitude < 0 ? "W" : "E")}\n");
        text.Append($"  Altitude: {altitude:F1} km\n");
        text.Append($"  Speed: {ephemeris.Speed / 1000:F2} km/s\n");
        text.Append(PositionCheck);
      }
      if (Report.SpacecraftId != null || Report.Ephemeris != null) text.Append('\n');

      if (Report.DownlinkChannels.Count > 0)
      {
        text.Append("DOWNLINK CHANNELS, MHz:\n");
        foreach (var channels in Report.DownlinkChannels.Select(OrbcommPacket.DownlinkChannelToMHz).Order().Chunk(4))
          text.Append($"  {string.Join("  ", channels.Select(mhz => $"{mhz:F4}"))}\n");
        text.Append('\n');
      }

      text.Append("PACKETS:\n");
      int other = 0;
      foreach (var (type, count) in Report.PacketCounts.OrderBy(p => p.Key))
        if (Enum.IsDefined(type)) text.Append($"  {DescribeType(type)}: {count}\n");
        else other += count;
      if (other > 0) text.Append($"  Other: {other}\n");
      return text.ToString();
    }

    private static string DescribeType(OrbcommPacketType type) => type switch
    {
      OrbcommPacketType.Message => "Message parts (content not shown)",
      OrbcommPacketType.UplinkChannels => "Uplink channels",
      OrbcommPacketType.DownlinkChannels => "Downlink channels",
      _ => type.ToString()
    };
  }

  /// <summary>Where one decoded frame's tree leaf belongs, and whether the assembler kept it. Both
  /// questions can only be answered on the decode thread — the type tests read the live assemblers, and
  /// the accept flag is what their <c>Push</c> calls set as they run — so the answer travels to the UI
  /// thread with the frame rather than being worked out again there.</summary>
  internal readonly record struct FrameRouting(bool ToImage, bool ToVoice, bool Accepted);

  /// <summary>The one-frame scratch the assembler subscriptions write and the frame handler reads the
  /// moment <c>Push</c> returns. A plain cell is enough: one decoder pushes one frame at a time, on one
  /// thread, and the events fire synchronously inside the call. It lives in the subscription closure
  /// rather than in a field so that a disposed decoder's flush can never write where the next decoder's
  /// frame handler reads — the same reason the node maps live there.</summary>
  internal sealed class PushOutcome { internal bool Accepted; }

  internal class TxPassInfo
  {
    internal DateTime StartTime = DateTime.UtcNow;
    internal SatnogsDbTransmitter? Transmitter;
    internal int Orbit;
    // the tuned frequency this terrestrial pass node is keyed on (§4.9); zero when Transmitter is set
    internal double TerrestrialHz;
    internal SignalParams? SignalParams;
    internal int BurstCount = 0;
    internal int FrameCount = 0;
    internal int ImageCount = 0;
    internal double MaxSnrDb = double.NaN;
    internal bool HasValidFrame = false;
    // The picture and the voice message this pass's fragments are filed under: the last one opened, which
    // is the one the assemblers are filling — both are single-transfer-at-a-time by construction, so the
    // last node opened and the transfer in progress are the same thing. Kept here rather than found by
    // walking the pass node's children, which on a pass of thousands of frames would cost a scan each.
    // Null until the pass's first picture or message, and fragments arriving before that stay at pass level.
    internal TelemetryNode? LastImageNode;
    internal TelemetryNode? LastVoiceNode;

    internal TxPassInfo(SatnogsDbTransmitter? transmitter, int orbit, double terrestrialHz = 0)
    {
      Transmitter = transmitter;
      Orbit = orbit;
      TerrestrialHz = terrestrialHz;
    }

    // terrestrial has neither uuid nor orbit to match on, so its pass node is keyed on the tuned
    // frequency: a dial move starts a new node, and a satellite pass never matches a terrestrial one (§4.9)
    internal bool IsSame(SatnogsDbTransmitter? transmitter, int orbit, double terrestrialHz)
    {
      if (Transmitter == null || transmitter == null)
        return Transmitter == null && transmitter == null && TerrestrialHz == terrestrialHz;
      return Transmitter.uuid == transmitter.uuid && Orbit == orbit;
    }

    internal string Describe(string paramsText)
    {
      // terrestrial names no satellite, transmitter, uuid or orbit - the tuned frequency is all of it (§4.9)
      string identity = Transmitter == null
        ? $"{TelemetrySession.DescribeTerrestrial(TerrestrialHz)}\n"
        : $"Sat: {Transmitter.Satellite?.name ?? "Unknown"}\n" +
          $"Tx: {Transmitter.description}\n" +
          $"Norad: {Transmitter.Satellite?.norad_cat_id}\n" +
          $"Uuid: {Transmitter.uuid}\n" +
          $"Orbit: {Orbit}\n";
      return
        $"Start: {ClockWidget.Stamp(StartTime, "yyyy-MM-dd HH:mm:ss")}\n" +
        identity +
        "\n" +
        $"Bursts: {BurstCount}\n" +
        $"Frames: {FrameCount}\n" +
        $"Images: {ImageCount}\n" +
        (double.IsNaN(MaxSnrDb) ? "" : $"Max. SNR: {MaxSnrDb:F1} dB\n") +
        "\n" +
        $"{paramsText}";
    }
  }

  /// <summary>What actually reached the disk for one finalized image. The <c>.jpg</c> and the
  /// <c>.json</c> stopped being one decision on 2026-09-13: a reception whose JPEG header was lost has
  /// no picture to write — three such images were auto-saved as unopenable <c>.jpg</c> files that day —
  /// but its fragments are exactly what a later pass merges against, so the sidecar still goes out.
  /// Either path may be null; both null means nothing was written.</summary>
  internal readonly record struct SavedImage(string? JpegPath, string? SidecarPath);

  // one earlier reception of the same picture, read back from the sidecar that recorded it
  internal sealed record ArchivedPass(string Path, DateTime Utc, IReadOnlyList<ImageFragment> Fragments);
}
