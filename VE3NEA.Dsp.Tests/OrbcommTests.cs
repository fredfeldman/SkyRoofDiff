using FluentAssertions;
using MathNet.Numerics;
using SkyRoof;
using Xunit;
using Xunit.Abstractions;

namespace VE3NEA.Dsp.Tests
{
  // The packets are those that the ORBCOMM-receiver project shows in its documentation, received from FM114 on 2019-03-08.
  // Where a packet is printed there without its last byte, the byte is found from the checksum
  public class OrbcommTests(ITestOutputHelper output)
  {
    private const string Sync = "65A8F92C2073";
    private const string Ephemeris = "1F2C98E3D5043B9BC34CDDF04C3CE66F98D5A307FB07E1D8";
    private static readonly DateTime EphemerisUtc = new(2019, 3, 8, 19, 4, 53, DateTimeKind.Utc);
    private static readonly string[] Downlinks = ["1C3027310750A005640094", "1C317D000BB89010130195", "1C321D011400000000003F"];




    // ----------------------------------------------------------------------------------------------------
    //                                             packets
    // ----------------------------------------------------------------------------------------------------
    [Theory]
    [InlineData("0B01FD24CCCCCC204501CF3A")]
    [InlineData("0A48B99524C221A30012BCE8")]
    [InlineData(Ephemeris)]
    public void Checksum_OfReceivedPackets_IsValid(string hex)
    {
      var bytes = Convert.FromHexString(hex);
      OrbcommPacket.IsChecksumValid(bytes).Should().BeTrue();

      for (int i = 0; i < 8 * bytes.Length; i++)
      {
        bytes[i / 8] ^= (byte)(1 << (i % 8));
        OrbcommPacket.IsChecksumValid(bytes).Should().BeFalse();
        bytes[i / 8] ^= (byte)(1 << (i % 8));
      }
    }

    [Fact]
    public void Ephemeris_OfReceivedPacket_IsDecoded()
    {
      var ephemeris = new OrbcommPacket(Convert.FromHexString(Ephemeris)).GetEphemeris()!;
      ephemeris.SpacecraftId.Should().Be(0x2C);
      ephemeris.Utc.Should().Be(EphemerisUtc);
      ephemeris.Speed.Should().BeApproximately(7151.4, 0.1);

      var (latitude, longitude, altitude) = ephemeris.ToGeodetic();
      latitude.Should().BeApproximately(44.9555, 0.0002);
      longitude.Should().BeApproximately(-116.0878, 0.0002);
      altitude.Should().BeApproximately(715.3, 0.1);
    }

    [Fact]
    public void DownlinkChannels_OfReceivedPackets_AreDecoded()
    {
      var packets = Downlinks.Select(hex => new OrbcommPacket(Complete(hex))).ToArray();
      packets.Select(p => p.Part).Should().Equal((0, 3), (1, 3), (2, 3));
      packets.SelectMany(p => p.Channels()).Select(OrbcommPacket.DownlinkChannelToMHz).Should().Equal(
        [137.7375, 137.2875, 137.2, 137.225, 137.25, 137.3125, 137.44, 137.46, 137.6625, 137.6875, 137.7125, 137.8],
        (a, b) => Math.Abs(a - b) < 1e-6);
    }




    // ----------------------------------------------------------------------------------------------------
    //                                             signals
    // ----------------------------------------------------------------------------------------------------
    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(700, 0, 0)]
    [InlineData(-1300, 0, 0)]
    [InlineData(2900, 0, 0)]
    // the clock of the transmitter is 50 ppm off, the frequency drifts
    [InlineData(-400, 50, 20)]
    [InlineData(400, -50, -20)]
    public void StrongSignal_IsDecodedWithoutErrors(double offsetHz, double clockPpm, double driftHzPerSecond)
    {
      var report = Decode(MakeSignal(400, offsetHz, clockPpm, driftHzPerSecond, 20, 1), out _);

      // 8 seconds, the first one may be lost
      report.PacketCount.Should().BeGreaterThan(330);
      report.BadCount.Should().BeLessThan(5);
      report.OffsetHz.Should().BeApproximately(offsetHz + 8.3 * driftHzPerSecond, 10);
      report.SnrDb.Should().BeApproximately(20, 1.5);
      report.BestSnrDb.Should().BeInRange(report.SnrDb, 22);
      report.SpacecraftId.Should().Be(0x2C);
      report.Channel.Should().Be(0x073);
      report.DownlinkChannels.Should().HaveCount(12);
      report.Ephemeris!.SpacecraftId.Should().Be(0x2C);
      report.PacketCounts.Keys.Should().OnlyContain(type => OrbcommPacket.IsKnownType((byte)type));
    }

