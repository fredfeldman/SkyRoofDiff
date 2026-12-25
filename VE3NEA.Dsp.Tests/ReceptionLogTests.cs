using FluentAssertions;
using MathNet.Numerics;
using SkyRoof;
using Xunit;
using Xunit.Abstractions;

namespace VE3NEA.Dsp.Tests
{
  public class ReceptionLogTests(ITestOutputHelper output) : IDisposable
  {
    private const int RATE = SdrConst.AUDIO_SAMPLING_RATE;
    private static readonly DateTime T0 = new(2026, 12, 25, 3, 41, 0, DateTimeKind.Utc);
    private static readonly ReceptionTarget Target = new("FM108", 41187, "Telemetry", "uuid1", 137_460_000, "FM", 1234);

    private readonly string FileName = Path.Combine(Path.GetTempPath(), $"SkyRoofReceptionLogTest-{Guid.NewGuid():N}.csv");

    public void Dispose()
    {
      File.Delete(FileName);
    }




    // ----------------------------------------------------------------------------------------------------
    //                                         signal detector
    // ----------------------------------------------------------------------------------------------------
    [Theory]
    [InlineData(500)]
    [InlineData(2800)]
    [InlineData(16000)]
    [InlineData(48000)]
    public void Noise_IsNotSignal(double bandwidth)
    {
      var levels = Measure(MakeNoise(120, 1), bandwidth).Select(m => m.Level).ToArray();
      output.WriteLine($"max {levels.Max():F2} dB");
      levels.Length.Should().BeInRange(118, 124);
      levels.Max().Should().BeLessThan(2.5);
    }

    [Fact]
    public void Carrier_IsMeasured()
    {
      // 20 dB above the noise in 200 Hz
      var signal = MakeNoise(20, 2);
      double amplitude = Math.Sqrt(100 * 2.0 * 200 / RATE);
      for (int i = 0; i < signal.Length; i++) signal[i] += Complex32.FromPolarCoordinates((float)amplitude, (float)(2 * Math.PI * (3000.0 * i / RATE % 1)));

      var measurements = Measure(signal, 16000);
      measurements.Should().OnlyContain(m => m.Level > 18 && m.Level < 23 && Math.Abs(m.Offset - 3000) < 150);
      // outside of the passband
      Measure(signal, 500).Should().OnlyContain(m => m.Level < 2.5);
    }

    [Fact]
    public void Gain_DoesNotMatter()
    {
      var weak = MakeNoise(10, 3).Select(s => s * 1e-4f).ToArray();
      Measure(weak, 16000).Should().OnlyContain(m => m.Level < 2.5);
      Measure(new Complex32[RATE * 5], 16000).Should().BeEmpty();
    }




    // ----------------------------------------------------------------------------------------------------
    //                                              log
    // ----------------------------------------------------------------------------------------------------
    private const double Nominal = 137_460_000;
    // about as fast as in the middle of a pass
    private static double Doppler(int second) => 2000 - 25 * second;

    [Fact]
    public void SatelliteSignal_IsLogged()
    {
      var log = new ReceptionLog(FileName);
      for (int i = 0; i < 100; i++) log.AddSignal(Target, T0.AddSeconds(i), 10 + i % 5, Nominal + Doppler(i) + 40 * (i % 3), Doppler(i), i / 2.0);

      var entry = log.Entries.Should().ContainSingle().Subject;
      entry.StartUtc.Should().Be(T0);
      entry.EndUtc.Should().Be(T0.AddSeconds(99));
      entry.SignalSeconds.Should().Be(100);
      entry.SignalDb.Should().Be(14);
      entry.MaxElevation.Should().Be(49.5);
      entry.Received.Should().Be("signal");
    }

    [Fact]
    public void LocalSignal_IsRemoved()
    {
      var log = new ReceptionLog(FileName);
      for (int i = 0; i < 100; i++) log.AddSignal(Target, T0.AddSeconds(i), 20, Nominal + 40 * (i % 3), Doppler(i), 10);
      log.Entries.Should().BeEmpty();
    }

    // The offsets of a weak local signal that was received on 137.440 MHz while FM36 was up, one a second
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WeakSignal_IsJudgedByDoppler(bool isLocal)
    {
      double[] offsets = [-3070, -3094, -3188, -3141, -3023, -2695, -3141, 6188, -3023, -2695, -3117, -2578, -3164, -3070, -2555, -3000];
      var log = new ReceptionLog(FileName);
      // the Doppler shift changes slowly at a low elevation
      for (int i = 0; i < 280; i++)
      {
        double doppler = 3000 - 5 * i;
        log.AddSignal(Target, T0.AddSeconds(i), 5, Nominal + offsets[i % 16] + (isLocal ? 0 : doppler), doppler, 10);
      }
      log.Entries.Should().HaveCount(isLocal ? 0 : 1);
    }

    // it is not known if this is a satellite, so it is not removed
    [Fact]
    public void UnstableFrequency_IsLogged()
    {
      var random = new Random(1);
      var log = new ReceptionLog(FileName);
      for (int i = 0; i < 280; i++) log.AddSignal(Target, T0.AddSeconds(i), 9, Nominal + 6000 * (random.NextDouble() - 0.5), 1000 - 5 * i, 10);
      log.Entries.Should().ContainSingle().Which.SignalSeconds.Should().Be(280);
    }

