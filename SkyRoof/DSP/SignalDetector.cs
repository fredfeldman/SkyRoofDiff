using MathNet.Numerics;
using MathNet.Numerics.IntegralTransforms;

namespace SkyRoof
{
  /// <summary>
  /// Measures once a second how much the strongest signal in the passband is above the noise. The noise level comes
  /// from the spectrum around the passband, so the gain of the receiver does not matter.
  /// </summary>
  public class SignalDetector
  {
    private const int FFT_SIZE = 2048;
    private const double BIN_HZ = (double)SdrConst.AUDIO_SAMPLING_RATE / FFT_SIZE;
    // the slicer output is flat up to this frequency
    private const double USEFUL_HZ = 20000;
    private const int BLOCKS_PER_UPDATE = SdrConst.AUDIO_SAMPLING_RATE / FFT_SIZE;
    private const int USEFUL_BINS = (int)(USEFUL_HZ / BIN_HZ);

    // about 200 Hz for the carriers, and 2.4 kHz for the voice and data signals
    private static readonly int[] SmoothingBins = [9, 101];

    private readonly double[] Window = MathNet.Numerics.Window.HannPeriodic(FFT_SIZE);
    private readonly Complex32[] FftBuffer = new Complex32[FFT_SIZE];
    private readonly double[] Power = new double[2 * USEFUL_BINS + 1];
    private readonly double[] Sums = new double[2 * USEFUL_BINS + 2];
    private int SampleCount, BlockCount;
    private double BandwidthHz;

    /// <summary>The level above the noise in dB, and the offset of the signal from the center in Hz</summary>
    public event Action<double, double>? Measured;

    public void Process(ReadOnlySpan<Complex32> samples, double bandwidthHz)
    {
      if (bandwidthHz != BandwidthHz)
      {
        BandwidthHz = bandwidthHz;
        Reset();
      }

      foreach (var sample in samples)
      {
        FftBuffer[SampleCount] = sample * (float)Window[SampleCount];
        if (++SampleCount == FFT_SIZE) AddBlock();
      }
    }

    private void Reset()
    {
      SampleCount = BlockCount = 0;
      Array.Clear(Power);
    }

    private void AddBlock()
    {
      Fourier.Forward(FftBuffer, FourierOptions.NoScaling);
      for (int i = 0; i < Power.Length; i++)
        Power[i] += FftBuffer[(i - USEFUL_BINS + FFT_SIZE) % FFT_SIZE].MagnitudeSquared;

      SampleCount = 0;
      if (++BlockCount < BLOCKS_PER_UPDATE) return;

      Measure();
      Reset();
    }

    private void Measure()
    {
      for (int i = 0; i < Power.Length; i++) Sums[i + 1] = Sums[i] + Power[i];

      // most of the spectrum may be taken by the signals, a quarter of it is assumed to be free
      var levels = Smooth(SmoothingBins[0], 0, Power.Length - 1).Select(point => point.Level).Order().ToArray();
      double noise = levels[levels.Length / 4];
      if (!(noise > 0) || double.IsInfinity(noise)) return;

      int halfBand = (int)Math.Min(USEFUL_BINS, BandwidthHz / 2 / BIN_HZ);
      var peak = SmoothingBins.SelectMany(width => Smooth(width, USEFUL_BINS - halfBand, USEFUL_BINS + halfBand))
        .MaxBy(point => point.Level);

      Measured?.Invoke(10 * Math.Log10(Math.Max(1e-3, peak.Level / noise)), (peak.Bin - USEFUL_BINS) * BIN_HZ);
    }

    // the moving average between the two bins, only where the whole averaging window is between them
    private IEnumerable<(double Level, int Bin)> Smooth(int width, int first, int last)
    {
      for (int i = first; i + width - 1 <= last; i++)
        yield return ((Sums[i + width] - Sums[i]) / width, i + width / 2);
    }
  }
}