    [Theory]
    [InlineData(10, 0.97)]
    [InlineData(8, 0.80)]
    public void WeakSignal_IsDecoded(double snrDb, double minFraction)
    {
      var report = Decode(MakeSignal(1000, 350, 5, 3, snrDb, 2), out int updates);
      output.WriteLine($"{snrDb} dB: {report.PacketCount} good, {report.RepairedCount} repaired, {report.BadCount} bad, " +
        $"{report.SnrDb:F1} dB, {report.OffsetHz:F0} Hz");

      double fraction = (double)report.PacketCount / (report.PacketCount + report.BadCount);
      fraction.Should().BeGreaterThan(minFraction);
      // most of the 20 seconds
      report.PacketCount.Should().BeGreaterThan((int)(850 * minFraction));
      updates.Should().BeInRange(25, 42);
    }

    [Fact]
    public void FadingSignal_BestSnrIsKept()
    {
      var signal = MakeSignal(200, 0, 0, 0, 20, 5).Concat(MakeSignal(400, 0, 0, 0, 9, 6)).ToArray();
      var report = Decode(signal, out _);
      output.WriteLine($"last {report.SnrDb:F1} dB, best {report.BestSnrDb:F1} dB");
      report.SnrDb.Should().BeApproximately(9, 2);
      report.BestSnrDb.Should().BeApproximately(20, 2);
    }

    // received from FM108 on 2026-12-25 with an error that the checksum does not see: the date is in 2028
    [Fact]
    public void EphemerisWithWrongDate_IsNotUsed()
    {
      var bad = Convert.FromHexString("1F26DCF645532C46C0EB3AE74B2768587B5FCB06D2093922");
      OrbcommPacket.IsChecksumValid(bad).Should().BeTrue();

      var random = new Random(9);
      var bytes = MakePackets(100, random).Concat(bad).Concat(MakePackets(100, random).Skip(12 * OrbcommPacket.LENGTH));
      var report = Decode(MakeSignal(bytes, 0, 0, 0, 20, 9), out _);
      report.PacketCounts[OrbcommPacketType.Ephemeris].Should().BeGreaterThan(3);
      report.Ephemeris!.SpacecraftId.Should().Be(0x2C);
    }

    // in the SSB modes the slicer moves the signal by up to 2.5 kHz
    [Theory]
    [InlineData(-2500, -2900)]
    [InlineData(2500, 2900)]
    [InlineData(-1600, 700)]
    public void FrequencyOfTheMode_IsNotAnError(double expectedHz, double errorHz)
    {
      var report = Decode(MakeSignal(300, expectedHz + errorHz, 0, 0, 20, 8), out _, expectedHz);
      report.PacketCount.Should().BeGreaterThan(230);
      report.OffsetHz.Should().BeApproximately(errorHz, 10);
    }

    // the spectrum may be inverted by the receiver
    [Fact]
    public void InvertedSignal_IsDecoded()
    {
      var signal = MakeSignal(300, 200, 0, 0, 20, 3).Select(s => s.Conjugate()).ToArray();
      Decode(signal, out _).PacketCount.Should().BeGreaterThan(230);
    }

    [Fact]
    public void SignalWithGaps_IsFoundAgain()
    {
      var signal = MakeSignal(900, 300, 0, 0, 15, 4);
      // 3 seconds without a signal, then the packets start at another place
      Array.Clear(signal, 6 * 48000 + 1234, 3 * 48000 + 567);
      AddNoise(signal, 0.05, 5);

      var report = Decode(signal, out _);
      report.PacketCount.Should().BeInRange(640, 750);
    }

    [Fact]
    public void Noise_GivesNoPackets()
    {
      var signal = new Complex32[60 * 48000];
      AddNoise(signal, 1, 6);

      var decoder = new OrbcommDecoder();
      bool any = false;
      decoder.ReportUpdated += _ => any = true;
      decoder.ReportCompleted += _ => any = true;
      decoder.Process(signal, DateTime.UtcNow);
      decoder.Process([], DateTime.UtcNow);
      decoder.Flush();
      any.Should().BeFalse();
    }

    [Fact]
    public void BadSamples_DoNotStopTheDecoder()
    {
      var signal = MakeSignal(400, 100, 0, 0, 20, 7);
      signal[50000] = new(float.NaN, float.PositiveInfinity);
      Decode(signal, out _).PacketCount.Should().BeGreaterThan(330);
    }




    // ----------------------------------------------------------------------------------------------------
    //                                             helpers
    // ----------------------------------------------------------------------------------------------------
    private static OrbcommReport Decode(Complex32[] signal, out int updateCount, double expectedHz = 0)
    {
      var decoder = new OrbcommDecoder { ExpectedHz = expectedHz };
      OrbcommReport? result = null;
      int count = 0;
      decoder.ReportUpdated += _ => count++;
      decoder.ReportCompleted += report => result = report;

      // the blocks are not whole symbols
      for (int start = 0; start < signal.Length; start += 1021)
        decoder.Process(signal.AsSpan(start, Math.Min(1021, signal.Length - start)), EphemerisUtc);
      decoder.Flush();

      updateCount = count;
      result.Should().NotBeNull();
      return result!;
    }