    [Fact]
    public void LocalSignal_DoesNotRemoveDecoded()
    {
      var log = new ReceptionLog(FileName);
      log.AddDecoded(Target, T0, "frame", 1, 5);
      for (int i = 0; i < 100; i++) log.AddSignal(Target, T0.AddSeconds(i), 20, Nominal, Doppler(i), 10);
      log.Entries.Should().ContainSingle().Which.Received.Should().Be("1 frame");
    }

    [Fact]
    public void ShortNoise_IsNotLogged()
    {
      var log = new ReceptionLog(FileName);
      // 4 seconds a minute
      for (int i = 0; i < 20; i++) log.AddSignal(Target, T0.AddSeconds(i / 4 * 70 + i % 4), 10, Nominal, 0, 10);
      log.Entries.Should().BeEmpty();
    }

    [Fact]
    public void Bursts_AreLoggedFromTheFirstOne()
    {
      var log = new ReceptionLog(FileName);
      for (int i = 0; i < 6; i++) log.AddSignal(Target, T0.AddSeconds(i * 10), 10, Nominal, 0, 10);
      log.Entries.Should().ContainSingle().Which.StartUtc.Should().Be(T0);
    }

    [Fact]
    public void OtherTransmitterOrOrbit_IsAnotherEntry()
    {
      var log = new ReceptionLog(FileName);
      log.AddDecoded(Target, T0, "frame", 1, 5);
      log.AddDecoded(Target, T0.AddMinutes(5), "frame", 2, 25);
      log.AddDecoded(Target, T0.AddMinutes(6), "image", 1, 20);
      log.AddDecoded(Target with { TransmitterId = "uuid2" }, T0.AddMinutes(7), "frame", 1, 5);
      log.AddDecoded(Target with { Orbit = 1235 }, T0.AddMinutes(100), "frame", 1, 5);

      log.Entries.Should().HaveCount(3);
      log.Entries[0].Received.Should().Be("3 frames; 1 image");
      log.Entries[0].MaxElevation.Should().Be(25);
      log.Entries[0].EndUtc.Should().Be(T0.AddMinutes(6));
    }

    [Fact]
    public void File_KeepsEverything()
    {
      var log = new ReceptionLog(FileName);
      log.AddDecoded(Target with { Transmitter = "Mode \"U/V\", 1k2" }, T0, "frame", 3, 25.55);
      log.AddDecoded(Target with { NoradId = null, Satellite = "Été" }, T0.AddMinutes(1), "image", 1, null);
      log.Save();

      // the user has added a note
      File.AppendAllText(FileName, "my note, with a comma\r\n");
      var lines = File.ReadAllLines(FileName);

      var log2 = new ReceptionLog(FileName);
      log2.Load();
      log2.Entries.Select(entry => entry.ToCsv()).Should().Equal(log.Entries.Select(entry => entry.ToCsv()));
      log2.Entries[0].Target.Transmitter.Should().Be("Mode \"U/V\", 1k2");
      log2.Entries[1].MaxElevation.Should().BeNull();

      // the same pass after a restart
      log2.AddDecoded(Target, T0.AddMinutes(2), "frame", 1, 5);
      log2.Save();
      File.ReadAllLines(FileName).Should().HaveCount(5).And.Contain(lines);
    }

    [Fact]
    public void LockedFile_IsNotOverwritten()
    {
      var log = new ReceptionLog(FileName);
      log.AddDecoded(Target, T0, "frame", 3, 25);
      log.Save();

      var log2 = new ReceptionLog(FileName);
      using (new FileStream(FileName, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
      {
        log2.Load();
        log2.AddDecoded(Target, T0.AddMinutes(100), "frame", 1, 5);
        log2.Save();
      }
      log2.Save();
      log2.Entries.Should().HaveCount(2);
      File.ReadAllLines(FileName).Should().HaveCount(3);
      File.Delete(FileName + ".tmp");
    }




    // ----------------------------------------------------------------------------------------------------
    //                                           helpers
    // ----------------------------------------------------------------------------------------------------
    private static List<(double Level, double Offset)> Measure(Complex32[] signal, double bandwidth)
    {
      var result = new List<(double, double)>();
      var detector = new SignalDetector();
      detector.Measured += (level, offset) => result.Add((level, offset));
      for (int i = 0; i < signal.Length; i += 1021) detector.Process(signal.AsSpan(i, Math.Min(1021, signal.Length - i)), bandwidth);
      return result;
    }

    // the power is 2
    private static Complex32[] MakeNoise(int seconds, int seed)
    {
      var random = new Random(seed);
      var noise = new Complex32[seconds * RATE];
      for (int i = 0; i < noise.Length; i++)
        noise[i] = Complex32.FromPolarCoordinates((float)Math.Sqrt(-4 * Math.Log(1 - random.NextDouble()) / 2), (float)(2 * Math.PI * random.NextDouble()));
      return noise;
    }
  }
}
