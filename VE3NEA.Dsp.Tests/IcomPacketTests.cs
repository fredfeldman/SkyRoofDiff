using System.Buffers.Binary;
using System.ComponentModel;
using System.Text;
using FluentAssertions;
using Newtonsoft.Json;
using SkyRoof;
using Xunit;

namespace VE3NEA.Dsp.Tests
{
  // The packets of the Icom network protocol, the CI-V frames and the settings, without a network
  public class IcomPacketTests
  {
    [Fact]
    public void Header_IsLittleEndian()
    {
      var packet = IcomPacket.Build(IcomPacketType.Ping, 0x01020304, 0xAABBCCDD, 0x1234);
      packet.Should().Equal(0x10, 0, 0, 0, 7, 0, 0x34, 0x12, 4, 3, 2, 1, 0xDD, 0xCC, 0xBB, 0xAA);
      IcomPacket.GetPacketType(packet).Should().Be(IcomPacketType.Ping);
      IcomPacket.GetSequence(packet).Should().Be(0x1234);
      IcomPacket.GetSendId(packet).Should().Be(0x01020304);
      IcomPacket.GetReceiveId(packet).Should().Be(0xAABBCCDD);
    }

    [Fact]
    public void UserNameAndPassword_AreEncoded()
    {
      // the same character has another code in another position
      IcomPacket.Encode("aa").Should().Equal([0x38, 0x2B, .. new byte[14]]);
      IcomPacket.Encode("~~")[1].Should().Be(0x47);
      IcomPacket.Encode(" ")[0].Should().Be(0x47);
      IcomPacket.Encode(new string('x', 40)).Should().HaveCount(16);
      IcomPacket.Encode("").Should().OnlyContain(b => b == 0);
    }

