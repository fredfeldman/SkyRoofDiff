using System.ComponentModel;
using System.Runtime.InteropServices;
using Newtonsoft.Json;
using Serilog;
using SkyRoof;
using static VE3NEA.NativeSoapySdr;

namespace VE3NEA
{
  public class SoapySdrDeviceInfo
  {
    private IntPtr Device;
    internal bool Present;

    // for the list of devices, not saved
    [JsonIgnore]
    public bool IsPresent => Present;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Name { get => KwArgs.GetValueOrDefault("label") ?? "<no label>"; }
    public SoapySdrArgs KwArgs = null!;
    public SdrProperties Properties = new();

    public SoapySDRRange[] FrequencyRange = null!, SampleRateRange = null!, BandwidthRange = null!;
    public SoapySDRRange GainRange;

    public double SampleRate;
    public double MaxBandwidth;
    public double HardwareBandwidth;
    public double Frequency;
    public double Gain;
    public double Ppm => GetPpm();

    // the radio may be on a remote computer
    [JsonIgnore]
    public bool IsBladeRf => HasDriver("bladerf");
    [JsonIgnore]
    public bool IsHackRf => HasDriver("hackrf");
    // entered by its network address
    [JsonIgnore]
    public bool IsAntSdr => KwArgs.ContainsKey(AntSdr.ADDRESS_KEY);
    private bool HasDriver(string name) => KwArgs.GetValueOrDefault("driver") == name || KwArgs.GetValueOrDefault("remote:driver") == name;

    // the settings of the BladeRF that make sense in a receiver. The driver has others that erase or overwrite
    // the flash memory of the radio, reset it, or replace the factory calibration of its clock. SkyRoof writes
    // all settings when the SDR is started, so those must be neither shown nor written
    private static readonly string[] BladeRfSettings = ["xb200", "sampling_mode", "biastee_rx"];
    internal bool IsSettingAllowed(string key) => !IsBladeRf || BladeRfSettings.Contains(key);

    public SoapySdrDeviceInfo() { }

    public SoapySdrDeviceInfo(SoapySdrArgs kwArgs)
    {
      KwArgs = kwArgs;
      if (KwArgs.GetValueOrDefault("driver") == "bladerf") RemoveUsbAddress();

      try
      {
        Device = SoapySdr.CreateDevice(kwArgs);
        ReadCapabilities();
        ReadProperties();

        Present = true;
      }
      catch (Exception ex)
      {
        Log.Error(ex, $"Failed to create SoapySdr device for {JsonConvert.SerializeObject(kwArgs)}");
      }
      finally
      {
        SoapySdr.ReleaseDevice(Device);
        Device = IntPtr.Zero;
      }
    }

    public void ValidateRateAndBandwidth()
    {
      SampleRate = GetBestMatch(SampleRateRange, SampleRate);

      // max bandwidth <= 0.9 rate
      MaxBandwidth = Math.Min(SdrConst.MAX_BANDWIDTH, MaxBandwidth);
      MaxBandwidth = Math.Min(0.9 * SampleRate, MaxBandwidth);

      // hardware filter bandwidth (could be initially 0)
      HardwareBandwidth = Math.Max(HardwareBandwidth, 1.1 * MaxBandwidth);
      HardwareBandwidth = GetBestMatch(BandwidthRange, HardwareBandwidth);
    }




    //----------------------------------------------------------------------------------------------
    //                                 private methods
    //----------------------------------------------------------------------------------------------

    // the USB address and the number of the BladeRF change when it is plugged into another port, then the saved
    // device would not be found. The serial number is enough to find it
    private void RemoveUsbAddress()
    {
      string instance = KwArgs.GetValueOrDefault("instance") ?? "";
      KwArgs.Remove("device");
      KwArgs.Remove("instance");
      if (KwArgs.TryGetValue("label", out string? label)) KwArgs["label"] = label.Replace($" #{instance} ", " ");
    }

    private void ReadCapabilities()
    {
      // the gain range of the BladeRF depends on the frequency, and it starts at 2.4 GHz
      if (IsBladeRf)
      {
        SoapySDRDevice_setFrequency(Device, Direction.Rx, 0, SdrConst.UHF_CENTER_FREQUENCY, IntPtr.Zero);
        SoapySdr.CheckError();
      }

      // gain range
      GainRange = SoapySDRDevice_getGainRange(Device, Direction.Rx, 0);

      // frequency range
      IntPtr ptr, length;
      ptr = SoapySDRDevice_getFrequencyRange(Device, Direction.Rx, 0, out length);
      SoapySdr.CheckError();
      FrequencyRange = SoapySdrHelper.MarshalRangeArray(ptr, length);

      // sampling rate range
      ptr = SoapySDRDevice_getSampleRateRange(Device, Direction.Rx, 0, out length);
      SoapySdr.CheckError();
      SampleRateRange = SoapySdrHelper.MarshalRangeArray(ptr, length);

      // bandwidth range
      ptr = SoapySDRDevice_getBandwidthRange(Device, Direction.Rx, 0, out length);
      SoapySdr.CheckError();
      BandwidthRange = SoapySdrHelper.MarshalRangeArray(ptr, length);

      // initial values
      SampleRate = SoapySDRDevice_getSampleRate(Device, Direction.Rx, 0);
      SoapySdr.CheckError();
      HardwareBandwidth = SoapySDRDevice_getBandwidth(Device, Direction.Rx, 0);
      SoapySdr.CheckError();
      // these start with a filter much wider than the sampling rate, let ValidateRateAndBandwidth choose it
      if (IsBladeRf || IsAntSdr) HardwareBandwidth = 0;
      Frequency = SoapySDRDevice_getFrequency(Device, Direction.Rx, 0);
      SoapySdr.CheckError();
      Gain = SoapySDRDevice_getGain(Device, Direction.Rx, 0);
      SoapySdr.CheckError();
    }

