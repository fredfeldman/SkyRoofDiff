using MathNet.Numerics;
using MathNet.Numerics.IntegralTransforms;

namespace SkyRoof
{
  /// <summary>
  /// Demodulates the Orbcomm subscriber downlink: 4800 bps SDPSK, where a 1 turns the phase by +90 degrees
  /// and a 0 by -90, with root raised cosine shaping. The input is the 48 kHz IQ stream of the slicer, already
  /// corrected for Doppler, so what is left of the frequency error is that of the receiver's clock and of the
  /// orbital elements.
  /// </summary>
  public class OrbcommDemodulator
  {
    private const double TwoPi = 2 * Math.PI;
    public const int BAUD = 4800;
    private const int SAMPLES_PER_SYMBOL = SdrConst.AUDIO_SAMPLING_RATE / BAUD;

    // root raised cosine filter, the same as in the transmitter
    private const double ROLLOFF = 0.4;
    private const int FILTER_HALF_SPAN = 8 * SAMPLES_PER_SYMBOL;

    // the carrier is looked for this far from the expected frequency, some of those in the database are 2.5 kHz off
    private const int MAX_OFFSET_HZ = 3500;
    private const int FFT_SIZE = 2048;
    private const int FFT_BLOCKS_PER_UPDATE = 12;
    private const double HZ_PER_BIN = (double)SdrConst.AUDIO_SAMPLING_RATE / FFT_SIZE;

    // how many symbols the estimates are averaged over
    private const int TIMING_SYMBOLS = 150;
    private const int PHASE_STEP_SYMBOLS = 256;
    private const float REFERENCE_DECAY = 0.85f;
    private const float QUALITY_SYMBOLS = 1000;

    /// <summary>One received bit and how sure it is, 1 is that of an average bit</summary>
    public event Action<int, float>? BitReceived;

    /// <summary>Where the carrier is expected in the input. It is not zero in the SSB modes, see Slicer.SetOffset</summary>
    public double ExpectedHz { get; set; }

    /// <summary>The carrier frequency relative to the expected one</summary>
    public double OffsetHz => CarrierHz - ExpectedHz;
    private double CarrierHz => MixerHz + PhaseStep * BAUD / TwoPi;

    /// <summary>Signal to noise ratio in the bandwidth of 4800 Hz</summary>
    public double SnrDb => 10 * Math.Log10(Math.Max(1e-3, (SignalPower - NoisePower) / Math.Max(1e-20, 2 * NoisePower)));

    public OrbcommDemodulator()
    {
      Taps = MakeFilter();
      Template = MakeTemplate();
      Window = MathNet.Numerics.Window.Hann(FFT_SIZE);
      for (int i = 0; i < SAMPLES_PER_SYMBOL; i++)
        TimingWave[i] = Complex32.FromPolarCoordinates(1, (float)(-TwoPi * i / SAMPLES_PER_SYMBOL));
    }

    public void Process(ReadOnlySpan<Complex32> samples)
    {
      foreach (var sample in samples)
      {
        // one sample that is not a number would stay in the averages forever
        var input = float.IsFinite(sample.Real) && float.IsFinite(sample.Imaginary) ? sample : Complex32.Zero;

        AddToSpectrum(input);
        ProcessFilteredSample(Filter(Mix(input)));
      }
    }




    //----------------------------------------------------------------------------------------------
    //                                      carrier frequency
    //----------------------------------------------------------------------------------------------
    private readonly double[] Window;
    private readonly double[] Template;
    private readonly Complex32[] FftBuffer = new Complex32[FFT_SIZE];
    private readonly double[] PowerSpectrum = new double[FFT_SIZE];
    private int FftCount, FftBlockCount;
    private double MixerHz, MixerPhase;

    private Complex32 Mix(Complex32 sample)
    {
      MixerPhase -= TwoPi * MixerHz / SdrConst.AUDIO_SAMPLING_RATE;
      if (MixerPhase > Math.PI) MixerPhase -= TwoPi;
      else if (MixerPhase < -Math.PI) MixerPhase += TwoPi;

      return sample * new Complex32((float)Math.Cos(MixerPhase), (float)Math.Sin(MixerPhase));
    }

