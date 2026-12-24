using System.Globalization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Serilog;
using VE3NEA;
using VE3NEA.SkySSTV;
using VE3NEA.SkyTlm.Audio;
using VE3NEA.SkyTlm.Imaging;
using VE3NEA.SkyTlm.Imaging.RawJpeg;
using VE3NEA.SkyTlm.Imaging.Ssdv;

namespace SkyRoof
{
  // The files written by the telemetry decoder in the user data folder: images, voice messages and frames.
  // The images are also read back, to combine several receptions of the same picture.
  internal static class TelemetryFiles
  {
    //----------------------------------------------------------------------------------------------
    //                                         sstv images
    //----------------------------------------------------------------------------------------------
    // The finalized picture with the auto-save filter applied, and its description for the info pane.
    // evt.Image has already been through the decode-time Wiener (D15), so Wiener returns it as is, with no
    // description, as before this setting existed; None and NLM start from the raw reconstruction in
    // evt.Planes, NLM with the library default parameters. Without planes there is nothing to re-filter.
    internal static (RgbImage Image, string? Filter) ApplySaveFilter(SstvImageEvent evt, SstvSaveFilter filter)
    {
      if (evt.Planes is not { } planes || filter == SstvSaveFilter.Wiener) return (evt.Image, null);

      try
      {
        var options = new SstvDenoiseOptions
        {
          Method = filter == SstvSaveFilter.None ? SstvDenoiseMethod.None : SstvDenoiseMethod.Nlm
        };
        var image = options.Method == SstvDenoiseMethod.None ? planes.ToRgb() : planes.Denoise(options).ToRgb();
        return (image, DescribeFilter(options));
      }
      catch (Exception e)
      {
        Log.Error(e, "Failed to filter SSTV image for auto-save");
        return (evt.Image, null);
      }
    }

    // None is reported rather than left blank, because it is not the same picture the node started with: the
    // decode path applies the Wiener by default (D15), so choosing None strips a filter rather than leaving
    // the image alone.
    internal static string DescribeFilter(SstvDenoiseOptions o)
    {
      if (o.Method == SstvDenoiseMethod.None) return "none (raw reconstruction)";

      string gate = o.SkipNoiseOnlyBands ? ", skipping noise-only bands" : "";
      return o.Method == SstvDenoiseMethod.Wiener
        ? $"Wiener {o.WienerWindowW}x{o.WienerWindowH}{gate}"
        : $"NLM strength {o.NlmSig:0.00}, patch {o.NlmPatchWing}" +
          $"{(o.NlmTwoPass ? ", two-pass" : "")}{gate}";
    }

    /// <summary>Auto-save the finalized image as PNG + JSON metadata sidecar under the user data folder.
    /// <paramref name="rendering"/> is the picture with the auto-save filter applied, see ApplySaveFilter.</summary>
    internal static string? SaveImageToFile(SstvImageEvent evt, RgbImage rendering, DecodeSnapshot snapshot)
    {
      try
      {
        string folder = Path.Combine(Utils.GetUserDataFolder(), "SstvImages");
        string sat = string.Concat((snapshot.Satellite?.name ?? "Unknown").Split(Path.GetInvalidFileNameChars()));
        string path = Path.Combine(folder, $"{DateTime.Now:yyyyMMdd_HHmmss}_{sat}_{evt.Mode}_{evt.ImageId}.png");
        rendering.SavePng(path);

        var meta = new
        {
          Utc = DateTime.UtcNow,
          Satellite = snapshot.Satellite?.name,
          Norad = snapshot.Satellite?.norad_cat_id,
          Transmitter = snapshot.Transmitter?.description,
          TransmitterUuid = snapshot.Transmitter?.uuid,
          Mode = evt.Mode.ToString(),
          evt.FromVis,
          evt.ValidRows,
          evt.Image.Width,
          evt.Image.Height
        };
        File.WriteAllText(Path.ChangeExtension(path, ".json"), JsonConvert.SerializeObject(meta, Formatting.Indented));
        return path;
      }
      catch (Exception e)
      {
        Log.Error(e, "Failed to save SSTV image");
        return null;
      }
    }




    //----------------------------------------------------------------------------------------------
    //                                         ssdv images
    //----------------------------------------------------------------------------------------------
    // fragments an image must carry before it is written to disk — see ShouldSaveImage for why two is
    // the right number and why a coverage fraction is deliberately not used
    internal const int MinFragmentsToSave = 2;

