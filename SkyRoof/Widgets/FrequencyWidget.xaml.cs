using UILibrary.Wpf.Controls;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Controls;
  using System.Windows.Input;
  using System.Windows.Media;

  // Shows and changes the settings in RadioLink, FrequencyControl does the tuning
  public partial class FrequencyWidget : UserControl
  {
    private Context ctx = null!;
    private bool Changing;
    private readonly Slicer.Mode[] FmModes = [Slicer.Mode.FM, Slicer.Mode.FM_D];

    private RadioLink RadioLink => ctx.FrequencyControl.RadioLink;

    public FrequencyWidget()
    {
      InitializeComponent();
      DownlinkModeCombobox.ItemsSource = Enum.GetValues<Slicer.Mode>();
      UplinkModeCombobox.ItemsSource = Enum.GetValues<Slicer.Mode>();
      BuildCtcssMenu();
    }

    internal void SetContext(Context ctx)
    {
      this.ctx = ctx;
      ctx.FrequencyControl.SettingsChanged += (s, e) => RadioLinkToUi();
      ctx.FrequencyControl.FrequenciesChanged += (s, e) => FrequenciesToUi();
      ctx.FrequencyControl.TxStatusChanged += (s, e) => UpdateTxButton();

      // each control changes only its own setting. The controls that do not apply to the current link show
      // zeros, these must not replace the saved corrections
      DownlinkModeCombobox.SelectionChanged += (s, e) => Change(() => RadioLink.DownlinkMode = (Slicer.Mode)DownlinkModeCombobox.SelectedItem);
      UplinkModeCombobox.SelectionChanged += (s, e) => Change(() => RadioLink.UplinkMode = (Slicer.Mode)UplinkModeCombobox.SelectedItem);

      RitCheckbox.Click += (s, e) => Change(() => RadioLink.RitEnabled = RitCheckbox.IsChecked == true);
      DownlinkDopplerCheckbox.Click += (s, e) => Change(() => RadioLink.DownlinkDopplerCorrectionEnabled = DownlinkDopplerCheckbox.IsChecked == true);
      DownlinkManualCheckbox.Click += (s, e) => Change(() => RadioLink.DownlinkManualCorrectionEnabled = DownlinkManualCheckbox.IsChecked == true);
      UplinkDopplerCheckbox.Click += (s, e) => Change(() => RadioLink.UplinkDopplerCorrectionEnabled = UplinkDopplerCheckbox.IsChecked == true);
      UplinkManualCheckbox.Click += (s, e) => Change(() => RadioLink.UplinkManualCorrectionEnabled = UplinkManualCheckbox.IsChecked == true);

      RitSpinner.ValueChanged += (s, e) => ChangeOffset(RitSpinner, e.OldValue, offset => RadioLink.RitOffset = offset);
      DownlinkManualSpinner.ValueChanged += (s, e) => ChangeOffset(DownlinkManualSpinner, e.OldValue, offset => RadioLink.DownlinkManualCorrection = offset);
      UplinkManualSpinner.ValueChanged += (s, e) => ChangeOffset(UplinkManualSpinner, e.OldValue, offset => RadioLink.UplinkManualCorrection = offset);
    }




    //----------------------------------------------------------------------------------------------
    //                                settings to/from UI
    //----------------------------------------------------------------------------------------------
    private void RadioLinkToUi()
    {
      Changing = true;

      DownlinkModeCombobox.SelectedItem = RadioLink.DownlinkMode;
      UplinkModeCombobox.SelectedItem = RadioLink.UplinkMode;

      RitCheckbox.IsChecked = RadioLink.RitEnabled;
      RitSpinner.Value = (decimal)(RadioLink.RitOffset / 1000d);

      // downlink
      bool enabled = !RadioLink.IsTerrestrial;
      DownlinkDopplerCheckbox.IsChecked = enabled && RadioLink.DownlinkDopplerCorrectionEnabled;
      DownlinkManualCheckbox.IsChecked = enabled && RadioLink.DownlinkManualCorrectionEnabled;
      DownlinkManualSpinner.Value = enabled ? (decimal)(RadioLink.DownlinkManualCorrection / 1000d) : 0;

      DownlinkDopplerCheckbox.IsEnabled = DownlinkManualCheckbox.IsEnabled = DownlinkManualSpinner.IsEnabled = enabled;
      DownlinkDopplerLabel.Opacity = enabled ? 1 : 0.4;

      if (RadioLink.IsTerrestrial)
      {
        DownlinkLabel.Text = "Terrestrial";
        DownlinkLabel.SetResourceReference(TextBlock.ForegroundProperty, "Ui.Brush.Danger");
        DownlinkLabel.FontWeight = FontWeights.Bold;
      }
      else
      {
        DownlinkLabel.Text = "Downlink";
        DownlinkLabel.ClearValue(TextBlock.ForegroundProperty);
        DownlinkLabel.ClearValue(TextBlock.FontWeightProperty);
      }

      // uplink
      enabled = RadioLink.HasUplink;
      UplinkDopplerCheckbox.IsChecked = enabled && RadioLink.UplinkDopplerCorrectionEnabled;
      UplinkManualCheckbox.IsChecked = enabled && RadioLink.UplinkManualCorrectionEnabled;
      UplinkManualSpinner.Value = enabled ? (decimal)(RadioLink.UplinkManualCorrection / 1000d) : 0;

      UplinkDopplerCheckbox.IsEnabled = UplinkManualCheckbox.IsEnabled = UplinkManualSpinner.IsEnabled = UplinkModeCombobox.IsEnabled = enabled;
      UplinkDopplerLabel.Opacity = enabled ? 1 : 0.4;
      UplinkLabel.Text = enabled ? "Uplink" : "No Uplink";

      Changing = false;

      FrequenciesToUi();
    }

    private void FrequenciesToUi()
    {
      if (ctx.Settings.Cat.RxCat.ShowCorrectedFrequency)
        DownlinkFrequencyLabel.Content = $"{RadioLink.CorrectedDownlinkFrequency:n0}*";
      else
        DownlinkFrequencyLabel.Content = $"{RadioLink.DownlinkFrequency:n0}";

      if (RadioLink.UplinkFrequency == 0)
        UplinkFrequencyLabel.Content = "000,000,000";
      else if (ctx.Settings.Cat.TxCat.ShowCorrectedFrequency)
        UplinkFrequencyLabel.Content = $"{RadioLink.CorrectedUplinkFrequency:n0}*";
      else
        UplinkFrequencyLabel.Content = $"{RadioLink.UplinkFrequency:n0}";

      string sign = RadioLink.DopplerFactor >= 0 ? "" : "+";
      double offset = -RadioLink.DownlinkFrequency * RadioLink.DopplerFactor;
      DownlinkDopplerLabel.Text = offset == 0 ? "0,000" : $"{sign}{offset:n0}";

      sign = RadioLink.DopplerFactor > 0 ? "+" : "";
      offset = RadioLink.UplinkFrequency * RadioLink.DopplerFactor;
      UplinkDopplerLabel.Text = offset == 0 ? "0,000" : $"{sign}{offset:n0}";

      // downlink
      bool bright = ctx.CatControl.Rx?.IsRunning ?? false;
      DownlinkFrequencyLabel.Foreground = GetBandBrush(RadioLink.DownlinkFrequency, bright);
      DownlinkToolTip.Content = MakeDownlinkTooltip();

      // uplink
      bright = ctx.CatControl.Tx?.IsRunning ?? false;
      UplinkFrequencyLabel.Foreground = RadioLink.HasUplink ? GetBandBrush(RadioLink.UplinkFrequency, bright) : Brushes.Gray;
      UplinkToolTip.Content = MakeUplinkTooltip();

      UpdateTxButton();
    }

    private static readonly Brush DarkMagenta = WpfBrushes.Create(System.Drawing.Color.FromArgb(0xB0, 0x00, 0xB0));

    // the color tells the band, a bright color means that CAT is running
    private static Brush GetBandBrush(double frequency, bool bright)
    {
      if (SatnogsDbTransmitter.IsUhfFrequency(frequency)) return bright ? Brushes.Cyan : Brushes.Teal;
      if (SatnogsDbTransmitter.IsVhfFrequency(frequency)) return bright ? Brushes.Yellow : Brushes.Olive;
      if (SatnogsDbTransmitter.IsHfFrequency(frequency)) return bright ? Brushes.Magenta : DarkMagenta;
      return bright ? Brushes.White : Brushes.Gray;
    }

    private string MakeUplinkTooltip()
    {
      if (RadioLink.UplinkFrequency == 0) return "No Uplink Frequency";

      string tooltip = $"Nominal frequency:   {RadioLink.UplinkFrequency:n0} Hz\n";

      if (!RadioLink.IsTerrestrial)
        tooltip += $"Corrected frequency: {RadioLink.CorrectedUplinkFrequency:n0} Hz\n";

      if (RadioLink.IsTransponder)
        tooltip += $"Transponder offset:     {RadioLink.TransponderOffset:n0} Hz\n";

      var transverter = ctx.Settings.Transverter;
      if (transverter.TxCatOffsetEnabled)
      {
        var catBand = transverter.GetCatBand(RadioLink.CorrectedUplinkFrequency);
        if (catBand != null)
          tooltip += $"CAT Transverter IF: {(RadioLink.CorrectedUplinkFrequency - catBand.LoOffset) / 1e6:F6} MHz\n";
      }

      return tooltip + "\nRight-click for options";
    }

    private string MakeDownlinkTooltip()
    {
      string tooltip = $"Nominal frequency:   {RadioLink.DownlinkFrequency:n0} Hz\n";

      if (!RadioLink.IsTerrestrial)
        tooltip += $"Corrected frequency: {RadioLink.CorrectedDownlinkFrequency:n0} Hz\n";

      if (RadioLink.IsTransponder)
        tooltip += $"Transponder offset:     {RadioLink.TransponderOffset:n0} Hz\n";

      if (RadioLink.XitOffset != 0)
        tooltip += $"XIT offset:     {RadioLink.XitOffset:n0} Hz\n";

      var transverter = ctx.Settings.Transverter;
      if (transverter.SdrOffsetEnabled)
      {
        var sdrBand = transverter.GetSdrBand(RadioLink.CorrectedDownlinkFrequency);
        if (sdrBand != null)
          tooltip += $"SDR Transverter IF: {(RadioLink.CorrectedDownlinkFrequency - sdrBand.LoOffset) / 1e6:F6} MHz\n";
      }
      if (transverter.RxCatOffsetEnabled)
      {
        var catBand = transverter.GetCatBand(RadioLink.CorrectedDownlinkFrequency);
        if (catBand != null)
          tooltip += $"CAT Transverter IF: {(RadioLink.CorrectedDownlinkFrequency - catBand.LoOffset) / 1e6:F6} MHz\n";
      }

      return tooltip + "\nClick for manual entry\nRight-click for options";
    }

    private void Change(Action action)
    {
      if (Changing) return;
      action();
      ctx.FrequencyControl.ApplyUserChanges();
    }

    private void ChangeOffset(UiNumericField spinner, decimal? oldValue, Action<double> action)
    {
      // the text was deleted, bring the old value back
      if (spinner.Value == null) spinner.Value = oldValue ?? 0;

      else Change(() => action((double)spinner.Value * 1000));
    }




    //----------------------------------------------------------------------------------------------
    //                                      menu
    //----------------------------------------------------------------------------------------------
    private void DownlinkMenu_Opened(object sender, RoutedEventArgs e)
    {
      DownlinkCorrectedMNU.IsChecked = ctx.Settings.Cat.RxCat.ShowCorrectedFrequency;
      DownlinkNominalMNU.IsChecked = !DownlinkCorrectedMNU.IsChecked;

      // the frequency may be that of a satellite signal that is not in the database
      AddTransmitterMNU.Visibility = AddTransmitterSeparator.Visibility = RadioLink.IsTerrestrial ? Visibility.Visible : Visibility.Collapsed;
      AddTransmitterMNU.Header = new TextBlock() { Text = $"Add Transmitter to {ctx.SatelliteSelector.SelectedSatellite.name}..." };
    }

    private void AddTransmitterMNU_Click(object sender, RoutedEventArgs e)
    {
      AddTransmitterDialog.Show(ctx, RadioLink.CorrectedDownlinkFrequency);
    }

    private void UplinkMenu_Opened(object sender, RoutedEventArgs e)
    {
      UplinkCorrectedMNU.IsChecked = ctx.Settings.Cat.TxCat.ShowCorrectedFrequency;
      UplinkNominalMNU.IsChecked = !UplinkCorrectedMNU.IsChecked;
    }

    private void DownlinkNominalMNU_Click(object sender, RoutedEventArgs e)
    {
      ctx.Settings.Cat.RxCat.ShowCorrectedFrequency = false;
      FrequenciesToUi();
    }

    private void DownlinkCorrectedMNU_Click(object sender, RoutedEventArgs e)
    {
      ctx.Settings.Cat.RxCat.ShowCorrectedFrequency = true;
      FrequenciesToUi();
    }

    private void UplinkNominalMNU_Click(object sender, RoutedEventArgs e)
    {
      ctx.Settings.Cat.TxCat.ShowCorrectedFrequency = false;
      FrequenciesToUi();
    }

    private void UplinkCorrectedMNU_Click(object sender, RoutedEventArgs e)
    {
      ctx.Settings.Cat.TxCat.ShowCorrectedFrequency = true;
      FrequenciesToUi();
    }

    private void DownlinkFrequencyLabel_Click(object sender, MouseButtonEventArgs e)
    {
      Int64 frequency = FrequencyEntryForm.AskFrequency();
      if (frequency > 0) ctx.FrequencyControl.SetTerrestrialFrequency(frequency);
    }

    private void TxBtn_Click(object sender, RoutedEventArgs e)
    {
      var ptt = ctx.CatControl.Tx!.Ptt == true;
      ctx.FrequencyControl.SetPtt(!ptt);
    }

    private void UpdateTxButton()
    {
      TxBtn.Visibility = ctx.CatControl.Tx?.CanPtt() == true ? Visibility.Visible : Visibility.Hidden;
      var ptt = ctx.CatControl.Tx?.Ptt == true;
      TxBtn.Content = ptt ? "Stop Transmitting" : "Transmit";

      // the tone applies to an FM uplink only, and both commands need the encoder on/off switch
      bool canSendTone = RadioLink.HasUplink &&
        RadioLink.TxCust != null && FmModes.Contains(RadioLink.UplinkMode) &&
        ctx.CatControl.Tx?.CanEnableCtcss() == true;
      CtcssBtn.Visibility = canSendTone ? Visibility.Visible : Visibility.Hidden;
    }




    //----------------------------------------------------------------------------------------------
    //                                      ctcss menu
    //----------------------------------------------------------------------------------------------
    // the tone entries of both commands are created here, the fixed items are in XAML.
    // the arming tone is a one-shot action and has no check mark, the default tone is shown in bold
    private void BuildCtcssMenu()
    {
      foreach (double tone in CtcssTones.All)
      {
        SendToneMnu.Items.Add(MakeToneMenuItem(tone, CtcssToneMnu_Click));

        var armingItem = MakeToneMenuItem(tone, ArmingToneMnu_Click);
        if (tone == CtcssTones.ARMING_TONE) armingItem.FontWeight = FontWeights.Bold;
        SendArmingToneMnu.Items.Add(armingItem);
      }
    }

    private static MenuItem MakeToneMenuItem(double tone, RoutedEventHandler handler)
    {
      var item = new MenuItem { Header = CtcssTones.Format(tone), Tag = tone };
      ToolTipService.SetShowOnDisabled(item, true);
      item.Click += handler;
      return item;
    }

    private void CtcssBtn_Click(object sender, RoutedEventArgs e)
    {
      CtcssMenu.PlacementTarget = CtcssBtn;
      CtcssMenu.IsOpen = true;
    }

    // reflect the state of the active transmitter, and what the connected radio can do.
    // unavailable commands are disabled with an explanation, never hidden
    private void CtcssMenu_Opened(object sender, RoutedEventArgs e)
    {
      var tx = ctx.CatControl.Tx;
      bool canSetTone = tx?.CanSetCtcssTone() == true;
      bool hasTransmitter = RadioLink.TxCust != null;

      SendToneMnu.IsEnabled = hasTransmitter && tx?.CanEnableCtcss() == true;
      SendToneMnu.ToolTip = tx?.CanEnableCtcss() == true ? null :
        "The radio does not support switching the CTCSS encoder over CAT";

      SendArmingToneMnu.IsEnabled = tx?.CanSendArmingTone() == true;
      SendArmingToneMnu.ToolTip = SendArmingToneMnu.IsEnabled ? null :
        "The radio cannot select the tone or key the transmitter over CAT, send the arming tone from the front panel";

      CtcssEnabledMnu.IsChecked = hasTransmitter && RadioLink.CtcssEnabled;

      foreach (var item in SendToneMnu.Items.OfType<MenuItem>())
      {
        if (item.Tag is not double tone) continue;
        item.IsEnabled = canSetTone;
        item.ToolTip = canSetTone ? null :
          "The radio has no CAT command for the tone frequency, select the tone on the front panel";
        item.IsChecked = hasTransmitter && tone == RadioLink.CtcssTone;
      }
    }

    // turns the encoder on and off without changing the tone selected for this transmitter
    private void CtcssEnabledMnu_Click(object sender, RoutedEventArgs e)
    {
      if (RadioLink.TxCust == null) return;

      RadioLink.CtcssEnabled = !RadioLink.CtcssEnabled;
      ctx.CatControl.Tx?.SetCtcssTone(RadioLink.CtcssTone, RadioLink.CtcssEnabled);
    }

    private void CtcssToneMnu_Click(object sender, RoutedEventArgs e)
    {
      if (RadioLink.TxCust == null) return;

      RadioLink.CtcssTone = (double)((MenuItem)sender).Tag;
      ctx.CatControl.Tx?.SetCtcssTone(RadioLink.CtcssTone, RadioLink.CtcssEnabled);
    }

    private void ArmingToneMnu_Click(object sender, RoutedEventArgs e)
    {
      ctx.CatControl.Tx?.SendArmingTone((double)((MenuItem)sender).Tag);
    }
  }
}
