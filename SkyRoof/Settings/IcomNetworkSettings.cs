using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Serilog;

namespace SkyRoof
{
  public class IcomNetworkSettings
  {
    public const ushort DefaultControlPort = 50001;
    public const ushort DefaultCivPort = 50002;
    public const ushort DefaultAudioPort = 50003;

    [DisplayName("Address")]
    [Description("IP address or host name of the radio, see MENU / SET / Network / IP Address in the radio")]
    [DefaultValue("")]
    public string Host { get; set; } = "";

    [DisplayName("Control Port (UDP)")]
    [Description("Same as MENU / SET / Network / Control Port (UDP) in the radio")]
    [DefaultValue(DefaultControlPort)]
    public ushort ControlPort { get; set; } = DefaultControlPort;

    [DisplayName("Serial Port (UDP)")]
    [Description("Port of the CI-V commands, same as MENU / SET / Network / Serial Port (UDP) in the radio")]
    [DefaultValue(DefaultCivPort)]
    public ushort CivPort { get; set; } = DefaultCivPort;

    [DisplayName("Audio Port (UDP)")]
    [Description("Same as MENU / SET / Network / Audio Port (UDP) in the radio")]
    [DefaultValue(DefaultAudioPort)]
    public ushort AudioPort { get; set; } = DefaultAudioPort;

    [DisplayName("User Name")]
    [Description("Same as MENU / SET / Network / Network User1 (ID) in the radio")]
    [DefaultValue("")]
    public string UserName { get; set; } = "";

    [Description("Same as the password of Network User1 in the radio. It is encrypted for your Windows account, enter it again on another computer")]
    [DefaultValue("")]
    [PasswordPropertyText(true)]
    [JsonIgnore]
    public string Password { get => Decrypt(EncryptedPassword); set => EncryptedPassword = Encrypt(value); }

    [Browsable(false)]
    public string EncryptedPassword { get; set; } = "";

    [DisplayName("Receive Audio")]
    [Description("Play the audio received by the radio on the Speaker Audio Device. Only when RX CAT uses the IC-9700 network connection")]
    [DefaultValue(true)]
    public bool ReceiveAudio { get; set; } = true;

    public override string ToString() { return string.Empty; }

    private static string Encrypt(string? password)
    {
      if (string.IsNullOrEmpty(password)) return "";
      return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(password), null, DataProtectionScope.CurrentUser));
    }

    // empty if the settings are from another computer or Windows account
    private static string Decrypt(string? encrypted)
    {
      if (string.IsNullOrEmpty(encrypted)) return "";

      try
      {
        return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(encrypted), null, DataProtectionScope.CurrentUser));
      }
      catch (Exception ex) when (ex is CryptographicException or FormatException)
      {
        Log.Warning("Unable to decrypt the IC-9700 network password, enter it again in the Settings");
        return "";
      }
    }
  }
}
