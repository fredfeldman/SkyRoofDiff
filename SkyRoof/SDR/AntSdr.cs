using System.Globalization;
using System.Net.Sockets;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Serilog;

namespace VE3NEA
{
  // what the radio says about itself
  public record AntSdrInfo(string Model, string Chip, double MinFrequency, double MaxFrequency);




  //------------------------------------------------------------------------------------------------
  //                                          AntSdr
  //------------------------------------------------------------------------------------------------

  // The MicroPhase AntSDR E200 with its IIO firmware is a PlutoSDR on the network, the SoapySDR module of the PlutoSDR
  // receives from it. The radio is entered by its address. This class asks the server in the radio (iiod) what is there
  // before the module is used: the module is slow to give up when nothing answers, and does not tell what is wrong
  public static class AntSdr
  {
    public const string DefaultAddress = "192.168.1.10";
    public const int DEFAULT_PORT = 30431;

    // marks the devices that were entered by address
    public const string ADDRESS_KEY = "address";

    // the radio sends no more than about 15 MS/s, over 12.5 MS/s samples are lost
    public const double MAX_SAMPLE_RATE = 12_500_000;

    private const int REPLY_TIMEOUT = 3000;

    // Windows takes 2 s to report a refused connection
    private const int CONNECT_TIMEOUT = 3000;

    // "host" or libiio's "ip:host". The port is fixed: not all versions of libiio accept another one
    public static string ParseAddress(string text)
    {
      string address = text.Trim();
      if (address.StartsWith("ip:", StringComparison.OrdinalIgnoreCase)) address = address[3..];

      if (Uri.CheckHostName(address) is not (UriHostNameType.IPv4 or UriHostNameType.Dns))
        throw new Exception($"\"{text}\" is not a network address. Enter one like {DefaultAddress}.");

      return address;
    }

    // the uri and not the hostname: with a hostname, the module opens a PlutoSDR on the USB if there is one
    public static SoapySdrArgs CreateArgs(string address) => new()
    {
      ["driver"] = "plutosdr",
      ["uri"] = $"ip:{address}",
      [ADDRESS_KEY] = address,
      ["label"] = $"AntSDR E200 {address}",
    };

    // the gain tables of the AD936x
    public static double GetMaxGain(double frequency) => frequency < 1_300_000_000 ? 73 : frequency < 4_000_000_000 ? 71 : 62;

    // throws an exception with a message for the user if the radio cannot be used
    public static SoapySdrDeviceInfo CreateDeviceInfo(string text)
    {
      string address = ParseAddress(text);
      var antSdrInfo = Probe(address);
      Log.Information($"AntSDR at {address}: {antSdrInfo}");

      var info = new SoapySdrDeviceInfo(CreateArgs(address));
      if (!info.Present) throw new Exception($"The radio at {address} was found but could not be opened.");

      // the module reports fixed ranges
      info.FrequencyRange = [new() { minimum = antSdrInfo.MinFrequency, maximum = antSdrInfo.MaxFrequency }];
      info.SampleRateRange = info.SampleRateRange.Where(r => r.minimum < MAX_SAMPLE_RATE)
        .Select(r => r with { maximum = Math.Min(r.maximum, MAX_SAMPLE_RATE) }).ToArray();

      return info;
    }

    // only reads, does not disturb a program that is receiving
    public static AntSdrInfo Probe(string address)
    {
      try
      {
        using var client = Connect(address);
        var stream = client.GetStream();

        Send(stream, "PRINT");
        var context = ParseContext(ReadText(stream) ?? throw new FormatException());

        Send(stream, $"READ {context.PhyId} OUTPUT altvoltage0 frequency_available");
        var (min, max) = ParseRange(ReadText(stream)) ?? (context.Chip.StartsWith("AD9363") ? (325e6, 3800e6) : (70e6, 6000e6));

        return new(context.Model, context.Chip, min, max);
      }
      catch (Exception ex) when (ex is IOException or FormatException or XmlException or OverflowException)
      {
        throw new Exception($"The device at {address} does not answer like an AntSDR.", ex);
      }
    }

