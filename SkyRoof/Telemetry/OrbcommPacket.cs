namespace SkyRoof
{
  public enum OrbcommPacketType : byte
  {
    Message = 0x1A,
    UplinkChannels = 0x1B,
    DownlinkChannels = 0x1C,
    Network = 0x1D,
    Fill = 0x1E,
    Ephemeris = 0x1F,
    Orbital = 0x22,
    Sync = 0x65
  }

  /// <summary>The position and time that the satellite reports about itself. Meters, meters per second, earth-fixed</summary>
  public record OrbcommEphemeris(int SpacecraftId, DateTime Utc, double X, double Y, double Z, double Vx, double Vy, double Vz)
  {
    public double Speed => Math.Sqrt(Vx * Vx + Vy * Vy + Vz * Vz);

    /// <summary>The distance in kilometers from a point given in degrees and kilometers</summary>
    public double DistanceTo(double latitude, double longitude, double altitude)
    {
      const double a = 6378137, e2 = 0.00669437999014;
      var (sin, cos) = Math.SinCos(latitude * Math.PI / 180);
      double n = a / Math.Sqrt(1 - e2 * sin * sin), h = 1000 * altitude, lon = longitude * Math.PI / 180;
      double dx = X - (n + h) * cos * Math.Cos(lon), dy = Y - (n + h) * cos * Math.Sin(lon), dz = Z - (n * (1 - e2) + h) * sin;
      return Math.Sqrt(dx * dx + dy * dy + dz * dz) / 1000;
    }

    /// <summary>Latitude and longitude in degrees, altitude in kilometers, on the WGS84 ellipsoid</summary>
    public (double Latitude, double Longitude, double Altitude) ToGeodetic()
    {
      const double a = 6378137, e2 = 0.00669437999014;
      double p = Math.Sqrt(X * X + Y * Y);
      double latitude = Math.Atan2(Z, p * (1 - e2));
      double n = a;
      for (int i = 0; i < 6; i++)
      {
        double sin = Math.Sin(latitude);
        n = a / Math.Sqrt(1 - e2 * sin * sin);
        latitude = Math.Atan2(Z + e2 * n * sin, p);
      }
      // valid at the poles as well
      double altitude = p * Math.Cos(latitude) + Z * Math.Sin(latitude) - a * a / n;
      return (latitude * 180 / Math.PI, Math.Atan2(Y, X) * 180 / Math.PI, altitude / 1000);
    }
  }

  /// <summary>
  /// A packet of the Orbcomm downlink with a valid checksum: 12 bytes, or 24 in an ephemeris. The layouts are those
  /// found by the authors of ORBCOMM-receiver, https://github.com/fbieberly/ORBCOMM-receiver.
  /// </summary>
  public class OrbcommPacket
  {
    public const int LENGTH = 12;
    public const int EPHEMERIS_LENGTH = 2 * LENGTH;

    public readonly byte[] Bytes;
    public readonly OrbcommPacketType Type;
    /// <summary>The number of bits that had to be corrected</summary>
    public readonly int RepairedBits;

    public OrbcommPacket(byte[] bytes, int repairedBits = 0)
    {
      Bytes = bytes;
      Type = (OrbcommPacketType)bytes[0];
      RepairedBits = repairedBits;
    }

    public static bool IsKnownType(byte type) => Enum.IsDefined((OrbcommPacketType)type);

    /// <summary>Fletcher checksum, both sums over a good packet are zero. It is a weak one: two errors in the high bits
    /// may go unnoticed, so what a packet says has to be checked for sense as well</summary>
    public static bool IsChecksumValid(ReadOnlySpan<byte> bytes)
    {
      byte sum1 = 0, sum2 = 0;
      foreach (byte value in bytes) sum2 += sum1 += value;
      return sum1 == 0 && sum2 == 0;
    }

    /// <summary>Which part of a list this is, from 0, and how many parts there are</summary>
    public (int Index, int Count) Part => (Bytes[1] & 0x0F, Bytes[1] >> 4);

    /// <summary>The spacecraft ID in a sync or ephemeris packet. It is not the FM number of the satellite</summary>
    public int? SpacecraftId => Type switch
    {
      OrbcommPacketType.Sync => Bytes[3],
      OrbcommPacketType.Ephemeris => Bytes[1],
      _ => null
    };

    /// <summary>The channel on which a sync packet is sent</summary>
    public int? OwnChannel => Type == OrbcommPacketType.Sync ? (Bytes[4] & 0x0F) << 8 | Bytes[5] : null;

    /// <summary>The bytes 1 and 2 of a sync packet are always the same</summary>
    public bool IsSync => Type == OrbcommPacketType.Sync && Bytes[1] == 0xA8 && Bytes[2] == 0xF9;

    /// <summary>The channel numbers in a list of channels, 12 bits each</summary>
    public IEnumerable<int> Channels()
    {
      for (int i = 0; i < 5; i++)
      {
        int channel = GetBits(16 + 12 * i, 12);
        if (channel != 0) yield return channel;
      }
    }

    public static double DownlinkChannelToMHz(int channel) => 137 + 0.0025 * channel;

    public OrbcommEphemeris? GetEphemeris()
    {
      if (Type != OrbcommPacketType.Ephemeris || Bytes.Length != EPHEMERIS_LENGTH) return null;

      const double maxPosition = 8378155, maxVelocity = 7700;
      double Scaled(int index, double max) => max * (GetBits(16 + 20 * index, 20) / 524288.0 - 1);

      var utc = new DateTime(1980, 1, 6, 0, 0, 0, DateTimeKind.Utc).AddDays(7 * GetBits(160, 16)).AddSeconds(GetBits(136, 24));
      return new(Bytes[1], utc,
        Scaled(0, maxPosition), Scaled(1, maxPosition), Scaled(2, maxPosition),
        Scaled(3, maxVelocity), Scaled(4, maxVelocity), Scaled(5, maxVelocity));
    }

    // the bits are sent and numbered from the lowest one
    private int GetBits(int start, int count)
    {
      int value = 0;
      for (int i = 0; i < count; i++)
        value |= ((Bytes[(start + i) / 8] >> ((start + i) % 8)) & 1) << i;
      return value;
    }
  }




  /// <summary>
  /// Finds the packets in the stream of bits. The packets follow each other without gaps, and nothing but the
  /// checksum tells where they start: two valid packets at a distance of whole packets set the position.
  /// </summary>
  public class OrbcommDeframer
  {
    private const int PACKET_BITS = 8 * OrbcommPacket.LENGTH;
    private const int BUFFER_BITS = 2 * PACKET_BITS;
    private const int MAX_PACKETS_BETWEEN_HITS = 10;
    private const int MAX_BAD_PACKETS = 100;
    private const int WEAK_BIT_COUNT = 8;

    private readonly byte[] Bits = new byte[BUFFER_BITS];
    private readonly float[] Confidences = new float[BUFFER_BITS];
    // when a valid packet has ended last at the given position, with the given polarity
    private readonly long[,] Hits = new long[PACKET_BITS, 2];
    private long BitCount;
    private int Position, Polarity;
    private int BadInRow;
    private bool IsPreviousBad;

    public event Action<OrbcommPacket>? PacketReceived;

    public bool Locked { get; private set; }
    /// <summary>The number of packets that could not be read while the signal was there</summary>
    public int BadPacketCount { get; private set; }

    public OrbcommDeframer()
    {
      for (int i = 0; i < PACKET_BITS; i++) Hits[i, 0] = Hits[i, 1] = long.MinValue / 2;
    }

    public void AddBit(int bit, float confidence)
    {
      Bits[BitCount % BUFFER_BITS] = (byte)bit;
      Confidences[BitCount % BUFFER_BITS] = confidence;
      BitCount++;
      if (BitCount < BUFFER_BITS) return;

      // a slipped bit moves the packets, and a jump of the frequency estimate inverts the bits,
      // so the search goes on all the time
      int position = (int)(BitCount % PACKET_BITS);
      Search(position);
      if (Locked && position == Position) ProcessPacket();
    }

    private void Search(int position)
    {
      for (int polarity = 0; polarity < 2; polarity++)
      {
        if (Locked && position == Position && polarity == Polarity) continue;

        var bytes = GetBytes(OrbcommPacket.LENGTH, polarity);
        if (!OrbcommPacket.IsKnownType(bytes[0]) || !OrbcommPacket.IsChecksumValid(bytes)) continue;

        bool confirmed = BitCount - Hits[position, polarity] <= MAX_PACKETS_BETWEEN_HITS * PACKET_BITS;
        Hits[position, polarity] = BitCount;
        if (!confirmed) continue;

        (Locked, Position, Polarity) = (true, position, polarity);
        BadInRow = 0;
        IsPreviousBad = false;
        return;
      }
    }

    private void ProcessPacket()
    {
      // the first half of an ephemeris has been counted as a bad packet
      if (IsPreviousBad && TryGetPacket(OrbcommPacket.EPHEMERIS_LENGTH) is { } ephemeris)
      {
        BadPacketCount--;
        AcceptPacket(ephemeris);
      }
      else if (TryGetPacket(OrbcommPacket.LENGTH) is { } packet) AcceptPacket(packet);
      else
      {
        IsPreviousBad = true;
        BadPacketCount++;
        if (++BadInRow < MAX_BAD_PACKETS) return;

        // the signal has gone, so these were not packets
        BadPacketCount -= BadInRow;
        Locked = false;
      }
    }

    private void AcceptPacket(OrbcommPacket packet)
    {
      IsPreviousBad = false;
      BadInRow = 0;
      PacketReceived?.Invoke(packet);
    }

    private OrbcommPacket? TryGetPacket(int length)
    {
      var bytes = GetBytes(length, Polarity);
      if (IsValid(bytes)) return new(bytes);

      // A wrong symbol gives two wrong bits in a row, or one at the edge of the packet. Correct one symbol, but only
      // among the least certain ones: any packet can be made valid with enough attempts
      int[] weak = Enumerable.Range(0, 8 * length)
        .OrderBy(i => Confidences[(BitCount - 8 * length + i) % BUFFER_BITS]).Take(WEAK_BIT_COUNT).ToArray();

      foreach (int bit in weak)
      {
        bool isPair = weak.Contains(bit + 1);
        if (!isPair && bit != 0 && bit != 8 * length - 1) continue;

        Flip(bytes, bit);
        if (isPair) Flip(bytes, bit + 1);
        if (IsValid(bytes, true)) return new(bytes, isPair ? 2 : 1);
        Flip(bytes, bit);
        if (isPair) Flip(bytes, bit + 1);
      }

      return null;
    }

    private static void Flip(byte[] bytes, int bit) => bytes[bit / 8] ^= (byte)(1 << (bit % 8));

    private static bool IsValid(byte[] bytes, bool isRepaired = false)
    {
      bool isEphemeris = bytes[0] == (byte)OrbcommPacketType.Ephemeris;
      if (isEphemeris != (bytes.Length == OrbcommPacket.EPHEMERIS_LENGTH)) return false;
      // with no signal the bits may be all the same, zeros have a valid checksum
      if (bytes[0] == 0 || (isRepaired && !OrbcommPacket.IsKnownType(bytes[0]))) return false;
      return OrbcommPacket.IsChecksumValid(bytes);
    }

    // the last received bytes, the lowest bit comes first
    private byte[] GetBytes(int length, int polarity)
    {
      var bytes = new byte[length];
      long start = BitCount - 8 * length;
      for (int i = 0; i < 8 * length; i++)
        bytes[i / 8] |= (byte)((Bits[(start + i) % BUFFER_BITS] ^ polarity) << (i % 8));
      return bytes;
    }
  }
}