    [Fact]
    public void Login_HasFieldsInPlace()
    {
      var packet = IcomPacket.BuildLogin(1, 2, 0x0102, 0xBEEF, "user", "pass", "SHACK");
      packet.Should().HaveCount(0x80);
      BinaryPrimitives.ReadUInt32BigEndian(packet.AsSpan(0x10)).Should().Be(0x70);
      packet[0x14].Should().Be(1);
      packet[0x15].Should().Be(0);
      BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(0x16)).Should().Be(0x0102);
      BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(0x1A)).Should().Be(0xBEEF);
      packet[0x40..0x50].Should().Equal(IcomPacket.Encode("user"));
      packet[0x50..0x60].Should().Equal(IcomPacket.Encode("pass"));
      Encoding.ASCII.GetString(packet, 0x60, 5).Should().Be("SHACK");
    }

    [Fact]
    public void Token_HasFieldsInPlace()
    {
      var packet = IcomPacket.BuildToken(1, 2, IcomPacket.RenewToken, 3, 7, 0xCAFEBABE);
      packet.Should().HaveCount(0x40);
      packet[0x15].Should().Be(5);
      BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(0x1C)).Should().Be(0xCAFEBABE);
      BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(0x24)).Should().Be(0x0798);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(50003)]
    public void ConnInfo_NeverEnablesTransmitAudio(int audioPort)
    {
      var packet = IcomPacket.BuildConnInfo(1, 2, 3, 4, 5, "IC-9700", "user", 50002, audioPort);
      packet.Should().HaveCount(0x90);
      Encoding.ASCII.GetString(packet, 0x40, 7).Should().Be("IC-9700");
      packet[0x70].Should().Be((byte)(audioPort == 0 ? 0 : 1));
      packet[0x71].Should().Be(0);
      BinaryPrimitives.ReadUInt32BigEndian(packet.AsSpan(0x7C)).Should().Be(50002);
      BinaryPrimitives.ReadUInt32BigEndian(packet.AsSpan(0x80)).Should().Be((uint)audioPort);
    }

    [Fact]
    public void Replies_AreRecognizedBySize()
    {
      var login = IcomPacket.Build(IcomPacketType.Data, 1, 2, 0, 0x60);
      BinaryPrimitives.WriteUInt32LittleEndian(login.AsSpan(0x30), IcomPacket.WrongPasswordError);
      IcomPacket.ParseLoginResponse(login)!.Error.Should().Be(IcomPacket.WrongPasswordError);
      IcomPacket.ParseStatus(login).Should().BeNull();

      // the list of lost packets may have any size
      var retransmit = IcomPacket.Build(IcomPacketType.Retransmit, 1, 2, 0, 0x60);
      IcomPacket.ParseLoginResponse(retransmit).Should().BeNull();

      // our own request is not a reply
      IcomPacket.ParseTokenResponse(IcomPacket.BuildToken(1, 2, 5, 3, 4, 5)).Should().BeNull();
    }

    [Fact]
    public void RadioName_IsFound()
    {
      var packet = IcomPacket.Build(IcomPacketType.Data, 1, 2, 0, 0xA8);
      Encoding.ASCII.GetBytes("IC-9700").CopyTo(packet, 0x52);
      IcomPacket.ParseRadioName(packet).Should().Be("IC-9700");
    }

    [Fact]
    public void CivData_RoundTrips()
    {
      byte[] frame = CivFrame.Build(0x03);
      IcomPacket.ParseCivData(IcomPacket.BuildCivData(1, 2, 3, frame)).ToArray().Should().Equal(frame);
      IcomPacket.ParseCivData(IcomPacket.BuildOpenClose(1, 2, 3, true)).ToArray().Should().BeEmpty();
      IcomPacket.ParseCivData(IcomPacket.Build(IcomPacketType.Data, 1, 2)).ToArray().Should().BeEmpty();
    }

    [Fact]
    public void Bcd_RoundTrips()
    {
      CivFrame.ToBcd(1_296_123_450, 5).Should().Equal(0x50, 0x34, 0x12, 0x96, 0x12);
      CivFrame.FromBcd(CivFrame.ToBcd(1_296_123_450, 5)).Should().Be(1_296_123_450);
    }

    [Fact]
    public void Frames_AreExtractedFromPieces()
    {
      var buffer = new List<byte> { 0x12, 0xFE };
      CivFrame.Extract(buffer).Should().BeNull();
      buffer.AddRange([0xFE, 0xFE, 0xE0, 0xA2, 0xFB]);
      CivFrame.Extract(buffer).Should().BeNull();
      buffer.AddRange([0xFD, 0xFE, 0xFE, 0xE0, 0xA2, 0xFA, 0xFD, 0xFE]);
      CivFrame.Extract(buffer).Should().Equal(0xFE, 0xFE, 0xE0, 0xA2, 0xFB, 0xFD);
      CivFrame.Extract(buffer)![4].Should().Be(0xFA);
      CivFrame.Extract(buffer).Should().BeNull();
      buffer.Should().Equal(0xFE);
    }




    //----------------------------------------------------------------------------------------------
    //                                     lost packets
    //----------------------------------------------------------------------------------------------
    [Fact]
    public void LostPackets_AreRequestedUntilTheyCome()
    {
      var tracker = new ReceiveTracker();
      tracker.Add(10).Should().BeTrue();
      tracker.Add(13).Should().BeTrue();
      tracker.GetMissing().Should().Equal(11, 12);
      tracker.Add(12).Should().BeTrue();
      tracker.Add(12).Should().BeFalse();
      for (int i = 1; i < ReceiveTracker.MaxRequests; i++) tracker.GetMissing().Should().Equal(11);
      tracker.GetMissing().Should().BeEmpty();
    }

    [Theory]
    [InlineData(0xFFFF, 1)]
    [InlineData(1000, 5000)]
    [InlineData(5000, 1)]
    public void WrapAndRestart_AreNotLosses(int from, int to)
    {
      var tracker = new ReceiveTracker();
      tracker.Add((ushort)from);
      tracker.Add((ushort)to).Should().BeTrue();
      tracker.GetMissing().Should().BeEmpty();
    }

    [Theory]
    [InlineData("1,2,4,5,3", "1,2,3,4,5")]
    [InlineData("1,3,4,5,6,7,8,9,10,11,12,13,2,14", "1,3,4,5,6,7,8,9,10,11,12,13,14")]
    [InlineData("65534,1,65535,2", "65534,65535,1,2")]
    [InlineData("1,3,900,901,5,6", "1,3,900,901,5,6")]
    public void Audio_IsPutInOrder(string received, string played)
    {
      var reorderer = new AudioReorderer();
      var result = received.Split(',').Select(ushort.Parse).SelectMany(s => reorderer.Add(s, BitConverter.GetBytes(s))).Select(b => BitConverter.ToUInt16(b));
      string.Join(",", result).Should().Be(played);
    }

    [Fact]
    public void AudioPlayer_WaitsAndDoesNotFallBehind()
    {
      var pending = new List<float>();
      var packet = new float[RadioAudioPlayer.MinSamples / 2];
      RadioAudioPlayer.GetReady(pending, packet, 0).Should().BeEmpty();
      RadioAudioPlayer.GetReady(pending, packet, 0).Should().HaveCount(RadioAudioPlayer.MinSamples);
      RadioAudioPlayer.GetReady(pending, packet, 100).Should().BeSameAs(packet);
      RadioAudioPlayer.GetReady(pending, packet, RadioAudioPlayer.MaxSamples).Should().BeEmpty();
      IcomAudioStream.ToFloat([0x00, 0x80, 0x00, 0x40]).Should().Equal(-1f, 0.5f);
    }




    //----------------------------------------------------------------------------------------------
    //                                       settings
    //----------------------------------------------------------------------------------------------
    [Fact]
    public void Password_IsSavedEncrypted()
    {
      var settings = new CatSettings();
      settings.Ic9700.Password = "zq7secret";
      string json = JsonConvert.SerializeObject(settings);
      json.Should().NotContain("zq7secret").And.NotContain(Convert.ToBase64String(Encoding.UTF8.GetBytes("zq7secret")));
      JsonConvert.DeserializeObject<CatSettings>(json)!.Ic9700.Password.Should().Be("zq7secret");

      new IcomNetworkSettings { EncryptedPassword = "AAAA" }.Password.Should().Be("");
      new IcomNetworkSettings { Password = "" }.EncryptedPassword.Should().Be("");
    }

    [Fact]
    public void Password_IsNotShown()
    {
      var row = PropertyRow.CreateRows(new IcomNetworkSettings { Password = "zq7secret" }).Single(row => row.Name == "Password");
      row.Kind.Should().Be(PropertyKind.Password);
      row.Text.Should().NotBeEmpty().And.NotContain("zq7");
    }

    [Fact]
    public void OldSettings_UseRigctld()
    {
      var settings = JsonConvert.DeserializeObject<CatSettings>("{\"RxCat\":{\"Host\":\"10.0.0.1\",\"Port\":4533,\"Enabled\":true}}")!;
      settings.RxCat.Connection.Should().Be(CatConnection.Rigctld);
      settings.RxCat.Host.Should().Be("10.0.0.1");
      TypeDescriptor.GetProperties(settings.RxCat)["Connection"]!.Converter.ConvertToString(settings.RxCat.Connection).Should().Be("rigctld / skycatd");
    }
  }
}
