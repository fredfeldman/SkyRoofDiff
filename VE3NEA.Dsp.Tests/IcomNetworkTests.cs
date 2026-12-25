using System.Collections.Concurrent;
using System.Net;
using FluentAssertions;
using SkyRoof;
using Xunit;

namespace VE3NEA.Dsp.Tests
{
  // The network connection to the IC-9700, with a simulated radio on this computer. The classes run at the same time
  public abstract class IcomNetworkTestBase : IDisposable
  {
    internal readonly IcomFakeRadio Radio = new();
    protected readonly ConcurrentQueue<string> LogLines = new();
    protected IcomLink? Link;
    protected IcomCatEngine? Engine;

    protected IcomLink CreateLink(bool audio = false)
    {
      return Link = new(Radio.GetSettings(), audio, new IcomLog(true, LogLines.Enqueue));
    }

    protected IcomCatEngine CreateEngine(bool rx = true, bool tx = true, bool crossband = true)
    {
      // the events of the engine are posted here
      SynchronizationContext.SetSynchronizationContext(new SynchronizationContext());
      Engine = new(Link ?? CreateLink(), new CatSettings { Delay = 20, ReconnectDelay = 100 });
      Engine.Start(rx, tx, crossband);
      return Engine;
    }

    protected static async Task WaitFor(Func<bool> condition, string what, int seconds = 10)
    {
      var end = DateTime.UtcNow.AddSeconds(seconds);
      while (!condition())
      {
        DateTime.UtcNow.Should().BeBefore(end, $"waiting for: {what}");
        await Task.Delay(10);
      }
    }

    public void Dispose()
    {
      Engine?.Dispose();
      Link?.Dispose();
      Radio.Dispose();
    }
  }




  public class IcomLinkTests : IcomNetworkTestBase
  {
    [Fact]
    public void ConnectsAndLogsOut()
    {
      var link = CreateLink();
      link.Connect(default);
      link.IsAlive.Should().BeTrue();
      Radio.IsInUse.Should().BeTrue();
      link.Exchange(CivFrame.Build(0x03))[4].Should().Be(0x03);

      link.Dispose();
      Radio.Logouts.Should().Be(1);
      Radio.IsInUse.Should().BeFalse();

      // the radio is free for the next session
      link.Connect(default);
      Radio.Logins.Should().Be(2);
    }

    [Fact]
    public void WrongPassword_IsReported()
    {
      CreateLink();
      Radio.Password = "other";
      var error = Assert.Throws<IcomException>(() => Link!.Connect(default));
      error.Message.Should().Contain("user name or password");
      error.CanRetry.Should().BeFalse();
    }

    [Fact]
    public void BusyRadio_IsReported()
    {
      Radio.BusyWith = "SHACK-PC";
      var error = Assert.Throws<IcomException>(() => CreateLink().Connect(default));
      error.Message.Should().Be("The radio is in use by SHACK-PC (192.168.1.77)");
      error.CanRetry.Should().BeTrue();
    }

    [Fact]
    public void OwnOldSession_IsReported()
    {
      Radio.IsInUse = true;
      Assert.Throws<IcomException>(() => CreateLink().Connect(default)).Message.Should().StartWith("The radio is busy");
    }

    [Fact]
    public void NoAnswer_IsReported()
    {
      Radio.IgnoreAll = true;
      Assert.Throws<IcomException>(() => CreateLink().Connect(default)).Message.Should().StartWith("No answer from the radio");
    }

    [Fact]
    public void Connecting_CanBeCanceled()
    {
      Radio.IgnoreAll = true;
      using var cancellation = new CancellationTokenSource(200);
      var start = DateTime.UtcNow;
      Assert.ThrowsAny<OperationCanceledException>(() => CreateLink().Connect(cancellation.Token));
      (DateTime.UtcNow - start).TotalSeconds.Should().BeLessThan(3);
    }

    [Fact]
    public void MissingSettings_AreReported()
    {
      var link = new IcomLink(new IcomNetworkSettings(), false, new IcomLog(false, LogLines.Enqueue));
      Assert.Throws<IcomException>(() => link.Connect(default)).CanRetry.Should().BeFalse();
    }

    [Fact]
    public void OtherModel_IsReported()
    {
      Radio.CivAddress = Radio.Model = 0xA4;
      Assert.Throws<IcomException>(() => CreateLink().Connect(default)).Message.Should().Contain("not an IC-9700");
    }

    [Fact]
    public void OtherCivAddress_IsFound()
    {
      Radio.CivAddress = 0x42;
      CreateLink().Connect(default);
      Link!.Exchange(CivFrame.Build(0x03))[3].Should().Be(0x42);
    }