    // when its stream is closed, the module turns the receiver of the radio off. Programs that do not expect that would
    // receive nothing until the radio is restarted
    public static void TurnReceiverOn(string address)
    {
      try
      {
        using var client = Connect(address);
        var stream = client.GetStream();

        Send(stream, "PRINT");
        var context = ParseContext(ReadText(stream) ?? throw new FormatException());

        Send(stream, $"WRITE {context.PhyId} OUTPUT altvoltage0 powerdown 2\r\n0\0", false);
        ReadNumber(stream);
      }
      catch (Exception ex)
      {
        Log.Error(ex, "Could not leave the receiver of the AntSDR on");
      }
    }




    //----------------------------------------------------------------------------------------------
    //                                       connection
    //----------------------------------------------------------------------------------------------
    private static TcpClient Connect(string address)
    {
      var client = new TcpClient { NoDelay = true };
      try
      {
        using var timeout = new CancellationTokenSource(CONNECT_TIMEOUT);
        // in another thread, waiting for it here would block the messages of the window otherwise
        Task.Run(() => client.ConnectAsync(address, DEFAULT_PORT, timeout.Token).AsTask()).GetAwaiter().GetResult();
        client.ReceiveTimeout = client.SendTimeout = REPLY_TIMEOUT;
        return client;
      }
      catch (Exception ex)
      {
        client.Dispose();
        if (ex is not (SocketException or OperationCanceledException)) throw;

        throw new Exception((ex as SocketException)?.SocketErrorCode switch
        {
          SocketError.ConnectionRefused => $"There is a device at {address}, but its IIO server does not answer. " +
            "The AntSDR needs its IIO firmware, with the UHD firmware it cannot be used.",
          SocketError.HostNotFound or SocketError.NoData => $"There is no device named \"{address}\" on the network.",
          _ => $"No AntSDR answers at {address}. Check its power, the network cable and the address. " +
            "The network adapter of the computer must have an address in the same range.",
        }, ex);
      }
    }

    private static void Send(NetworkStream stream, string command, bool addNewLine = true)
    {
      stream.Write(Encoding.ASCII.GetBytes(addNewLine ? command + "\r\n" : command));
    }

    private static int ReadNumber(NetworkStream stream)
    {
      var line = new StringBuilder();
      while (true)
      {
        int c = stream.ReadByte();
        if (c < 0) throw new EndOfStreamException();
        if (c == '\n') return int.Parse(line.ToString().Trim(), CultureInfo.InvariantCulture);
        if (line.Length > 20) throw new FormatException();
        line.Append((char)c);
      }
    }

    // the length, or a negative error code, comes first. The text is followed by a new line
    private static string? ReadText(NetworkStream stream)
    {
      const int MAX_LENGTH = 1 << 24;

      int length = ReadNumber(stream);
      if (length < 0) return null;
      if (length > MAX_LENGTH) throw new FormatException();

      byte[] bytes = new byte[length + 1];
      stream.ReadExactly(bytes);
      return Encoding.UTF8.GetString(bytes, 0, length).TrimEnd('\0', '\n', '\r', ' ');
    }




    //----------------------------------------------------------------------------------------------
    //                                         parsing
    //----------------------------------------------------------------------------------------------
    public static (string Model, string Chip, string PhyId) ParseContext(string xml)
    {
      // the text starts with its own DTD
      using var reader = XmlReader.Create(new StringReader(xml), new() { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
      var root = XElement.Load(reader);

      string GetAttribute(string name) => root.Elements("context-attribute")
        .FirstOrDefault(e => (string?)e.Attribute("name") == name)?.Attribute("value")?.Value ?? "";

      string? GetDeviceId(string name) => root.Elements("device")
        .FirstOrDefault(e => (string?)e.Attribute("name") == name)?.Attribute("id")?.Value;

      string? phyId = GetDeviceId("ad9361-phy");
      if (phyId == null || GetDeviceId("cf-ad9361-lpc") == null)
        throw new Exception("The device at this address is not an AntSDR, it has no AD936x receiver.");

      return (GetAttribute("hw_model"), GetAttribute("ad9361-phy,model").ToUpperInvariant(), phyId);
    }

    // "[70000000 1 6000000000]": lowest, step, highest
    public static (double, double)? ParseRange(string? text)
    {
      var parts = (text ?? "").Trim('[', ']', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries);
      if (parts.Length != 3) return null;
      if (!double.TryParse(parts[0], CultureInfo.InvariantCulture, out double min)) return null;
      if (!double.TryParse(parts[2], CultureInfo.InvariantCulture, out double max)) return null;
      return max > min ? (min, max) : null;
    }
  }
}
