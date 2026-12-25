using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using System.Xml.Linq;
using MathNet.Numerics;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Serilog;
using static VE3NEA.NativeSoapySdr;

namespace VE3NEA
{
  public class SoapySdrDevice : IDisposable
  {
    private IntPtr Device;
    private SoapySdrStream? Stream;
    private Thread? Thread;

    public readonly SoapySdrDeviceInfo Info;
    private bool Started;
    private bool Stopping;

    public double Frequency { get => Info.Frequency; set => SetFrequency(value); }
    public bool Enabled { get => enabled; set => SetEnabled(value); }
    public int NormalizedGain { get => GetNormalizedGain();  set => SetNormalizedGain(value); }
    public bool IsSingleGain => Info.Properties.GetByName("Single Gain")?.Value == "true";

    public bool CanChangeGain => IsSingleGain && Info.Properties.GetByName("AGC")?.Value != "true";

    private bool enabled;

    // why the SDR is not running, if known
    public string? LastError { get; private set; }

    public event EventHandler? StateChanged;
    public event EventHandler<DataEventArgs<Complex32>>? DataAvailable;


    public SoapySdrDevice(SoapySdrDeviceInfo info)
    { 
      Info = info;
    }




    //----------------------------------------------------------------------------------------------
    //                                     start / stop
    //----------------------------------------------------------------------------------------------
    private void SetEnabled(bool value)
    {
      if (value == enabled) return;
      enabled = value;

      if (value)
      {
        TryStart(true);
      }
      else
      {
        Stop();
        Started = false;
        StateChanged?.Invoke(this, EventArgs.Empty);
      }
    }

    private void TryStart(bool logErrors)
    {
      if (logErrors) Log.Information($"Starting SDR: '{Info.Name}' {JsonConvert.SerializeObject(Info)}");

      if (Info.IsAntSdr && !IsOpen()) return;

      try
      {
        Start();
        Started = true;
        LastError = null;
        Log.Information($"SDR started: {Info?.Name}");
        StateChanged?.Invoke(this, EventArgs.Empty);
      }
      catch (Exception ex)
      {
        Stop();
        Started = false;
        if (logErrors) Log.Error(ex, $"Error starting {Info?.Name}");
        if (Info!.IsAntSdr) SetLastError(ex.Message);
      }
    }

    // the AntSDR is opened in the background: the driver needs 2 seconds to open it, and a radio that is not on the network
    // takes seconds to give up. Retry is called every second, and it starts the SDR once the radio is open
    private Task<IntPtr>? Opening;

    // the driver keeps one connection for all its devices. The next one must not be opened before this one is released
    private static Task AbandonedOpening = Task.CompletedTask;

    private bool IsOpen()
    {
      if (Opening == null)
      {
        LastError ??= "Connecting...";
        var abandoned = AbandonedOpening;
        Opening = Task.Run(() =>
        {
          abandoned.Wait();
          AntSdr.Probe(Info.KwArgs[AntSdr.ADDRESS_KEY]);
          return SoapySdr.CreateDevice(Info.KwArgs);
        });
        return false;
      }

      if (!Opening.IsCompleted) return false;

      var opened = Opening;
      Opening = null;
      if (opened.IsCompletedSuccessfully) Device = opened.Result;
      else SetLastError(opened.Exception!.InnerException!.Message);
      return opened.IsCompletedSuccessfully;
    }

    private void AbandonOpening()
    {
      if (Opening == null) return;

      AbandonedOpening = Opening.ContinueWith(opened =>
      {
        if (opened.IsCompletedSuccessfully) SoapySdr.ReleaseDevice(opened.Result);
        else Log.Information($"{Info.Name}: {opened.Exception?.InnerException?.Message}");
      });
      Opening = null;
    }