    [Fact]
    public void PortsOfTheRadio_AreUsed()
    {
      Radio.UsesOtherPorts = true;
      CreateLink().Connect(default);
      Link!.IsAlive.Should().BeTrue();
    }

    [Fact]
    public void LostReply_IsRequestedAgain()
    {
      CreateLink().Connect(default);
      int commands = Radio.Commands.Count;
      Radio.LoseCivReplies = 1;
      Link!.Exchange(CivFrame.Build(0x03))[4].Should().Be(0x03);
      Radio.Commands.Count.Should().Be(commands + 1);
      Radio.SentAgain.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task Log_HasNoSecrets()
    {
      Radio.UserName = "zq7user";
      Radio.Password = "zq7secret";
      CreateLink().Connect(default);
      Link!.Exchange(CivFrame.Build(0x03));
      Link.Dispose();
      await Task.Delay(50);

      LogLines.Should().Contain(line => line.Contains("CI-V sent FE FE A2 E0 03 FD"));
      string log = string.Join("\n", LogLines).Replace(" ", "").Replace("-", "");
      foreach (string secret in new[] { "zq7secret", "zq7user" })
      {
        log.Should().NotContain(secret);
        log.Should().NotContain(Convert.ToHexString(IcomPacket.Encode(secret)[..7]));
      }
      log.Should().NotContain("9D8C7B6A").And.NotContain("6A7B8C9D");
    }
  }




  public class IcomAudioTests : IcomNetworkTestBase
  {
    [Fact]
    public async Task LostAudio_IsReceivedAgainInOrder()
    {
      Radio.AudioPackets = 60;
      Radio.LostAudio = [10, 20, 21, 40];
      var received = new ConcurrentQueue<int>();
      CreateLink(true).AudioReceived += samples => received.Enqueue((int)(samples[0] * 32768));
      Link!.Connect(default);

      await WaitFor(() => received.Count >= 60, "audio");
      received.Should().Equal(Enumerable.Range(1, 60));
    }

    [Fact]
    public void RefusedAudio_DoesNotStopCiv()
    {
      Radio.RefuseAudio = true;
      CreateLink(true).Connect(default);
      Link!.Exchange(CivFrame.Build(0x03))[4].Should().Be(0x03);
      Radio.Logins.Should().Be(2);
    }
  }




  public class IcomStreamTests : IcomNetworkTestBase
  {
    private IcomControlStream? Control;
    private IcomException? Reason;

    private async Task Login()
    {
      Control = new(new(IPAddress.Loopback, Radio.ControlPort), 1234, new IcomLog(false, LogLines.Enqueue)) { LostAfter = 1500, RenewPeriod = 300 };
      Control.Lost += reason => Reason = reason;
      await Control.LoginAsync(Radio.UserName, Radio.Password, 1, 0, default);
    }

    [Fact]
    public async Task Token_IsRenewed()
    {
      await Login();
      await Task.Delay(1800);
      Reason.Should().BeNull("the pings are answered and the token is renewed");
      await Control!.DisposeAsync();
      Radio.Logouts.Should().Be(1);
    }

    [Fact]
    public async Task SilentRadio_IsLost()
    {
      await Login();
      Radio.IgnoreAll = true;
      await WaitFor(() => Reason != null, "the loss of connection");
      Reason!.Message.Should().Contain("lost");
      await Control!.DisposeAsync();
    }

    [Fact]
    public async Task SilentCiv_IsLost()
    {
      var stream = new IcomCivStream(new(IPAddress.Loopback, Radio.CivPort), 1234, new IcomLog(false, LogLines.Enqueue)) { ReopenAfter = 300, LostAfter = 1000 };
      stream.Lost += reason => Reason = reason;
      await stream.OpenAsync(default);
      (await stream.FindRadioAsync(default)).Should().Be(0xA2);

      Radio.IgnoreCiv = true;
      for (int i = 0; i < 40 && Reason == null; i++)
        await Assert.ThrowsAsync<TimeoutException>(() => stream.ExchangeAsync(CivFrame.Build(0x03), 100, default));
      Reason!.Message.Should().Contain("does not reply");
      await stream.DisposeAsync();
    }
  }