    /// <summary>Whether a finalized image is worth writing to disk. Deliberately harder to satisfy than
    /// showing it is: a stray tree node costs nothing and goes away with the session, but a file in
    /// <c>SsdvImages\</c> is durable clutter. Two conditions:
    /// <list type="bullet">
    /// <item><b>More than one fragment.</b> A false positive is a single misread frame. Two of them
    /// landing in the same image — each having passed the deframer's CRC/RS, each parsing as an image
    /// fragment, and both carrying the same image identity — is not a coincidence that happens; if it
    /// has happened, the image is real. So this is the whole test, and one fragment is the only thing
    /// it rejects.</item>
    /// <item>The reconstruction has a <b>geometry</b>. Free on SSDV, which carries width and height in
    /// every packet header; for the raw-JPEG family it comes from walking the file's own markers, so a
    /// picture built from a fragment at an arbitrary offset has neither an SOI nor a frame header and
    /// reports 0 x 0. That is the check that guards the front end with no off-air validation, USP's.</item>
    /// </list>
    /// A <b>coverage fraction is deliberately not used.</b> It does not catch the case it looks like it
    /// should — a lone raw-JPEG fragment reports 1 of 1 expected, i.e. 100%, because the expected count
    /// is derived from the span actually written — and it withholds real images: the off-air
    /// <c>hades-sa_img225_tailonly</c>, whose first nine packets were lost, is 6 of 15.
    /// <para>An image that fails these is still shown and still savable by hand from the image context
    /// menu. Only the automatic write is withheld.</para>
    /// <para>The fragment count drops to <b>one</b> where the fragments carry their own CRC, which is
    /// what <see cref="ImageProduct.FragmentFormat"/> reports. The two-fragment rule exists to reject a
    /// single misread frame, and a CRC-32 already does that far better than a coincidence argument can —
    /// a false accept is a 1-in-4-billion event. Such a fragment is also worth keeping for its own sake:
    /// it is archived in the sidecar and can complete this picture on a later pass, which a fragment
    /// thrown away cannot. It does <b>not</b> drop for the raw-JPEG format, whose fragments are
    /// re-identifiable but carry no checksum, so the coincidence argument is all there is there.</para>
    /// <para>The <b>geometry</b> test is likewise dropped for that format, and only for it. A run that
    /// joined a transfer after its head went past has no frame header and reports 0 x 0 — 282 fragments
    /// of the 2026-09-12/13 Geoscan capture arrived that way — and those fragments are exactly what a
    /// later pass needs to finish the picture. Withholding them makes the archive unable to do the one
    /// thing it is for. USP, which is what the geometry test was written to guard because its front end
    /// has no off-air validation, hands out no fragments and so keeps the test.</para></summary>
    internal static bool ShouldSaveImage(ImageProduct product)
    {
      bool rawJpeg = product.FragmentFormat == RawJpegMerge.Format;

      // something has to reach the disk: a picture to write, or fragments to archive. Until 2026-09-13
      // this read "no picture, nothing saved", which threw the fragments away with it — and the
      // receptions that emit no picture, the ones whose header was lost, are precisely the ones whose
      // fragments a later pass needs. SaveImageToFile decides which of the two files it writes.
      if (product.Jpeg.Length == 0 && (product.FragmentFormat == null || product.Fragments.Count == 0))
        return false;

      int floor = product.FragmentFormat != null && !rawJpeg ? 1 : MinFragmentsToSave;

      return product.FragmentsReceived >= floor
        && (rawJpeg || product.Width > 0 && product.Height > 0);
    }

    /// <summary>Auto-save the finalized image as JPEG + JSON metadata sidecar under the user data folder,
    /// beside the SSTV images. The bytes are written verbatim — they already are a JPEG file, gaps filled
    /// and EOI in place, whatever fraction of the image arrived.
    /// <para>Where the fragments carry their own CRC the sidecar also holds them, base64'd, which is what
    /// lets a later pass of the same picture be combined with this one. They are the fragments of
    /// <b>this</b> reception only, never of a combination — a sidecar that recorded a merge would be
    /// re-merged next time, and the archive would slowly stop meaning anything.</para></summary>
    internal static SavedImage SaveImageToFile(ImageProduct product, DecodeSnapshot snapshot)
    {
      try
      {
        string folder = Path.Combine(Utils.GetUserDataFolder(), "SsdvImages");
        Directory.CreateDirectory(folder);
        string sat = string.Concat((snapshot.Satellite?.name ?? "Unknown").Split(Path.GetInvalidFileNameChars()));
        string path = Path.Combine(folder, $"{DateTime.Now:yyyyMMdd_HHmmss}_{sat}_{product.ImageId}.jpg");
        // only when there is a picture: emission withholds one whose JPEG header was lost, and writing
        // those bytes anyway is what put three files that open in no decoder into this folder
        string? jpegPath = null;
        if (product.Jpeg.Length > 0)
        {
          File.WriteAllBytes(path, product.Jpeg);
          jpegPath = path;
        }

        var meta = new
        {
          Utc = DateTime.UtcNow,
          Satellite = snapshot.Satellite?.name,
          Norad = snapshot.Satellite?.norad_cat_id,
          Transmitter = snapshot.Transmitter?.description,
          TransmitterUuid = snapshot.Transmitter?.uuid,
          product.ImageId,
          product.Source,
          product.Width,
          product.Height,
          product.FragmentsReceived,
          product.FragmentsExpected,
          product.FirstGapOffset,
          product.Complete
        };
        var json = JObject.FromObject(meta);
        if (product.FragmentFormat != null) WriteFragments(json, product);
        // the sidecar goes out either way — it is the record of the reception, and when there is no
        // picture it is the only thing worth keeping
        string sidecarPath = Path.ChangeExtension(path, ".json")!;
        File.WriteAllText(sidecarPath, json.ToString(Formatting.Indented));
        return new SavedImage(jpegPath, sidecarPath);
      }
      catch (Exception e)
      {
        Log.Error(e, "Failed to save the received image");
        return default;
      }
    }