    private void AddToSpectrum(Complex32 sample)
    {
      FftBuffer[FftCount] = sample * (float)Window[FftCount];
      if (++FftCount < FFT_SIZE) return;
      FftCount = 0;

      Fourier.Forward(FftBuffer, FourierOptions.NoScaling);
      for (int i = 0; i < FFT_SIZE; i++)
        PowerSpectrum[i] = 0.9 * PowerSpectrum[i] + FftBuffer[i].MagnitudeSquared;

      if (++FftBlockCount < FFT_BLOCKS_PER_UPDATE) return;
      FftBlockCount = 0;
      UpdateMixer();
    }

    // The phase step between the symbols gives the frequency error accurately, but with an ambiguity of half the
    // symbol rate. The place of the signal in the spectrum is only good to some 100 Hz, and removes the ambiguity
    private void UpdateMixer()
    {
      const double ambiguity = BAUD / 2.0;
      double offset = CarrierHz;
      offset += ambiguity * Math.Round((FindSignalInSpectrum() - offset) / ambiguity);
      if (Math.Abs(offset - MixerHz) < 20) return;

      MixerHz = offset;
      PhaseStep = 0;
      AveragePhasor = new(AveragePhasor.Magnitude, 0);
    }

    private double FindSignalInSpectrum()
    {
      int center = (int)Math.Round(ExpectedHz / HZ_PER_BIN);
      int maxShift = (int)(MAX_OFFSET_HZ / HZ_PER_BIN);
      int halfWidth = Template.Length / 2;
      double bestScore = -1;
      int bestShift = center;

      for (int shift = center - maxShift; shift <= center + maxShift; shift++)
      {
        double score = 0;
        for (int i = 0; i < Template.Length; i++)
          score += Template[i] * PowerSpectrum[(shift + i - halfWidth + FFT_SIZE) % FFT_SIZE];
        if (score > bestScore) (bestScore, bestShift) = (score, shift);
      }
      return bestShift * HZ_PER_BIN;
    }

    // the power spectrum of the signal, a raised cosine
    private static double[] MakeTemplate()
    {
      int halfWidth = (int)(BAUD * (1 + ROLLOFF) / 2 / HZ_PER_BIN);
      var template = new double[2 * halfWidth + 1];
      for (int i = 0; i < template.Length; i++)
      {
        double x = Math.Abs(i - halfWidth) * HZ_PER_BIN / BAUD;
        double edge = Math.Clamp((x - (1 - ROLLOFF) / 2) / ROLLOFF, 0, 1);
        template[i] = 0.5 * (1 + Math.Cos(Math.PI * edge));
      }
      return template;
    }




    //----------------------------------------------------------------------------------------------
    //                                       matched filter
    //----------------------------------------------------------------------------------------------
    private readonly float[] Taps;
    // each sample is written twice, so that the last samples are always in one piece
    private readonly float[] DelayRe = new float[2 * (2 * FILTER_HALF_SPAN + 1)];
    private readonly float[] DelayIm = new float[2 * (2 * FILTER_HALF_SPAN + 1)];
    private int DelayIndex;

    private Complex32 Filter(Complex32 sample)
    {
      int length = Taps.Length;
      DelayRe[DelayIndex] = DelayRe[DelayIndex + length] = sample.Real;
      DelayIm[DelayIndex] = DelayIm[DelayIndex + length] = sample.Imaginary;
      if (++DelayIndex == length) DelayIndex = 0;

      float re = 0, im = 0;
      for (int i = 0; i < length; i++)
      {
        re += Taps[i] * DelayRe[DelayIndex + i];
        im += Taps[i] * DelayIm[DelayIndex + i];
      }
      return new(re, im);
    }

    /// <summary>Root raised cosine filter, its energy is 1</summary>
    public static float[] MakeFilter()
    {
      var taps = new double[2 * FILTER_HALF_SPAN + 1];
      for (int i = 0; i < taps.Length; i++)
      {
        double t = (double)(i - FILTER_HALF_SPAN) / SAMPLES_PER_SYMBOL;
        double x = 4 * ROLLOFF * t;
        if (t == 0) taps[i] = 1 + ROLLOFF * (4 / Math.PI - 1);
        else if (Math.Abs(Math.Abs(x) - 1) < 1e-9)
          taps[i] = ROLLOFF / Math.Sqrt(2) * ((1 + 2 / Math.PI) * Math.Sin(Math.PI / (4 * ROLLOFF))
            + (1 - 2 / Math.PI) * Math.Cos(Math.PI / (4 * ROLLOFF)));
        else
          taps[i] = (Math.Sin(Math.PI * t * (1 - ROLLOFF)) + x * Math.Cos(Math.PI * t * (1 + ROLLOFF)))
            / (Math.PI * t * (1 - x * x));
      }

      double norm = Math.Sqrt(taps.Sum(t => t * t));
      return taps.Select(t => (float)(t / norm)).ToArray();
    }