    // set the last bytes so that the checksum is valid
    private static byte[] Complete(string hex)
    {
      var bytes = Convert.FromHexString(hex);
      Array.Resize(ref bytes, OrbcommPacket.LENGTH);
      return SetChecksum(bytes);
    }

    private static byte[] SetChecksum(byte[] bytes)
    {
      byte sum1 = 0, sum2 = 0;
      foreach (byte value in bytes[..^2]) sum2 += sum1 += value;
      bytes[^2] = (byte)(-sum1 - sum2);
      bytes[^1] = sum2;
      OrbcommPacket.IsChecksumValid(bytes).Should().BeTrue();
      return bytes;
    }

    // The same order of packets as on the air: mostly fill, the lists and the ephemeris come once in a while
    private static List<byte> MakePackets(int count, Random random)
    {
      var system = new List<byte[]> { Complete(Sync) };
      system.AddRange(Downlinks.Select(Complete));
      system.Add(Convert.FromHexString(Ephemeris));

      var result = new List<byte>();
      for (int i = 0; result.Count < count * OrbcommPacket.LENGTH; i++)
        if (i % 25 < system.Count) result.AddRange(system[i % 25]);
        else
        {
          var fill = new byte[OrbcommPacket.LENGTH];
          random.NextBytes(fill);
          fill[0] = (byte)(i % 5 == 0 ? OrbcommPacketType.Message : OrbcommPacketType.Fill);
          result.AddRange(SetChecksum(fill));
        }
      return result;
    }

    private static Complex32[] MakeSignal(int packetCount, double offsetHz, double clockPpm, double driftHzPerSecond, double snrDb, int seed) =>
      MakeSignal(MakePackets(packetCount, new Random(seed)), offsetHz, clockPpm, driftHzPerSecond, snrDb, seed);

    private static Complex32[] MakeSignal(IEnumerable<byte> bytes, double offsetHz, double clockPpm, double driftHzPerSecond, double snrDb, int seed)
    {
      var random = new Random(seed);
      // the reception starts in the middle of a packet
      var bits = Enumerable.Range(0, 37).Select(_ => random.Next(2))
        .Concat(bytes.SelectMany(b => Enumerable.Range(0, 8).Select(i => (b >> i) & 1))).ToArray();

      var symbols = new Complex32[bits.Length];
      double phase = 1;
      for (int i = 0; i < bits.Length; i++)
      {
        phase += bits[i] == 1 ? Math.PI / 2 : -Math.PI / 2;
        symbols[i] = Complex32.FromPolarCoordinates(1, (float)phase);
      }

      double samplesPerSymbol = 10 * (1 + clockPpm * 1e-6);
      var signal = new Complex32[(int)(bits.Length * samplesPerSymbol)];
      for (int n = 0; n < signal.Length; n++)
      {
        double center = n / samplesPerSymbol - 0.37;
        var sum = Complex32.Zero;
        for (int k = Math.Max(0, (int)center - 8); k <= Math.Min(symbols.Length - 1, (int)center + 8); k++)
          sum += symbols[k] * (float)Pulse(center - k);

        double t = n / 48000d;
        double carrier = 2 * Math.PI * (offsetHz * t + driftHzPerSecond * t * t / 2);
        signal[n] = sum * new Complex32((float)Math.Cos(carrier), (float)Math.Sin(carrier));
      }

      // the energy of a symbol is 10 samples
      AddNoise(signal, Math.Sqrt(10 / Math.Pow(10, snrDb / 10) / 2), seed + 100);
      return signal;
    }

    // root raised cosine with the energy of 1, written independently of the receiver's filter
    private static double Pulse(double t)
    {
      const double beta = 0.4;
      if (Math.Abs(t) < 1e-6) t = 1e-6;
      if (Math.Abs(Math.Abs(4 * beta * t) - 1) < 1e-6) t += 1e-5;
      return (Math.Cos((1 + beta) * Math.PI * t) + Math.Sin((1 - beta) * Math.PI * t) / (4 * beta * t))
        * 4 * beta / (Math.PI * (1 - 16 * beta * beta * t * t));
    }

    private static void AddNoise(Complex32[] signal, double sigma, int seed)
    {
      var random = new Random(seed);
      for (int i = 0; i < signal.Length; i++)
      {
        double r = sigma * Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())), a = 2 * Math.PI * random.NextDouble();
        signal[i] += new Complex32((float)(r * Math.Cos(a)), (float)(r * Math.Sin(a)));
      }
    }
  }
}
