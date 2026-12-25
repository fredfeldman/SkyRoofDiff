using System.Diagnostics;
using FluentAssertions;
using MathNet.Numerics;
using Newtonsoft.Json;
using SkyRoof;
using Xunit;

namespace VE3NEA.Dsp.Tests
{
  // The AntSDR E200, against a simulated server. The driver is the real one, the radio is not
  public class AntSdrTests
  {
    private const string Gain = "iio:device0 INPUT voltage0 hardwaregain";
    private const string RxFrequency = "iio:device0 OUTPUT altvoltage0 frequency";

    [Theory]
    [InlineData("192.168.1.10", "192.168.1.10")]
    [InlineData(" ip:192.168.1.10 ", "192.168.1.10")]
    [InlineData("antsdr.local", "antsdr.local")]
    public void Address_IsParsed(string text, string address) => AntSdr.ParseAddress(text).Should().Be(address);

    [Theory]
    [InlineData("")]
    [InlineData("my radio")]
    [InlineData("192.168.1.10:30431")]
    [InlineData("usb:1.2.3")]
    public void WrongAddress_IsRejected(string text) =>
      FluentActions.Invoking(() => AntSdr.ParseAddress(text)).Should().Throw<Exception>().WithMessage("*not a network address*");

    [Fact]
    public void Range_IsParsed()
    {
      AntSdr.ParseRange("[325000000 1 3800000000]").Should().Be((325e6, 3800e6));
      AntSdr.ParseRange("nonsense").Should().BeNull();
      AntSdr.ParseRange(null).Should().BeNull();
    }

    [Fact]
    public void OtherDevice_IsRejected() =>
      FluentActions.Invoking(() => AntSdr.ParseContext("<context><device id=\"iio:device0\" name=\"adxl345\" /></context>"))
        .Should().Throw<Exception>().WithMessage("*not an AntSDR*");

    [Fact]
    public void MissingServer_GivesClearMessage() =>
      FluentActions.Invoking(() => AntSdr.CreateDeviceInfo("127.0.0.78"))
        .Should().Throw<Exception>().WithMessage("*IIO firmware*");

    [Fact]
    public void Radio_Receives()
    {
      using var server = new FakeIiod();
      var info = CreateInfo();

      info.IsAntSdr.Should().BeTrue();
      info.FrequencyRange.Should().ContainSingle().Which.maximum.Should().Be(6e9);
      info.SampleRateRange.Max(r => r.maximum).Should().Be(AntSdr.MAX_SAMPLE_RATE);
      info.GainRange.maximum.Should().Be(73);
      info.SampleRate.Should().Be(4_000_000);
      info.HardwareBandwidth.Should().BeInRange(3_100_000, 5_000_000);

      // the settings are saved in a file
      info = JsonConvert.DeserializeObject<SoapySdrDeviceInfo>(JsonConvert.SerializeObject(info))!;
      info.IsAntSdr.Should().BeTrue();

      using var sdr = new SoapySdrDevice(info);
      long count = 0;
      Complex32[] block = [];
      sdr.DataAvailable += (_, e) => { block = e.Data.Take(e.Count).ToArray(); Interlocked.Add(ref count, e.Count); };

      var clock = Stopwatch.StartNew();
      sdr.Enabled = true;
      clock.ElapsedMilliseconds.Should().BeLessThan(500, "the radio is looked for in the background");
      RetryUntil(sdr, () => Interlocked.Read(ref count) > 2_000_000);

      sdr.LastError.Should().BeNull();
      block[0].Magnitude.Should().BeApproximately(0.5f, 0.01f);
      (block[1] * block[0].Conjugate()).Phase.Should().BeApproximately(MathF.PI / 4, 0.01f);

      server.Get(RxFrequency).Should().Be("436500000");
      server.Get("iio:device2 INPUT voltage0 sampling_frequency").Should().Be("4000000");
      server.Get("iio:device0 INPUT voltage0 gain_control_mode").Should().Be("manual");
      GetGain(server).Should().Be(73);

      // while it is receiving. The highest gain is lower on the higher bands
      sdr.Frequency = 2_400_000_000;
      server.Get(RxFrequency).Should().Be("2400000000");
      GetGain(server).Should().Be(71);
      sdr.Frequency = 145_900_000;
      GetGain(server).Should().Be(73);
      sdr.NormalizedGain = 50;
      GetGain(server).Should().BeInRange(36, 37);

      sdr.Enabled = false;
      sdr.IsRunning().Should().BeFalse();

      // the receiver is left on for the other programs, and the transmitter is never used
      server.Get("iio:device0 OUTPUT altvoltage0 powerdown").Should().Be("0");
      server.GetWrites().Should().NotContain(w => w.Contains("altvoltage1") || w.Contains("OUTPUT voltage0 hardwaregain"));
      server.GetCommands().Should().NotContain(c => c.StartsWith("OPEN iio:device3") || c.StartsWith("WRITEBUF"));
    }

