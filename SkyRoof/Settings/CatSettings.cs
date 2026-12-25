using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using VE3NEA;

namespace SkyRoof
{
  public interface IControlEngineSettings
  {
    public int Delay {get; set; }
    public bool LogTraffic { get; set; }
    public int SendTimeout { get; set; }
    public int ReceiveTimeout { get; set; }
    public int ReconnectDelay { get; set; }
  }

  public enum CatConnection
  {
    [Description("rigctld / skycatd")]
    Rigctld,

    [Description("IC-9700 network")]
    Ic9700Network,
  }

  public class CatSettings : IControlEngineSettings
  {
    [Description("Delay between the command cycles")]
    [DisplayName("Delay (ms)")]
    [DefaultValue(100)]
    public int Delay { get; set; } = 500;

    [DisplayName("Log Traffic")]
    [Description("Log command traffic for debugging")]
    [DefaultValue(false)]
    public bool LogTraffic { get; set; }

    [DisplayName("Send Timeout")]
    [Description("TCP send timeout in milliseconds")]
    [DefaultValue(1000)]
    public int SendTimeout { get; set; } = 1000;

    [DisplayName("Receive Timeout")]
    [Description("TCP receive timeout in milliseconds. Increase for high-latency networks or remote rigctld.")]
    [DefaultValue(3000)]
    public int ReceiveTimeout { get; set; } = 3000;

    [DisplayName("Reconnect Delay")]
    [Description("Milliseconds to wait between reconnect attempts after a connection is lost.")]
    [DefaultValue(5000)]
    public int ReconnectDelay { get; set; } = 5000;

    [DefaultValue(false)]
    [DisplayName("Ignore Dial Knob")]
    [Description("Tune only from the software")]
    public bool IgnoreDialKnob { get; set; } = false;

    [DefaultValue(10)]
    [DisplayName("Tuning Step (Hz)")]
    [Description("The frequencies sent to the radio will be rounded to this step.")]
    public int TuningStep { get; set; } = 10;

    [DisplayName("RX CAT")]
    [Description("RX CAT Control via rigctld.exe, skycatd.exe or the network port of the IC-9700")]
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public CatRadioSettings RxCat { get; set; } = new();

    [DisplayName("TX CAT")]
    [Description("TX CAT Control via rigctld.exe, skycatd.exe or the network port of the IC-9700")]
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public CatRadioSettings TxCat { get; set; } = new();

    [DisplayName("IC-9700 Network")]
    [Description("Network connection to the IC-9700, used if it is selected in RX CAT or TX CAT")]
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public IcomNetworkSettings Ic9700 { get; set; } = new();

    public override string ToString() { return string.Empty; }
  }

  public class CatRadioSettings
  {
    [Description("How to connect to the radio. Host and TCP Port are used only with rigctld or skycatd, the settings of the network connection are in the IC-9700 Network section")]
    [DefaultValue(CatConnection.Rigctld)]
    [TypeConverter(typeof(EnumDescriptionConverter))]
    public CatConnection Connection { get; set; } = CatConnection.Rigctld;

    [DefaultValue("127.0.0.1")]
    [Description("rigctld host")]
    public string Host { get; set; } = "127.0.0.1";

    [DisplayName("TCP Port")]
    [Description("rigctld port")]
    [DefaultValue((ushort)4532)]
    public ushort Port { get; set; } = 4532;

    [DefaultValue(false)]
    public bool Enabled { get; set; }

    [DisplayName("Show Corrected Frequency")]
    [Description("Show the frequency with all corrections (True) or the nominal frequency (False)")]
    [DefaultValue(true)]
    public bool ShowCorrectedFrequency { get; set; } = true;

    public override string ToString() { return string.Empty; }
  }
}
