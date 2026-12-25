using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace VE3NEA.Dsp.Tests
{
  // The server in the IIO firmware of the AntSDR, as much of it as the driver uses. It listens only on a loopback address
  public sealed class FakeIiod : IDisposable
  {
    // not 127.0.0.1, a real server may be running there
    public const string Address = "127.0.0.77";

    private readonly TcpListener Listener = new(IPAddress.Parse(Address), AntSdr.DEFAULT_PORT);
    private readonly List<TcpClient> Clients = [];
    private long SampleIndex;

    // "device [direction channel] attribute"
    public readonly Dictionary<string, string> Values = new()
    {
      ["iio:device0 INPUT voltage0 sampling_frequency"] = "30720000",
      ["iio:device0 INPUT voltage0 rf_bandwidth"] = "18000000",
      ["iio:device0 INPUT voltage0 hardwaregain"] = "71.000000 dB",
      ["iio:device0 INPUT voltage0 gain_control_mode"] = "slow_attack",
      ["iio:device0 INPUT voltage0 rf_port_select"] = "A_BALANCED",
      ["iio:device0 OUTPUT voltage0 sampling_frequency"] = "30720000",
      ["iio:device0 OUTPUT voltage0 rf_port_select"] = "A",
      ["iio:device0 OUTPUT voltage0 hardwaregain"] = "-10.000000 dB",
      ["iio:device0 OUTPUT altvoltage0 frequency"] = "2400000000",
      ["iio:device0 OUTPUT altvoltage0 frequency_available"] = "[70000000 1 6000000000]",
      ["iio:device0 OUTPUT altvoltage0 powerdown"] = "0",
      ["iio:device0 OUTPUT altvoltage1 frequency"] = "2450000000",
      ["iio:device0 OUTPUT altvoltage1 powerdown"] = "0",
      ["iio:device0 in_out_voltage_filter_fir_en"] = "0",
      ["iio:device0 filter_fir_config"] = "",
      ["iio:device2 INPUT voltage0 sampling_frequency"] = "30720000",
      ["iio:device3 OUTPUT voltage0 sampling_frequency"] = "30720000",
    };

    public readonly List<string> Writes = [];
    public readonly List<string> Commands = [];

    // a program that is receiving keeps the others out
    public bool Busy;

    public const string Context =
      "<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
      "<!DOCTYPE context [<!ELEMENT context (device | context-attribute)*><!ELEMENT context-attribute EMPTY>" +
      "<!ELEMENT device (channel | attribute)*><!ELEMENT channel (scan-element?, attribute*)><!ELEMENT attribute EMPTY><!ELEMENT scan-element EMPTY>" +
      "<!ATTLIST context name CDATA #REQUIRED description CDATA #IMPLIED><!ATTLIST context-attribute name CDATA #REQUIRED value CDATA #REQUIRED>" +
      "<!ATTLIST device id CDATA #REQUIRED name CDATA #IMPLIED><!ATTLIST channel id CDATA #REQUIRED type (input|output) #REQUIRED name CDATA #IMPLIED>" +
      "<!ATTLIST scan-element index CDATA #REQUIRED format CDATA #REQUIRED><!ATTLIST attribute name CDATA #REQUIRED>]>" +
      "<context name=\"network\" description=\"127.0.0.77 Linux (none) 4.19.0\" >" +
      "<context-attribute name=\"hw_model\" value=\"Analog Devices PlutoSDR Rev.C (Z7010-AD9364)\" />" +
      "<context-attribute name=\"ad9361-phy,model\" value=\"ad9364\" />" +
      "<device id=\"iio:device0\" name=\"ad9361-phy\" >" +
      "<channel id=\"altvoltage0\" name=\"RX_LO\" type=\"output\" ><attribute name=\"frequency\" /><attribute name=\"frequency_available\" /><attribute name=\"powerdown\" /></channel>" +
      "<channel id=\"altvoltage1\" name=\"TX_LO\" type=\"output\" ><attribute name=\"frequency\" /><attribute name=\"powerdown\" /></channel>" +
      "<channel id=\"voltage0\" type=\"output\" ><attribute name=\"sampling_frequency\" /><attribute name=\"rf_port_select\" /><attribute name=\"hardwaregain\" /></channel>" +
      "<channel id=\"voltage0\" type=\"input\" ><attribute name=\"sampling_frequency\" /><attribute name=\"rf_bandwidth\" /><attribute name=\"hardwaregain\" /><attribute name=\"gain_control_mode\" /><attribute name=\"rf_port_select\" /></channel>" +
      "<attribute name=\"in_out_voltage_filter_fir_en\" /><attribute name=\"filter_fir_config\" /></device>" +
      "<device id=\"iio:device2\" name=\"cf-ad9361-lpc\" >" +
      "<channel id=\"voltage0\" type=\"input\" ><scan-element index=\"0\" format=\"le:S12/16&gt;&gt;0\" /><attribute name=\"sampling_frequency\" /></channel>" +
      "<channel id=\"voltage1\" type=\"input\" ><scan-element index=\"1\" format=\"le:S12/16&gt;&gt;0\" /></channel></device>" +
      "<device id=\"iio:device3\" name=\"cf-ad9361-dds-core-lpc\" >" +
      "<channel id=\"voltage0\" type=\"output\" ><scan-element index=\"0\" format=\"le:S16/16&gt;&gt;0\" /><attribute name=\"sampling_frequency\" /></channel>" +
      "<channel id=\"voltage1\" type=\"output\" ><scan-element index=\"1\" format=\"le:S16/16&gt;&gt;0\" /></channel></device>" +
      "</context>";

    public FakeIiod()
    {
      Listener.Start();
      new Thread(Accept) { IsBackground = true }.Start();
    }

    public string Get(string key) { lock (Values) return Values[key]; }
    public string[] GetWrites() { lock (Values) return Writes.ToArray(); }
    public string[] GetCommands() { lock (Values) return Commands.ToArray(); }

    // the network cable is pulled out
    public void Dispose()
    {
      Listener.Stop();
      lock (Clients) foreach (var client in Clients) client.Dispose();
    }

    private void Accept()
    {
      try
      {
        while (true)
        {
          var client = Listener.AcceptTcpClient();
          lock (Clients) Clients.Add(client);
          new Thread(() => Serve(client)) { IsBackground = true }.Start();
        }
      }
      catch (Exception ex) when (ex is SocketException or ObjectDisposedException or InvalidOperationException) { }
    }

    private void Serve(TcpClient client)
    {
      try
      {
        client.NoDelay = true;
        var stream = client.GetStream();
        while (ReadLine(stream) is string line)
          if (line.Length > 0 && !Execute(stream, line)) break;
      }
      catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException) { }
      client.Dispose();
    }

    private static string? ReadLine(NetworkStream stream)
    {
      var line = new StringBuilder();
      while (true)
      {
        int c = stream.ReadByte();
        if (c < 0) return null;
        if (c == '\n') return line.ToString().Trim();
        line.Append((char)c);
      }
    }

    private bool Execute(NetworkStream stream, string line)
    {
      lock (Values) Commands.Add(line);
      string[] parts = line.Split(' ');

      switch (parts[0])
      {
        case "VERSION": Reply(stream, "0.25.v0.25  \n"); break;
        case "PRINT": Reply(stream, $"{Context.Length}\n{Context}\n"); break;
        case "TIMEOUT" or "SET" or "CLOSE": Reply(stream, "0\n"); break;
        case "OPEN": Reply(stream, Busy ? "-16\n" : "0\n"); break;
        case "READBUF": SendSamples(stream, int.Parse(parts[2])); break;
        case "EXIT": return false;

        case "READ":
          string? value;
          lock (Values) Values.TryGetValue(string.Join(' ', parts[1..]), out value);
          Reply(stream, value == null ? "-2\n" : $"{value.Length + 1}\n{value}\0\n");
          break;

        case "WRITE":
          byte[] data = new byte[int.Parse(parts[^1])];
          stream.ReadExactly(data);
          Reply(stream, $"{Write(string.Join(' ', parts[1..^1]), Encoding.ASCII.GetString(data).TrimEnd('\0'), data.Length)}\n");
          break;

        default: Reply(stream, "-22\n"); break;
      }
      return true;
    }

    private int Write(string key, string value, int length)
    {
      lock (Values)
      {
        Writes.Add($"{key}={value}");
        if (!Values.ContainsKey(key)) return -2;

        // same as the radio does, refuse a gain that is not in the table for the frequency
        if (key == "iio:device0 INPUT voltage0 hardwaregain" &&
          double.Parse(value) > AntSdr.GetMaxGain(double.Parse(Values["iio:device0 OUTPUT altvoltage0 frequency"]))) return -22;

        Values[key] = value;
        return length;
      }
    }

    private static void Reply(NetworkStream stream, string text) => stream.Write(Encoding.ASCII.GetBytes(text));

    // a tone at 1/8 of the sampling rate and half of the full scale, at the speed of the radio
    private readonly Stopwatch Clock = Stopwatch.StartNew();

    private void SendSamples(NetworkStream stream, int byteCount)
    {
      double rate = double.Parse(Get("iio:device2 INPUT voltage0 sampling_frequency"));
      short[] samples = new short[byteCount / 2];
      for (int i = 0; i < samples.Length; i += 2)
      {
        double phase = Math.PI / 4 * (SampleIndex++ % 8);
        samples[i] = (short)(1024 * Math.Cos(phase));
        samples[i + 1] = (short)(1024 * Math.Sin(phase));
      }

      int delay = (int)(1000 * SampleIndex / rate - Clock.ElapsedMilliseconds);
      if (delay > 0) Thread.Sleep(Math.Min(delay, 100));

      byte[] bytes = new byte[byteCount];
      Buffer.BlockCopy(samples, 0, bytes, 0, byteCount);
      Reply(stream, $"{byteCount}\n00000003\n");
      stream.Write(bytes);
    }
  }
}
