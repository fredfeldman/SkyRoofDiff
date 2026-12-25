using System.Globalization;

namespace SkyRoof
{
  // Executes the commands that CatControlEngine sends to skycatd, using the CI-V commands of the IC-9700. The replies are
  // the same as those of skycatd. The CI-V commands are from the IC-9700.json file of SkyCAT (MIT license),
  // https://github.com/VE3NEA/SkyCAT, except that the settings of the USB and COM ports are not changed
  public class Ic9700Commands(Func<byte[], byte[]> exchange)
  {
    private const string Done = "RPRT 0\n";
    private const string NotImplemented = "RPRT -4\n";
    private const string Refused = "RPRT -9\n";

    private const byte MainBand = 0;
    private const byte SubBand = 1;

    private OperatingMode OperatingMode = OperatingMode.Simplex;
    private bool IsDuplex => OperatingMode == OperatingMode.Duplex;




    //----------------------------------------------------------------------------------------------
    //                                      capabilities
    //----------------------------------------------------------------------------------------------
    private static readonly CatAction[] Ptt = [CatAction.read_ptt, CatAction.write_ptt_on, CatAction.write_ptt_off];
    private static readonly CatAction[] Ctcss = [CatAction.write_ctcss_tone, CatAction.enable_ctcss, CatAction.disable_ctcss];
    private static readonly CatAction[] Rx = [CatAction.read_rx_frequency, CatAction.write_rx_frequency, CatAction.write_rx_mode];
    private static readonly CatAction[] Tx = [CatAction.read_tx_frequency, CatAction.write_tx_frequency, CatAction.write_tx_mode];

    public static RadioCapabilities GetCapabilities()
    {
      return new()
      {
        model = "IC-9700",
        cross_band_split = false,

        simplex = new()
        {
          when_setting_up = [CatAction.setup, .. Ptt, .. Ctcss, .. Rx],
          when_receiving = [.. Ptt, .. Ctcss, .. Rx],
          when_transmitting = [.. Ptt, .. Ctcss, .. Tx],
        },

        split = new()
        {
          when_setting_up = [CatAction.setup, .. Ptt, .. Rx, .. Tx],
          when_receiving = [.. Ptt, .. Rx, .. Tx],
          when_transmitting = [.. Ptt, .. Rx, .. Tx],
        },

        duplex = new()
        {
          when_setting_up = [CatAction.setup, .. Ptt, .. Ctcss, .. Rx, .. Tx],
          when_receiving = [.. Ptt, .. Ctcss, .. Rx, .. Tx],
          when_transmitting = [.. Ptt, .. Ctcss, .. Rx, .. Tx],
        },
      };
    }




    //----------------------------------------------------------------------------------------------
    //                                        execute
    //----------------------------------------------------------------------------------------------
    public string Execute(string command)
    {
      var words = command.Split(' ');

      switch (words[0])
      {
        case "U" when words[1] == "TONE": return ToReply(SelectTxBand() && Write(0x16, 0x42, (byte)(words[2] == "1" ? 1 : 0)));
        case "U" when Enum.TryParse(words[1], out OperatingMode mode): return ToReply(SetUp(mode));

        case "f": return ReadFrequency(false);
        case "i": return ReadFrequency(true);
        case "F": return ToReply(WriteFrequency(false, ParseNumber(words[1])));
        case "I": return ToReply(WriteFrequency(true, ParseNumber(words[1])));

        case "M": return ToReply(WriteMode(false, Enum.Parse<Slicer.Mode>(words[1])));
        case "X": return ToReply(WriteMode(true, Enum.Parse<Slicer.Mode>(words[1])));

        case "t": return $"{Read([0x1C, 0x00], 1)[0]}\n";
        case "T": return ToReply(Write(0x1C, 0x00, (byte)(words[1] == "1" ? 1 : 0)));

        // the tone is in the tenths of Hz, the highest digits are first
        case "C": return ToReply(SelectTxBand() && Write([0x1B, 0x00, .. CivFrame.ToBcd(ParseNumber(words[1]), 3).Reverse()]));

        default: return NotImplemented;
      }
    }