    //----------------------------------------------------------------------------------------------
    //                                       symbol timing
    //----------------------------------------------------------------------------------------------
    private readonly Complex32[] TimingWave = new Complex32[SAMPLES_PER_SYMBOL];
    // the last four samples, the newest one is the last
    private readonly Complex32[] Recent = new Complex32[4];
    private Complex32 TimingPhasor;
    private int WaveIndex;
    // how many samples ago the next symbol is, it is negative while the symbol has not come yet
    private double SymbolAge = -SAMPLES_PER_SYMBOL;

    private void ProcessFilteredSample(Complex32 sample)
    {
      (Recent[0], Recent[1], Recent[2], Recent[3]) = (Recent[1], Recent[2], Recent[3], sample);

      // the power goes up and down at the symbol rate and is the highest at the symbols
      TimingPhasor += (sample.MagnitudeSquared * TimingWave[WaveIndex] - TimingPhasor) / (TIMING_SYMBOLS * SAMPLES_PER_SYMBOL);
      double newestPhase = WaveIndex;
      if (++WaveIndex == SAMPLES_PER_SYMBOL) WaveIndex = 0;

      // the symbol is between the two samples in the middle
      SymbolAge++;
      if (SymbolAge < 1) return;
      ProcessSymbol(Interpolate((float)(2 - SymbolAge)));

      double bestPhase = -TimingPhasor.Phase * SAMPLES_PER_SYMBOL / TwoPi;
      double error = Math.IEEERemainder(bestPhase - (newestPhase - SymbolAge), SAMPLES_PER_SYMBOL);
      SymbolAge -= SAMPLES_PER_SYMBOL + 0.05 * error;
    }

    // cubic interpolation between Recent[1] and Recent[2]
    private Complex32 Interpolate(float x)
    {
      var (a, b, c, d) = (Recent[0], Recent[1], Recent[2], Recent[3]);
      return a * (-x * (x - 1) * (x - 2) / 6)
        + b * ((x + 1) * (x - 1) * (x - 2) / 2)
        + c * (-(x + 1) * x * (x - 2) / 2)
        + d * ((x + 1) * x * (x - 1) / 6);
    }




    //----------------------------------------------------------------------------------------------
    //                                          bits
    //----------------------------------------------------------------------------------------------
    private Complex32 PreviousSymbol, AveragePhasor, Reference;
    // how much the phase turns per symbol because of the frequency error
    private double PhaseStep, Rotation;
    private float PreviousLevel;
    private double SignalPower, NoisePower;

    private void ProcessSymbol(Complex32 symbol)
    {
      // twice the phase difference is 180 degrees for both bits, what is left is twice the frequency error
      var difference = symbol * PreviousSymbol.Conjugate();
      PreviousSymbol = symbol;
      float magnitude = difference.Magnitude;
      if (magnitude > 0) AveragePhasor += (-difference * difference / magnitude - AveragePhasor) / PHASE_STEP_SYMBOLS;
      PhaseStep = AveragePhasor.Phase / 2;

      // turned back by 90 degrees per symbol, the signal is BPSK where a 1 is no change. The reference is the average
      // of the last symbols, that gives fewer errors than the comparison with the previous symbol alone
      Rotation = Math.IEEERemainder(Rotation + Math.PI / 2 + PhaseStep, TwoPi);
      var turned = symbol * new Complex32((float)Math.Cos(Rotation), (float)-Math.Sin(Rotation));

      float referenceMagnitude = Reference.Magnitude;
      var projection = referenceMagnitude > 0 ? turned * Reference.Conjugate() / referenceMagnitude : turned;
      float level = projection.Real;
      Reference = Reference * REFERENCE_DECAY + (level < 0 ? -turned : turned);

      SignalPower += (level * level - SignalPower) / QUALITY_SYMBOLS;
      NoisePower += (projection.Imaginary * projection.Imaginary - NoisePower) / QUALITY_SYMBOLS;

      float confidence = Math.Min(Math.Abs(level), Math.Abs(PreviousLevel)) / (float)Math.Sqrt(SignalPower + 1e-20);
      int bit = (level < 0) == (PreviousLevel < 0) ? 1 : 0;
      PreviousLevel = level;
      BitReceived?.Invoke(bit, confidence);
    }
  }
}
