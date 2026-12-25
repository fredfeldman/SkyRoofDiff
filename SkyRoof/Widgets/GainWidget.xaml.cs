using VE3NEA;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows.Controls;
  using System.Windows.Input;

  public partial class GainWidget : UserControl
  {
    public Context ctx = null!;

    public GainWidget()
    {
      InitializeComponent();
      AfGainSlider.ValueChanged += (s, e) => AfGainChanged();
      RfGainSlider.ValueChanged += (s, e) => RfGainChanged();
    }

    public void ApplyAfGain()
    {
      if (ctx.Settings.Audio.SoundcardVolume != (int)AfGainSlider.Value)
        AfGainSlider.Value = ctx.Settings.Audio.SoundcardVolume;
      else
        AfGainChanged();
    }

    private void AfGainChanged()
    {
      ctx.Settings.Audio.SoundcardVolume = (int)AfGainSlider.Value;
      ctx.SpeakerSoundcard.Volume = Dsp.FromDb2(ctx.Settings.Audio.SoundcardVolume);
      ctx.RadioAudio.Volume = ctx.SpeakerSoundcard.Volume;
      AfGainLabel.Text = $"{ctx.Settings.Audio.SoundcardVolume} dB";
    }

    internal void ApplyRfGain()
    {
      if (ctx.Sdr != null)
      {
        RfGainSlider.IsEnabled = ctx.Sdr.CanChangeGain;

        if ((int)RfGainSlider.Value != ctx.Sdr.NormalizedGain)
          RfGainSlider.Value = ctx.Sdr.NormalizedGain;
        else
          RfGainChanged();
      }
    }

    private void RfGainChanged()
    {
      int gain = (int)RfGainSlider.Value;
      RfGainLabel.Text = gain.ToString();
      if (ctx.Sdr != null) ctx.Sdr.NormalizedGain = gain;
    }

    // only when the slider has the focus, as in Windows Forms
    private void Slider_MouseWheel(object sender, MouseWheelEventArgs e)
    {
      var slider = (Slider)sender;
      if (!slider.IsKeyboardFocusWithin) return;

      slider.Value += Math.Sign(e.Delta) * slider.SmallChange;
      e.Handled = true;
    }
  }
}
