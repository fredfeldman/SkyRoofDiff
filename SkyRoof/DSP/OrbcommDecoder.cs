using MathNet.Numerics;

namespace SkyRoof
{
  /// <summary>What has been received from an Orbcomm satellite so far. The decoder makes a new one for each update</summary>
  public record OrbcommReport
  {
    public DateTime StartUtc { get; init; }
    public DateTime LastUtc { get; init; }
    public IReadOnlyDictionary<OrbcommPacketType, int> PacketCounts { get; init; } = new Dictionary<OrbcommPacketType, int>();
    public int PacketCount { get; init; }
    public int RepairedCount { get; init; }
    public int BadCount { get; init; }
    // at the last packet, and the highest one
    public double SnrDb { get; init; }
    public double BestSnrDb { get; init; } = double.NegativeInfinity;
    public double OffsetHz { get; init; }

    public int? SpacecraftId { get; init; }
    // the channel being received
    public int? Channel { get; init; }
    // the channel numbers, in the order in which the satellite lists them
    public IReadOnlyList<int> DownlinkChannels { get; init; } = [];
    public OrbcommEphemeris? Ephemeris { get; init; }
  }




  /// <summary>
  /// Receives the Orbcomm subscriber downlink and keeps the account of its packets.
  /// <para>The messages of the subscribers are private correspondence. They are counted, and their content is
  /// dropped right here, so that it is neither shown nor saved anywhere.</para>
  /// </summary>
  public class OrbcommDecoder
  {
    private const int SAMPLES_PER_REPORT = SdrConst.AUDIO_SAMPLING_RATE / 2;

    private readonly OrbcommDemodulator Demodulator = new();
    private readonly OrbcommDeframer Deframer = new();
    private readonly Dictionary<OrbcommPacketType, int> PacketCounts = new();
    private readonly SortedDictionary<int, int[]> DownlinkParts = new();
    private OrbcommReport Report = new();
    private DateTime BlockUtc;
    private bool Changed;
    private int SampleCount;

    /// <summary>Where the carrier is expected in the input</summary>
    public double ExpectedHz { get => Demodulator.ExpectedHz; set => Demodulator.ExpectedHz = value; }

    /// <summary>There is something new in the report, sent twice a second at most</summary>
    public event Action<OrbcommReport>? ReportUpdated;
    /// <summary>The reception is over. Sent only if something has been received</summary>
    public event Action<OrbcommReport>? ReportCompleted;

    public OrbcommDecoder()
    {
      Demodulator.BitReceived += Deframer.AddBit;
      Deframer.PacketReceived += AddPacket;
    }

    /// <param name="utc">When the samples were received</param>
    public void Process(ReadOnlySpan<Complex32> samples, DateTime utc)
    {
      BlockUtc = utc;
      Demodulator.Process(samples);

      SampleCount += samples.Length;
      if (SampleCount < SAMPLES_PER_REPORT || !Changed) return;
      SampleCount = 0;
      Changed = false;
      ReportUpdated?.Invoke(MakeReport());
    }

    public void Flush()
    {
      if (Report.PacketCount > 0) ReportCompleted?.Invoke(MakeReport());
    }

    private OrbcommReport MakeReport() => Report with
    {
      PacketCounts = new Dictionary<OrbcommPacketType, int>(PacketCounts),
      BadCount = Deframer.BadPacketCount
    };

    private void AddPacket(OrbcommPacket packet)
    {
      Changed = true;
      PacketCounts[packet.Type] = PacketCounts.GetValueOrDefault(packet.Type) + 1;

      Report = Report with
      {
        StartUtc = Report.PacketCount == 0 ? BlockUtc : Report.StartUtc,
        LastUtc = BlockUtc,
        PacketCount = Report.PacketCount + 1,
        RepairedCount = Report.RepairedCount + (packet.RepairedBits > 0 ? 1 : 0),
        // these are good only while there is a signal, so they are taken when a packet comes
        SnrDb = Demodulator.SnrDb,
        BestSnrDb = Math.Max(Report.BestSnrDb, Demodulator.SnrDb),
        OffsetHz = Demodulator.OffsetHz
      };

      if (packet.IsSync) Report = Report with { SpacecraftId = packet.SpacecraftId, Channel = packet.OwnChannel };
      // nothing tells if the numbers in a list are right, so it is only taken from a packet without errors
      if (packet.Type == OrbcommPacketType.DownlinkChannels && packet.RepairedBits == 0) AddDownlinkChannels(packet);
      if (packet.GetEphemeris() is { } ephemeris && IsPlausible(ephemeris)) Report = Report with { Ephemeris = ephemeris };
    }

    // The checksum misses some errors. Besides, a wrong time must not get to the satellite tracker, that stops tracking
    // the satellite when it cannot compute the position
    private bool IsPlausible(OrbcommEphemeris ephemeris) =>
      (ephemeris.Utc - BlockUtc).Duration() < TimeSpan.FromHours(1)
      && ephemeris.ToGeodetic().Altitude is > 400 and < 1200
      && ephemeris.Speed is > 6500 and < 8000;

    private void AddDownlinkChannels(OrbcommPacket packet)
    {
      // a new list replaces the old one part by part
      DownlinkParts[packet.Part.Index] = packet.Channels().ToArray();
      while (DownlinkParts.Count > 0 && DownlinkParts.Keys.Last() >= packet.Part.Count) DownlinkParts.Remove(DownlinkParts.Keys.Last());
      Report = Report with { DownlinkChannels = DownlinkParts.Values.SelectMany(channels => channels).ToArray() };
    }
  }
}