    // Rewrite the auto-saved .jpg with the reconstruction now on display. The sidecar is not rewritten: it
    // records the fragments this pass heard, which no switch on screen changes.
    internal static void ResaveImage(SsdvImageInfo info)
    {
      if (info.SavedPath == null || info.Product.Jpeg.Length == 0) return;

      try { File.WriteAllBytes(info.SavedPath, info.Product.Jpeg); }
      catch (Exception ex) { Log.Error(ex, "Failed to re-save the received image"); }
    }




    //----------------------------------------------------------------------------------------------
    //                                         codec2 voice
    //----------------------------------------------------------------------------------------------
    /// <summary>Whether a finalized message is worth writing to disk. The SSDV rule cannot be reused: there
    /// its two-fragment floor rests on each fragment having passed a CRC-32, so two of them agreeing on an
    /// image identity is not a coincidence that happens. <b>Voice frames carry no checksum at all</b> — no
    /// CRC, no FEC — so the only evidence a message is real is that several frames of exactly the right
    /// shape turned up close together, each numbered where the previous left off. Three is where that stops
    /// being explicable by chance, and it costs nothing real: a message the satellite actually sent runs 20
    /// to 37 sub-frames.
    /// <para>A rejected message is still shown in the tree and still playable. Only the automatic write is
    /// withheld, on the same principle as images: a stray node goes away with the session, a file in
    /// <c>Codec2Voice\</c> does not.</para></summary>
    internal static bool ShouldSaveVoice(VoiceProduct product)
    {
      return product.SubFramesReceived >= MinSubFramesToSave && product.Wav.Length > 0;
    }

    internal const int MinSubFramesToSave = 3;

    /// <summary>Auto-save the finalized message as WAV + JSON metadata sidecar under the user data folder,
    /// beside the SSTV and SSDV images. The bytes are written verbatim — they already are a playable file,
    /// gaps filled with silence, whatever fraction of the message arrived.</summary>
    internal static string? SaveVoiceToFile(VoiceProduct product, DecodeSnapshot snapshot)
    {
      try
      {
        string folder = Path.Combine(Utils.GetUserDataFolder(), "Codec2Voice");
        Directory.CreateDirectory(folder);
        string sat = string.Concat((snapshot.Satellite?.name ?? "Unknown").Split(Path.GetInvalidFileNameChars()));
        string path = Path.Combine(folder, $"{DateTime.Now:yyyyMMdd_HHmmss}_{sat}_voice.wav");
        File.WriteAllBytes(path, product.Wav);

        var meta = new
        {
          Utc = DateTime.UtcNow,
          Satellite = snapshot.Satellite?.name,
          Norad = snapshot.Satellite?.norad_cat_id,
          Transmitter = snapshot.Transmitter?.description,
          TransmitterUuid = snapshot.Transmitter?.uuid,
          product.DurationSeconds,
          product.SampleRate,
          product.FirstNumber,
          product.LastNumber,
          product.SubFramesReceived,
          product.SubFramesExpected,
          product.Complete
        };
        File.WriteAllText(Path.ChangeExtension(path, ".json"),
          JObject.FromObject(meta).ToString(Formatting.Indented));
        return path;
      }
      catch (Exception e)
      {
        Log.Error(e, "Failed to save the received voice message");
        return null;
      }
    }