  // the simulated radio is keyed here, not a real one
  public class IcomEngineTests : IcomNetworkTestBase
  {
    [Fact]
    public async Task Duplex_ControlsBothBands()
    {
      // the bands are the wrong way round, the engine has to swap them
      Radio.Frequency[0] = 145_900_000;
      Radio.Frequency[1] = 435_000_000;
      var engine = CreateEngine();
      engine.SetRxFrequency(435_612_340);
      engine.SetTxFrequency(145_987_650);
      engine.SetRxMode(Slicer.Mode.USB_D);
      engine.SetTxMode(Slicer.Mode.LSB);
      engine.SetCtcssTone(74.4, true);

      await WaitFor(() => Radio.Mode[0] == 1 && Radio.DataMode[0] == 1 && Radio.Mode[1] == 0 && Radio.Frequency[1] == 145_987_650, "frequencies and modes");
      Radio.Frequency[0].Should().Be(435_612_340);
      Radio.IsSatellite.Should().BeTrue();
      Radio.Tone.Should().Be("000744");
      Radio.IsToneOn.Should().BeTrue();
      engine.IsRunning.Should().BeTrue();
      engine.GetStatusString().Should().StartWith("Connected to IC-9700");
    }

    [Fact]
    public async Task DialKnob_IsRead()
    {
      var engine = CreateEngine();
      int tuned = 0;
      engine.RxTuned += (s, e) => tuned++;
      engine.SetRxFrequency(435_600_000);
      await WaitFor(() => engine.LastReadRxFrequency == 435_600_000, "frequency");
      tuned.Should().Be(0);

      Radio.Tune(0, 435_601_000);
      await WaitFor(() => tuned > 0, "dial knob");
      engine.LastReadRxFrequency.Should().Be(435_601_000);
    }

    [Fact]
    public async Task Split_IsUsedOnOneBand()
    {
      var engine = CreateEngine(crossband: false);
      engine.SetRxFrequency(145_800_000);
      engine.SetTxFrequency(145_200_000);
      await WaitFor(() => Radio.Frequency[1] == 145_200_000 && Radio.Frequency[0] == 145_800_000, "frequencies");
      Radio.IsSplit.Should().BeTrue();
      Radio.IsSatellite.Should().BeFalse();
    }

    [Fact]
    public async Task TxOnly_WorksInRadioWithoutAutoRepeater()
    {
      Radio.HasAutoRepeater = false;
      var engine = CreateEngine(rx: false);
      engine.SetTxFrequency(145_990_000);
      engine.SetTxMode(Slicer.Mode.FM);
      await WaitFor(() => Radio.Frequency[0] == 145_990_000, "frequency");

      engine.SetPtt(true);
      await WaitFor(() => Radio.IsTransmitting, "PTT on");
      engine.SetPtt(false);
      await WaitFor(() => !Radio.IsTransmitting, "PTT off");
    }

    [Fact]
    public async Task Exit_StopsTransmittingAndLogsOut()
    {
      var engine = CreateEngine();
      await WaitFor(() => engine.IsRunning, "connection");
      engine.SetPtt(true);
      await WaitFor(() => Radio.IsTransmitting, "PTT on");

      engine.Dispose();
      Link!.Dispose();
      Radio.IsTransmitting.Should().BeFalse();
      Radio.Logouts.Should().Be(1);
    }

    [Fact]
    public async Task LostConnection_IsRestoredWithoutTransmitting()
    {
      var engine = CreateEngine();
      engine.SetRxFrequency(435_600_000);
      await WaitFor(() => engine.IsRunning && Radio.Frequency[0] == 435_600_000, "connection");
      engine.SetPtt(true);
      await WaitFor(() => Radio.IsTransmitting, "PTT on");

      // the radio was also restarted, it has another frequency
      Radio.Tune(0, 435_000_000);
      Radio.CloseConnection();
      await WaitFor(() => Radio.Logins == 2 && engine.IsRunning && Radio.Frequency[0] == 435_600_000, "reconnect");
      await Task.Delay(200);
      Radio.IsTransmitting.Should().BeFalse();
      Radio.TimesKeyed.Should().Be(1);
    }

    [Fact]
    public async Task NextEngine_UsesTheSameConnection()
    {
      var first = CreateEngine();
      await WaitFor(() => first.IsRunning && Radio.IsSatellite, "first engine");
      first.Dispose();

      var second = CreateEngine(tx: false);
      await WaitFor(() => second.IsRunning && !Radio.IsSatellite, "second engine");
      Radio.Logins.Should().Be(1);
      Radio.Logouts.Should().Be(0);
    }

    [Fact]
    public async Task WrongPassword_IsNotTriedAgain()
    {
      CreateLink();
      Radio.Password = "other";
      var engine = CreateEngine();
      await WaitFor(() => engine.GetStatusString().Contains("password"), "status");
      await Task.Delay(700);
      Radio.Logins.Should().Be(1);
      engine.IsRunning.Should().BeFalse();
    }
  }
}