    [Fact]
    public void LostRadio_IsFoundAgain()
    {
      var server = new FakeIiod();
      try
      {
        using var sdr = new SoapySdrDevice(CreateInfo());
        long count = 0;
        sdr.DataAvailable += (_, e) => Interlocked.Add(ref count, e.Count);
        sdr.Enabled = true;
        RetryUntil(sdr, () => Interlocked.Read(ref count) > 0);

        server.Dispose();
        RetryUntil(sdr, () => !sdr.IsRunning() && sdr.LastError?.Contains("IIO server") == true);

        server = new FakeIiod();
        Interlocked.Exchange(ref count, 0);
        RetryUntil(sdr, () => Interlocked.Read(ref count) > 0);
        sdr.LastError.Should().BeNull();
      }
      finally
      {
        server.Dispose();
      }
    }

    [Fact]
    public void StopWhileOpening_ReleasesTheRadio()
    {
      using var server = new FakeIiod();
      var info = CreateInfo();
      using (var abandoned = new SoapySdrDevice(info))
      {
        abandoned.Enabled = true;
        var clock = Stopwatch.StartNew();
        abandoned.Enabled = false;
        clock.ElapsedMilliseconds.Should().BeLessThan(300);
        abandoned.IsRunning().Should().BeFalse();
      }

      using var sdr = new SoapySdrDevice(info);
      long count = 0;
      sdr.DataAvailable += (_, e) => Interlocked.Add(ref count, e.Count);
      sdr.Enabled = true;
      RetryUntil(sdr, () => Interlocked.Read(ref count) > 0);
    }

    [Fact]
    public void BusyRadio_GivesClearMessage()
    {
      using var server = new FakeIiod { Busy = true };
      using var sdr = new SoapySdrDevice(CreateInfo());
      string? error = null;
      sdr.StateChanged += (_, _) => { if (sdr.LastError?.Contains("Another program") == true) error = sdr.LastError; };
      sdr.Enabled = true;
      RetryUntil(sdr, () => error != null);
    }




    //----------------------------------------------------------------------------------------------
    //                                        helpers
    //----------------------------------------------------------------------------------------------
    private static SoapySdrDeviceInfo CreateInfo()
    {
      var info = AntSdr.CreateDeviceInfo(FakeIiod.Address);

      // same as MainWindow.SuggestSdrSettings
      info.Frequency = SdrConst.UHF_CENTER_FREQUENCY;
      info.Gain = info.GainRange.maximum;
      info.SampleRate = 4_000_000;
      info.MaxBandwidth = SdrConst.MAX_BANDWIDTH;
      info.ValidateRateAndBandwidth();
      return info;
    }

    private static double GetGain(FakeIiod server) => double.Parse(server.Get(Gain));

    // the app calls Retry every second
    private static void RetryUntil(SoapySdrDevice sdr, Func<bool> condition)
    {
      var clock = Stopwatch.StartNew();
      while (!condition())
      {
        clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(40), $"last error: {sdr.LastError}");
        long start = clock.ElapsedMilliseconds;
        sdr.Retry();
        (clock.ElapsedMilliseconds - start).Should().BeLessThan(300, "Retry is called in the thread of the window");
        Thread.Sleep(100);
      }
    }
  }
}
