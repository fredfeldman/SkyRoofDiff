using System.Windows.Threading;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Serilog;
using VE3NEA;

namespace SkyRoof
{
  // Plays the voice received from a satellite: a codec2 message or a line of the FM transcript
  internal class AudioClipPlayer
  {
    private readonly Context ctx;
    // true when PlayAudioClip found the shared speaker soundcard disabled and temporarily enabled it for the
    // clip, mirroring RecordingManager.StartPlayback/StopPlayback; fires ClipEndTimer to disable it again
    private bool SpeakerEnabledForClip;
    private DispatcherTimer? ClipEndTimer;

    internal AudioClipPlayer(Context ctx)
    {
      this.ctx = ctx;
    }

    // Play the message as it currently stands. Decoding the WAV rather than keeping a parallel float buffer
    // keeps one representation of the audio: the product's file IS the audio, and it is rebuilt from every
    // sub-frame received so far, so what plays is always what would be saved.
    internal void Play(VoiceMessageInfo info)
    {
      var wav = info.Product.Wav;
      if (wav.Length <= WavHeaderBytes) return;

      var pcm = new float[(wav.Length - WavHeaderBytes) / 2];
      for (int i = 0; i < pcm.Length; i++)
        pcm[i] = BitConverter.ToInt16(wav, WavHeaderBytes + 2 * i) / 32768f;

      Play(pcm, info.Product.SampleRate);
    }

    // SkyTlm's WavWriter emits the canonical 44-byte RIFF/fmt/data header and nothing else
    private const int WavHeaderBytes = 44;

    // play one decoded mono clip — an FM transcript line, or a codec2 voice message — through the same
    // soundcard (device and gain) used for slicer output playback, replacing any clip already playing.
    // Shared rather than duplicated per source: the two things easy to get wrong here are honouring the
    // configured device and turning it back off afterwards, and both are solved once.
    internal void Play(float[] audio, int sampleRate)
    {
      try
      {
        var resampled = sampleRate == SdrConst.AUDIO_SAMPLING_RATE ? audio : ResampleClip(audio, sampleRate);
        Stop();

        // mirror RecordingManager.StartPlayback: temporarily enable the shared speaker soundcard for the
        // duration of the clip if the user has speaker output turned off
        if (!ctx.SpeakerSoundcard.Enabled)
        {
          ctx.SpeakerSoundcard.Enabled = true;
          SpeakerEnabledForClip = true;
        }

        ctx.SpeakerSoundcard.AddSamples(resampled);

        if (SpeakerEnabledForClip)
        {
          int clipMs = (int)(1000.0 * resampled.Length / SdrConst.AUDIO_SAMPLING_RATE) + 300;
          ClipEndTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Max(clipMs, 1)) };
          ClipEndTimer.Tick += ClipEndTimer_Tick;
          ClipEndTimer.Start();
        }
      }
      catch (Exception ex)
      {
        Log.Error(ex, "FM clip playback failed");
      }
    }

    private static float[] ResampleClip(float[] audio, int sampleRate)
    {
      var bytes = new byte[audio.Length * sizeof(float)];
      Buffer.BlockCopy(audio, 0, bytes, 0, bytes.Length);
      var wf = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 1);
      using var stream = new RawSourceWaveStream(new MemoryStream(bytes), wf);
      var source = new WdlResamplingSampleProvider(stream.ToSampleProvider(), SdrConst.AUDIO_SAMPLING_RATE);

      var resampled = new List<float>(audio.Length * SdrConst.AUDIO_SAMPLING_RATE / sampleRate);
      var buf = new float[4096];
      int count;
      while ((count = source.Read(buf, 0, buf.Length)) > 0)
        resampled.AddRange(buf.Take(count));
      return resampled.ToArray();
    }

    private void ClipEndTimer_Tick(object? sender, EventArgs e)
    {
      Stop();
    }

    internal void Stop()
    {
      if (ClipEndTimer != null)
      {
        ClipEndTimer.Stop();
        ClipEndTimer.Tick -= ClipEndTimer_Tick;
        ClipEndTimer = null;
      }

      ctx.SpeakerSoundcard.Buffer.Clear();

      if (SpeakerEnabledForClip)
      {
        ctx.SpeakerSoundcard.Enabled = false;
        SpeakerEnabledForClip = false;
      }
    }
  }
}