    //----------------------------------------------------------------------------------------------
    //                                 combine with previous passes
    //----------------------------------------------------------------------------------------------
    // Layout version of the archived fragments in a sidecar. A reader checks it and skips a file it does
    // not recognize, so a future change of format leaves old pictures readable by old builds and new ones
    // ignored by them, rather than misread by either.
    internal const int SidecarFormat = 1;

    // How far back the archive is searched for earlier receptions of the picture on screen. The limit is
    // not a performance measure — it is the only defence there is against an SSDV image ID being reused.
    // The ID is 8 bits and satellites cycle it freely (HADES-SA sent 237, 238 and 239 twice within 92
    // minutes on 2026-08-03), so this bounds how far a wrong match can reach back, and no further.
    internal static readonly TimeSpan CombineWindow = TimeSpan.FromDays(30);

    // Append this reception's fragments to its sidecar, base64'd, one object each so that a file can be
    // read by eye and a truncated one is visibly truncated. The correction count travels with the bytes
    // because it cannot be recovered from them: they are already repaired, and re-parsing reports them
    // clean. It is what ranks two copies of one fragment when the picture is rebuilt.
    internal static void WriteFragments(JObject json, ImageProduct product)
    {
      json["Format"] = SidecarFormat;
      json["Variant"] = product.FragmentFormat;
      json["Packets"] = new JArray(product.Fragments.Select(f => new JObject
      {
        ["Id"] = f.Id,
        ["Corrected"] = f.CorrectedBytes,
        ["Data"] = Convert.ToBase64String(f.Bytes)
      }));
    }

    // Whether this image can be combined with anything, and the cue to have the candidates ready if it
    // can. An empty result is deliberately not cached: two passes of the same satellite in one session is
    // the case this feature exists for, so a sidecar written half an hour from now must be able to enable
    // an item that was grayed when the menu was last opened.
    internal static bool CanCombine(SsdvImageInfo info)
    {
      if (info.PassProduct.FragmentFormat == null) return false;
      if (info.Archived == null || info.Archived.Count == 0) info.Archived = FindArchivedPasses(info);
      return info.Archived.Count > 0;
    }

    /// <summary>Earlier receptions of the picture on screen, newest first. The auto-saved file names carry
    /// everything the search needs to reject a file — <c>20260803_034123_HADES-SA_238.json</c> is a date,
    /// a satellite and an image ID — so the folder is filtered by name and only the few survivors are
    /// opened, which keeps the cost of a menu opening a directory listing however long the archive
    /// grows.</summary>
    internal static List<ArchivedPass> FindArchivedPasses(SsdvImageInfo info)
    {
      var found = new List<ArchivedPass>();
      string folder = Path.Combine(Utils.GetUserDataFolder(), "SsdvImages");
      if (!Directory.Exists(folder)) return found;

      // this node's own sidecar is not an earlier pass; it is this one, written at finalization. Read
      // from SidecarPath rather than derived from SavedPath: since the two writes split, a reception can
      // have archived its fragments without having written a picture to hang the name off.
      string ownSidecar = info.SidecarPath ?? "";
      DateTime oldest = DateTime.Now - CombineWindow;

      try
      {
        foreach (string file in Directory.EnumerateFiles(folder, "*.json"))
        {
          if (string.Equals(file, ownSidecar, StringComparison.OrdinalIgnoreCase)) continue;
          if (!NameMatches(Path.GetFileNameWithoutExtension(file), info.PassProduct.ImageId, oldest)) continue;

          var pass = ReadArchivedPass(file, info);
          if (pass != null) found.Add(pass);
        }
      }
      catch (Exception e)
      {
        Log.Error(e, "Failed to search for earlier receptions of an image");
      }

      // newest first, which is the order the merge resolves ties in: of two equally clean copies of one
      // fragment the more recent reception is the likelier to be the same picture
      found.Sort((a, b) => b.Utc.CompareTo(a.Utc));
      return found;
    }

    // The date and image ID a saved file name carries, tested without opening it. The stamp is local time,
    // as DateTime.Now wrote it.
    internal static bool NameMatches(string name, int imageId, DateTime oldest)
    {
      const string StampFormat = "yyyyMMdd_HHmmss";
      if (name.Length < StampFormat.Length) return false;

      int at = name.LastIndexOf('_');
      if (at < 0 || !int.TryParse(name.AsSpan(at + 1), out int id) || id != imageId) return false;

      return DateTime.TryParseExact(name.AsSpan(0, StampFormat.Length), StampFormat,
        CultureInfo.InvariantCulture, DateTimeStyles.None, out var stamp) && stamp >= oldest;
    }

