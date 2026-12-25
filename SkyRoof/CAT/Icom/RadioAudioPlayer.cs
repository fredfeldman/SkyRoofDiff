using VE3NEA;

namespace SkyRoof
{
  // Plays the audio that comes from the radio via the network. It has its own soundcard object, so that it is mixed with
  // the audio from the SDR
  public class RadioAudioPlayer : IDisposable
  {
    // the packets do not come evenly: wait until there is some audio to play, but do not let the delay grow
    public const int MinSamples = IcomPacket.AudioSamplingRate * 120 / 1000;
    public const int MaxSamples = IcomPacket.AudioSamplingRate * 500 / 1000;

    private readonly OutputSoundcard<float> Soundcard = new(null, IcomPacket.AudioSamplingRate) { Retry = true };
    private readonly List<float> Pending = new();

    public bool Enabled { get => Soundcard.Enabled; set => Soundcard.Enabled = value; }
    public float Volume { get => Soundcard.Volume; set => Soundcard.Volume = value; }
    public void SetDeviceId(string? deviceId) => Soundcard.SetDeviceId(deviceId);

    // called on a worker thread
    public void AddSamples(float[] samples)
    {
      if (!Soundcard.IsRunning) { Pending.Clear(); return; }

      var ready = GetReady(Pending, samples, Soundcard.Buffer.Count);
      if (ready.Length > 0) Soundcard.AddSamples(ready);
    }

    // queued is the number of samples that are not played yet
    public static float[] GetReady(List<float> pending, float[] samples, int queued)
    {
      if (queued + samples.Length > MaxSamples) return [];
      if (queued > 0) return samples;

      pending.AddRange(samples);
      if (pending.Count < MinSamples) return [];

      var ready = pending.ToArray();
      pending.Clear();
      return ready;
    }

    public void Dispose() => Soundcard.Dispose();
  }
}