    // the start is tried again every second, log the error only once
    private void SetLastError(string message)
    {
      if (message == LastError) return;
      LastError = message;
      Log.Error($"{Info.Name}: {message}");
      StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Retry()
    {
      if (IsRunning()) return;

      // was started but is no longer running
      if (Started) 
      {
        Started = false;
        Log.Error($"{Info.Name} failed, restarting");
        StateChanged?.Invoke(this, EventArgs.Empty);
      }

      if (Enabled && !Started) TryStart(false);
    }

    public bool IsRunning()
    {
      return Device != IntPtr.Zero; 
      //Thread?.IsAlive ?? false;
    }




    //----------------------------------------------------------------------------------------------
    //                                     worker thread
    //----------------------------------------------------------------------------------------------
    public void Start()
    {      
      // the previous thread, if it has terminated
      Thread = null;

      // the AntSDR is open already
      if (!Info.IsAntSdr)
      {
        AbandonedOpening.Wait();
        if (!SoapySdr.DeviceExists(Info.KwArgs)) 
          throw new Exception($"Device {Info.Name} is no longer available");

        Device = SoapySdr.CreateDevice(Info.KwArgs);
      }

      SetAllParams();

      Thread = new Thread(new ThreadStart(ThreadProcedure));
      Thread.IsBackground = true;
      Thread.Name = GetType().Name;
      Stopping = false;
      Thread.Start();
      Thread.Priority = ThreadPriority.Highest;
    }

    public void Stop()
    {
      AbandonOpening();
      if (!IsRunning()) return;

      Stopping = true;
      // the thread releases the device. There is no thread if the start has failed
      if (Thread == null) SoapySdr.ReleaseDevice(Device);
      Thread?.Join();
      Thread = null;
      Device = IntPtr.Zero;
    }

    private void ThreadProcedure()
    {
      Log.Information($"Starting SDR Read thread");

      // setting up the stream talks to the device and fails if a remote server has dropped the
      // connection. an exception that escapes this thread would terminate the process, so the error
      // is only logged, and Retry restarts the device once it is reachable again
      try
      {
        Stream = new(Device, Info.IsBladeRf);
      }
      catch (Exception ex)
      {
        Log.Error(ex, $"{Info.Name} stream setup failed");
        if (Info.IsAntSdr) LastError = "Could not start receiving. Another program may be using the radio.";
      }

      if (Stream != null)
        while (!Stopping)
          try
          {
            Stream.ReadStream();

            // a timeout or an overflow yields no samples. an empty block has nothing for the
            // consumers downstream, so do not pass it on
            if (Stream.Args.Count == 0) continue;

            Stream.Args.Utc = DateTime.UtcNow;
            DataAvailable?.Invoke(this, Stream.Args);
          }
          catch (Exception ex)
          {
            Log.Error(ex, $"{Info.Name} read failed");
            if (Info.IsAntSdr) LastError = "The radio has stopped sending samples.";
            break;
          }

      Log.Information($"Terminating SDR Read thread");
      Stream?.Dispose();
      Stream = null;
      SoapySdr.ReleaseDevice(Device);
      if (Info.IsAntSdr && Stopping) AntSdr.TurnReceiverOn(Info.KwArgs[AntSdr.ADDRESS_KEY]);
      Device = IntPtr.Zero;

      StateChanged?.Invoke(this, EventArgs.Empty);
    }




    //----------------------------------------------------------------------------------------------
    //                                     set params
    //----------------------------------------------------------------------------------------------
    private void SetAllParams()
    {
      SdrProperty? setting;      

      // settings
      var settings = Info.Properties.Where(p => !string.IsNullOrEmpty(p.ArgInfo.Key) && Info.IsSettingAllowed(p.ArgInfo.Key));
      foreach (var sett in settings)
      {
        SoapySDRDevice_writeSetting(Device, sett.ArgInfo.Key, sett.Value);
        SoapySdr.CheckError();
      }

      // antenna
      setting = Info.Properties.First(p => p.Name == "Antenna");
      SoapySDRDevice_setAntenna(Device, Direction.Rx, 0, setting.Value);
      SoapySdr.CheckError();

      // DC
      setting = Info.Properties.FirstOrDefault(p => p.Name == "DCOffsetMode");
      if (setting != null)
      {
        SoapySDRDevice_setDCOffsetMode(Device, Direction.Rx, 0, setting.Value == "true");
        SoapySdr.CheckError();
      }

      // IQ
      setting = Info.Properties.FirstOrDefault(p => p.Name == "IQBalanceMode");
      if (setting != null)
      {
        SoapySDRDevice_setIQBalanceMode(Device, Direction.Rx, 0, setting.Value == "true");
        SoapySdr.CheckError();
      }

      // AGC
      setting = Info.Properties.FirstOrDefault(p => p.Name == "AGC");
      if (setting != null)
      {
        SoapySDRDevice_setGainMode(Device, Direction.Rx, 0, setting.Value == "true");
        SoapySdr.CheckError();
      }

      // gains

      // the highest gain that the AntSDR accepts depends on the frequency
      if (Info.IsAntSdr) SetFrequency(Frequency);

      if (IsSingleGain)
        SetGain(Info.Gain);
      else
      {
        var gainSettings = Info.Properties.Where(p => p.Category == "Stage Gains");
        foreach (var sett in gainSettings)
        {
          SetGainElement(sett.Name, double.Parse(sett.Value));
        }
      }

      // non-browsable 

      SoapySDRDevice_setSampleRate(Device, Direction.Rx, 0, Info.SampleRate);
      SoapySdr.CheckError();
      
      SoapySDRDevice_setBandwidth(Device, Direction.Rx, 0, Info.HardwareBandwidth);
      SoapySdr.CheckError();

      SetFrequency(Frequency);
      
    }

    public bool IsFrequencySupported(double frequency)
    {
      return Info.FrequencyRange.Any(r => frequency >= r.minimum && frequency <= r.maximum);
    }

    private void SetFrequency(double frequency)
    {
      if (IsFrequencySupported(frequency))
      {
        Info.Frequency = frequency;

        if (Device != IntPtr.Zero)
        {
          double correctedFrequency = frequency * (1 + Info.Ppm * 1e-6);
          SoapySDRDevice_setFrequency(Device, Direction.Rx, 0, correctedFrequency, IntPtr.Zero);
          SoapySdr.CheckError();

          if (Info.IsAntSdr && AntSdr.GetMaxGain(frequency) != AntSdrMaxGain)
          {
            AntSdrMaxGain = AntSdr.GetMaxGain(frequency);
            SetGain(Info.Gain);
          }
        }
      }
      else
        Log.Error($"Attempted to set an invalid frequency for {Info.Name}: {frequency} Hz");
    }

    // at the current frequency. The driver ignores the error when the radio refuses a higher gain
    private double AntSdrMaxGain;
    private double LimitGain(double gain) => Info.IsAntSdr ? Math.Min(gain, AntSdrMaxGain) : gain;

    private void SetGain(double value)
    {
      Info.Gain = (float)Math.Min(Info.GainRange.maximum, Math.Max(Info.GainRange.minimum, value));

      if (CanChangeGain && Device != IntPtr.Zero)
      {
        if (Info.IsHackRf && Info.Gain > HACKRF_DRIVER_MAX_GAIN)
          SetHackRfGain((int)Info.Gain);
        else
        {
          SoapySDRDevice_setGain(Device, Direction.Rx, 0, LimitGain(Info.Gain));
          SoapySdr.CheckError();
        }
      }
    }

    // above this gain, SoapyHackRF divides the gain between LNA and VGA in the wrong proportion. Near the maximum
    // it asks for more VGA gain than the radio has, the radio rejects that and keeps the previous VGA gain
    private const int HACKRF_DRIVER_MAX_GAIN = 65;

    private void SetHackRfGain(int gain)
    {
      var (amp, lna, vga) = SplitHackRfGain(gain);
      SetGainElement("LNA", lna);
      SetGainElement("VGA", vga);
      SetGainElement("AMP", amp);
    }

    // AMP is 0 or 14 dB, LNA is 0..40 dB in 8-dB steps, VGA is 0..62 dB in 2-dB steps
    internal static (int Amp, int Lna, int Vga) SplitHackRfGain(int gain)
    {
      const int AMP = 14, MAX_LNA = 40, MAX_VGA = 62, LNA_STEP = 8, VGA_STEP = 2;

      int rest = Math.Min(gain - AMP, MAX_LNA + MAX_VGA);
      int lna = rest * MAX_LNA / (MAX_LNA + MAX_VGA) / LNA_STEP * LNA_STEP;
      while (rest - lna > MAX_VGA) lna += LNA_STEP;
      int vga = (rest - lna) / VGA_STEP * VGA_STEP;

      return (AMP, lna, vga);
    }

    private void SetGainElement(string name, double value)
    {
      SoapySDRDevice_setGainElement(Device, Direction.Rx, 0, name, LimitGain(value));
      SoapySdr.CheckError();
    }

    private void SetNormalizedGain(int value)
    {
      double gain = Info.GainRange.minimum + value / 100d * (Info.GainRange.maximum - Info.GainRange.minimum);
      SetGain(gain);
    }

    private int GetNormalizedGain()
    {
      double normalized = (Info.Gain - Info.GainRange.minimum) / (Info.GainRange.maximum - Info.GainRange.minimum);
      return (int)Math.Round(100 * normalized);
    }





    //----------------------------------------------------------------------------------------------
    //                                     IDispose
    //----------------------------------------------------------------------------------------------
    public void Dispose()
    {
      Stop();
    }
  }
}