    // One sidecar read back, or null when it is not an earlier reception of this picture after all: a
    // layout this build does not know, a different satellite, a different packet format, or no fragments
    // recorded at all (every sidecar written before this feature, and every one for a family whose
    // fragments cannot be verified on their own). A malformed file is skipped rather than fatal — the
    // archive is a folder the operator can edit, and one bad file must not cost the others.
    internal static ArchivedPass? ReadArchivedPass(string file, SsdvImageInfo info)
    {
      try
      {
        var json = JObject.Parse(File.ReadAllText(file));
        if ((int?)json["Format"] != SidecarFormat) return null;
        if ((string?)json["Variant"] != info.PassProduct.FragmentFormat) return null;
        // A different satellite is normally a different picture, and for SSDV that is the end of it. The
        // Geoscan fleet is the exception: it transmits one shared playlist, and Geoscan-4 and Geoscan-5
        // sent the byte-identical file for every fnum they had in common on 2026-09-12/13. So a sibling's
        // sidecar is let through and RawJpegMerge validates it on the bytes — a reception that disagrees
        // anywhere it overlaps is dropped whole. If the playlist ever diverges that check fires on its
        // own, which is why there is no version negotiation here and no list of which birds match.
        if ((int?)json["Norad"] != info.Snapshot.Satellite?.norad_cat_id
            && info.PassProduct.FragmentFormat != RawJpegMerge.Format) return null;
        if (json["Packets"] is not JArray packets || packets.Count == 0) return null;

        var fragments = new List<ImageFragment>(packets.Count);
        foreach (var p in packets)
          fragments.Add(new ImageFragment(
            (int)p["Id"]!, Convert.FromBase64String((string)p["Data"]!), (int)p["Corrected"]!));

        return new ArchivedPass(file, (DateTime?)json["Utc"] ?? DateTime.MinValue, fragments);
      }
      catch (Exception e)
      {
        Log.Debug(e, "Skipped an unreadable image sidecar: {File}", file);
        return null;
      }
    }

    // Rebuild the combined reconstruction from this pass and the cached archived ones. The pass goes first
    // so that of two equally clean copies of a fragment the one just received is kept. A merge that yields
    // nothing leaves MergedProduct null, which shows this pass's picture rather than an empty one.
    internal static void Recombine(SsdvImageInfo info)
    {
      var receptions = new List<IReadOnlyList<ImageFragment>> { info.PassProduct.Fragments };
      foreach (var pass in info.Archived!) receptions.Add(pass.Fragments);

      string? format = info.PassProduct.FragmentFormat;
      // The raw-JPEG merge needs the image ID and the sender handed to it: an SSDV packet repeats both
      // in every header, a raw-JPEG fragment is a byte range and repeats neither.
      info.MergedProduct = format == RawJpegMerge.Format
        ? RawJpegMerge.Build(receptions, format, info.PassProduct.ImageId, info.PassProduct.Source)
        : SsdvMerge.Build(receptions, format, info.PassProduct.Source);
    }

    // Rebuild the displayed reconstruction with the entropy repair switched off, from the same receptions
    // the repaired one was built from. There is no second copy to go back to and there deliberately is not
    // one: the repair happens during emission, and the fragments are the record, so either answer can be
    // produced from them at any time. Null for any family the raw-JPEG merge does not read, which is every
    // family the repair never ran on anyway.
    internal static void RebuildUnrepaired(SsdvImageInfo info)
    {
      var receptions = new List<IReadOnlyList<ImageFragment>> { info.PassProduct.Fragments };
      if (info.Combined && info.Archived != null)
        foreach (var pass in info.Archived) receptions.Add(pass.Fragments);

      info.UnrepairedProduct = RawJpegMerge.Build(receptions, info.PassProduct.FragmentFormat,
        info.PassProduct.ImageId, info.PassProduct.Source, repair: false);
    }




    //----------------------------------------------------------------------------------------------
    //                                        decoded frames
    //----------------------------------------------------------------------------------------------
    internal static ILogger CreateFrameLogger()
    {
      string fileName = Path.Combine(Utils.GetUserDataFolder(), "TelemetryDecodes", "frames_.txt");
      // both zones, so that a decode can be matched against the UTC-stamped system log and
      // against the local-time file names of the images saved from the same pass
      return new LoggerConfiguration()
        .Enrich.With<UtcTimeEnricher>()
        .WriteTo.File(fileName,
          rollingInterval: RollingInterval.Day,
          outputTemplate: "{Utc:yyyy-MM-dd HH:mm:ss}Z  ({Timestamp:HH:mm:ss} LT)  {Message:lj}{NewLine}",
          shared: true)
        .CreateLogger();
    }
  }
}