    private void ReadProperties()
    {
      Properties.Clear();

      // common properties

      // antenna
      AddCommonProperty(
        SoapySDRArgInfoType.String,
        "Antenna",
        "Antenna Input Selection",
        GetAntenna(Device, Direction.Rx, 0),
        ListAntennas(Direction.Rx, 0));

      // DC offset
      if (SoapySDRDevice_hasDCOffsetMode(Device, Direction.Rx, 0))
        AddCommonProperty(
          SoapySDRArgInfoType.Bool,
          "DCOffsetMode",
          "Automatic frontend DC offset correction",
          SoapySDRDevice_getDCOffsetMode(Device, Direction.Rx, 0) ? "true" : "false");

      // IQ balance
      if (SoapySDRDevice_hasIQBalanceMode(Device, Direction.Rx, 0))
        AddCommonProperty(
          SoapySDRArgInfoType.Bool,
          "IQBalanceMode",
          "Automatic frontend IQ balance correction",
           SoapySDRDevice_getIQBalanceMode(Device, Direction.Rx, 0) ? "true" : "false");

      // AGC
      if (SoapySDRDevice_hasGainMode(Device, Direction.Rx, 0))
        AddCommonProperty(
          SoapySDRArgInfoType.Bool,
          "AGC",
          "Automatic gain control on the chain",
           "false" //SoapySDRDevice_getGainMode(Device, Direction.Rx, 0) ? "true" : "false"                   
           );

      // PPM
      AddCommonProperty(
        SoapySDRArgInfoType.Float,
        "PPM",
        "SDR clock correction, Parts Per Million",
        "0");

      // Single Gain
      AddCommonProperty(
        SoapySDRArgInfoType.Bool,
        "Single Gain",
        "When true, gain is controlled by a slider, individual stage gains are ignored",
        "true");


      // model-specific properties

      var ptr = SoapySDRDevice_getSettingInfo(Device, out nint length);
      SoapySdr.CheckError();
      var argsInfo = SoapySdrHelper.MarshalArgsInfoArray(ptr, length).Where(s => IsSettingAllowed(s.Key));

      var properties = argsInfo.Select(s => new SdrProperty(s, ReadSetting(s.Key), "Model-specific")).ToList();
      foreach (SdrProperty p in properties) Properties.Add(p);

      // gains
      var gainNames = ListGains(Direction.Rx, 0);
      foreach (string gainName in gainNames)
      {
        AddCommonProperty(
          SoapySDRArgInfoType.Float,
          gainName,
          "",
           SoapySDRDevice_getGainElement(Device, Direction.Rx, 0, gainName).ToString(),
           null,
           SoapySDRDevice_getGainElementRange(Device, Direction.Rx, 0, gainName));
        Properties.Last().Category = "Stage Gains";
      }
    }

    private void AddCommonProperty(SoapySDRArgInfoType type, string name, string description, 
      string value, Dictionary<string, string>? options = null, SoapySDRRange range = new())
    {
      var argInfo = new SoapySDRArgInfo();
      argInfo.Type =type;
      argInfo.Name = name;
      argInfo.Description = description;
      argInfo.Options = options ?? new(); 
      argInfo.Range = range;

      var property = new SdrProperty(argInfo, value, "Common");
      Properties.Add(property);
    }

    private string ReadSetting(string key)
    {
      IntPtr ptr = SoapySDRDevice_readSetting(Device, key);
      SoapySdr.CheckError();
      return Marshal.PtrToStringAnsi(ptr) ?? "";
    }

    private Dictionary<string, string>? ListAntennas(Direction rx, int v)
    {
      var ptr = SoapySDRDevice_listAntennas(Device, Direction.Rx, 0, out nint length);
      SoapySdr.CheckError();
      var values = SoapySdrHelper.MarshalStringArray(ptr, length);
      return values.ToDictionary(item => item);
    }

    private static string GetAntenna(IntPtr device, Direction direction, nint channel)
    {
      IntPtr ptr = SoapySDRDevice_getAntenna(device, direction, channel);
      SoapySdr.CheckError();
      return Marshal.PtrToStringAnsi(ptr) ?? "";
    }

    private string[] ListGains(Direction rx, int v)
    {
      var ptr = SoapySDRDevice_listGains(Device, Direction.Rx, 0, out nint count);
      SoapySdr.CheckError();
      return SoapySdrHelper.MarshalStringArray(ptr, count);
    }

    private double GetPpm()
    {
      return double.Parse(Properties.Find(p => p.Name == "PPM")!.Value);
    }

    private double GetBestMatch(SoapySDRRange[] ranges, double value)
    {
      if (ranges.Length == 0) return value;

      double result = 0;

      // is requested value supported?
      if (ranges.Any(r => value >= r.minimum && value <= r.maximum))
        result = value;

      // if not supported, find the lowest supported above the requested value
      if (result == 0)
        result = ranges.Select(range => range.minimum).Where(v => v > value).DefaultIfEmpty().Min();

      // if not found, use the highest suported (which is below the requested value)
      if (result == 0)
        result = ranges.Select(range => range.maximum).Max();

      return result;
    }
  }
}