    private static string ToReply(bool ok) => ok ? Done : Refused;
    private static long ParseNumber(string text) => long.Parse(text, CultureInfo.InvariantCulture);

    private bool Write(params byte[] command)
    {
      byte result = exchange(CivFrame.Build(command))[4];

      // the late reply to a previous command
      if (result != CivFrame.Ok && result != CivFrame.Rejected) throw new TimeoutException("Unexpected reply from the radio");

      return result == CivFrame.Ok;
    }

    // returns the data after the command. An error must not be taken for a value, e.g., for "not transmitting"
    private byte[] Read(byte[] command, int size)
    {
      var reply = exchange(CivFrame.Build(command));
      var data = CivFrame.GetData(reply);
      int start = command.Length - 1;

      if (reply[4] != command[0] || data.Length != start + size) throw new TimeoutException("Unexpected reply from the radio");
      return data[start..];
    }




    //----------------------------------------------------------------------------------------------
    //                                       commands
    //----------------------------------------------------------------------------------------------
    // in the satellite mode the radio receives on the main band and transmits on the sub band
    private bool SetUp(OperatingMode mode)
    {
      OperatingMode = mode;

      if (!IsDuplex && !Write(0x16, 0x5A, 0)) return false;

      // dual watch off, may be refused
      Write(0x16, 0x59, 0);

      // auto repeater off, it would change the CTCSS tone. Only some regional versions of the radio have it
      Write(0x1A, 0x05, 0x00, 0x47, 0);

      if (!SetSplit()) return false;
      return !IsDuplex || Write(0x16, 0x5A, 1);
    }

    private bool SetSplit() => Write(0x0F, (byte)(OperatingMode == OperatingMode.Split ? 1 : 0));

    private bool SelectBand(bool tx) => Write(0x07, 0xD2, tx ? SubBand : MainBand);
    private bool SelectTxBand() => !IsDuplex || SelectBand(true);

    // the VFO in the commands 25h and 26h: selected or not selected
    private byte GetVfo(bool tx) => (byte)(OperatingMode == OperatingMode.Split && tx ? 1 : 0);

    private string ReadFrequency(bool tx)
    {
      if (IsDuplex && !SelectBand(tx)) return Refused;

      // in the simplex mode, the frequency that the radio transmits on is read when it transmits
      var data = IsDuplex || OperatingMode == OperatingMode.Simplex && tx ? Read([0x03], 5) : Read([0x25, GetVfo(tx)], 5);
      return $"{CivFrame.FromBcd(data)}\n";
    }

    private bool WriteFrequency(bool tx, long frequency)
    {
      var data = CivFrame.ToBcd(frequency, 5);

      if (IsDuplex)
      {
        if (SelectBand(tx) && Write([0x05, .. data])) return true;

        // the other band may already be on this frequency range, swap the bands
        return Write(0x07, 0xB0) && SelectBand(tx) && Write([0x05, .. data]);
      }

      bool ok = OperatingMode == OperatingMode.Simplex && tx ? Write([0x05, .. data]) : Write([0x25, GetVfo(tx), .. data]);
      return ok && SetSplit();
    }

    private bool WriteMode(bool tx, Slicer.Mode mode)
    {
      byte code = mode switch
      {
        Slicer.Mode.LSB or Slicer.Mode.LSB_D => 0,
        Slicer.Mode.USB or Slicer.Mode.USB_D => 1,
        Slicer.Mode.CW => 3,
        _ => 5,
      };
      byte isData = (byte)(mode is Slicer.Mode.LSB_D or Slicer.Mode.USB_D or Slicer.Mode.FM_D ? 1 : 0);

      // the last byte is the filter, FIL1
      if (!IsDuplex) return Write(0x26, GetVfo(tx), code, isData, 1);
      return SelectBand(tx) && Write(0x06, code, 1) && Write(0x1A, 0x06, isData, isData);
    }
  }
}
