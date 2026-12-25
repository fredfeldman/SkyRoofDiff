using System.ComponentModel;

namespace SkyRoof
{
  public class ReceptionLogSettings
  {
    [DisplayName("Enabled")]
    [Description("Keep a log of the satellites whose signals have been received")]
    [DefaultValue(true)]
    public bool Enabled { get; set; } = true;

    [DisplayName("Log Undecoded Signals")]
    [Description("Log the signals on the frequency of the selected satellite even if nothing is decoded from them")]
    [DefaultValue(true)]
    public bool LogUndecoded { get; set; } = true;

    [DisplayName("Minimum Signal, dB")]
    [Description("The lowest level above the noise at which an undecoded signal is logged. Increase it if noise gets into the log")]
    [DefaultValue(5d)]
    public double MinSignalDb { get; set; } = 5;

    public override string ToString() { return string.Empty; }
  }
}
