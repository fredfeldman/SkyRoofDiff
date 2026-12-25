using System.Globalization;
using Serilog;
using SkyRoof.Satellites;
using VE3NEA;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Controls;
  using UILibrary.Wpf.Controls;

  /// <summary>Adds a signal that is not in the database to the transmitters of the selected satellite. After that it is
  /// tracked, decoded and logged as any other one. Also edits the transmitters added before</summary>
  internal partial class AddTransmitterDialog : DialogWindow
  {
    private const string UNKNOWN_MODE = "Unknown";
    private static readonly string[] Modes = [UNKNOWN_MODE, "FM", "CW", "USB", "FSK", "GFSK", "GMSK", "AFSK", "BPSK", "SSTV"];
    private const double MIN_MHZ = 1, MAX_MHZ = 30_000;

    private readonly Context ctx;
    private readonly SatnogsDbSatellite Satellite;
    // null if a new one is being added
    private readonly SatnogsDbTransmitter? Edited;

    private AddTransmitterDialog(Context ctx, double? nominalFrequency)
    {
      this.ctx = ctx;
      Satellite = ctx.SatelliteSelector.SelectedSatellite;

      InitializeComponent();

      SatelliteLabel.Text = Satellite.name;
      ModeComboBox.ItemsSource = Modes;
      ModeComboBox.SelectedIndex = 0;
      if (nominalFrequency is double frequency) FrequencyTextBox.Text = (frequency / 1e6).ToString("F4", CultureInfo.CurrentCulture);
      ValidateAll();
    }

    private AddTransmitterDialog(Context ctx, SatnogsDbTransmitter transmitter) : this(ctx, (double?)null)
    {
      Satellite = transmitter.Satellite;
      Edited = transmitter;

      Title = "Edit Transmitter";
      OkBtn.Content = "Save";
      SatelliteLabel.Text = Satellite.name;
      FrequencyTextBox.Text = (transmitter.DownlinkLow / 1e6).ToString("0.000###", CultureInfo.CurrentCulture);
      DescriptionTextBox.Text = transmitter.description;
      BaudTextBox.Text = transmitter.baud?.ToString(CultureInfo.CurrentCulture) ?? "";

      // the mode may have been entered in the file by hand
      string mode = transmitter.mode ?? UNKNOWN_MODE;
      if (!Modes.Contains(mode)) ModeComboBox.ItemsSource = Modes.Append(mode).ToArray();
      ModeComboBox.SelectedItem = mode;
      ValidateAll();
    }

    /// <summary>Opens the dialog for a transmitter that was added by the user</summary>
    internal static void Edit(Context ctx, SatnogsDbTransmitter transmitter)
    {
      new AddTransmitterDialog(ctx, transmitter).ShowDialog();
    }

    /// <summary>Opens the dialog and selects the new transmitter</summary>
    /// <param name="receivedFrequency">where the signal is seen now, or null if not known</param>
    internal static void Show(Context ctx, double? receivedFrequency)
    {
      double? nominal = receivedFrequency is double frequency ? GetNominalFrequency(ctx, frequency) : null;
      new AddTransmitterDialog(ctx, nominal).ShowDialog();
    }

    // The frequency without the Doppler shift and the correction of the selected satellite, rounded to 0.5 kHz: it is not
    // possible to see it more exactly
    internal static double GetNominalFrequency(Context ctx, double frequency)
    {
      var satellite = ctx.SatelliteSelector.SelectedSatellite;
      var customization = ctx.Settings.Satellites.SatelliteCustomizations.GetOrCreate(satellite.sat_id);
      if (customization.DownlinkManualCorrectionEnabled) frequency -= customization.DownlinkManualCorrection;

      var observation = ctx.SdrPasses.ObserveSatellite(satellite, DateTime.UtcNow);
      if (observation?.Elevation.Degrees > 0) frequency /= 1 - observation.RangeRate / SdrConst.SPEED_OF_LIGHT;
      return 500 * Math.Round(frequency / 500);
    }

    private void OkBtn_Click(object sender, RoutedEventArgs e)
    {
      if (GetFrequency() is not long frequency) return;

      try
      {
        if (Edited == null)
        {
          var transmitter = UserTransmitters.Add(Satellite, frequency, GetDescription(frequency), GetMode(), GetBaud());
          ctx.MainWindow.TransmittersChanged(Satellite, transmitter);
        }
        else SaveEdited(frequency);
        DialogResult = true;
      }
      catch (Exception ex)
      {
        Log.Error(ex, "Failed to save a transmitter");
        UiMessage.Show(this, $"The transmitter was not saved.\n\n{ex.Message}", "SkyRoof FF", Tone.Danger);
      }
    }

    private void SaveEdited(long frequency)
    {
      bool isSelected = Edited == ctx.SatelliteSelector.SelectedTransmitter;
      var transmitter = UserTransmitters.Update(Edited!, frequency, GetDescription(frequency), GetMode(), GetBaud());

      // the receiver mode and the parameters saved in the Signal Details belong to the old signal
      if (ParametersChanged())
      {
        ctx.SatnogsDb.DeleteTransmitterOverride(Edited!);
        ctx.Settings.Satellites.TransmitterCustomizations.Remove(Edited!.uuid);
      }
      ctx.SatnogsDb.ApplyTransmitterOverrides();
      ctx.MainWindow.TransmittersChanged(Satellite, isSelected ? transmitter : ctx.SatelliteSelector.SelectedTransmitter);
    }

    private bool ParametersChanged() => Edited != null && (GetMode() != Edited.mode || GetBaud() != Edited.baud);

    private void TextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
      // the first ones come while the dialog is being created
      if (IsInitialized) ValidateAll();
    }

    private void ModeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
      if (IsInitialized) ValidateAll();
    }

    private void ValidateAll()
    {
      var frequency = GetFrequency();
      bool baudOk = BaudTextBox.Text.Trim() == "" || GetBaud() != null;
      Field.SetErrorText(FrequencyTextBox, frequency == null ? "Enter the frequency in MHz, for example 137.740" : null);
      Field.SetErrorText(BaudTextBox, baudOk ? null : "Enter a number, for example 9600");
      OkBtn.IsEnabled = frequency != null && baudOk && DescriptionTextBox.Text.Trim() != "";

      HintLabel.Text = Edited?.manual != null && ParametersChanged()
        ? "The parameters saved in the Signal Details of the Telemetry panel will be deleted."
        : frequency is long hz && SignalParamsResolver.IsOrbcommDownlink(Satellite, hz)
        ? "This is an Orbcomm channel, it is decoded with any mode."
        : "If you do not know the parameters of the signal, start Discover in the Signal Details of the Telemetry panel during a pass.";
    }

    // the transmitters are listed by their descriptions on the toolbar, two equal ones cannot be told apart
    private string GetDescription(long frequency)
    {
      string description = DescriptionTextBox.Text.Trim();

      // the frequency that was added here before follows the change
      string oldSuffix = $" {Edited?.DownlinkLow / 1e6:0.000#}";
      if (Edited != null && Edited.downlink_low != frequency && description == Edited.description && description.EndsWith(oldSuffix))
        description = description[..^oldSuffix.Length];

      bool taken = Satellite.Transmitters.Any(tx => tx != Edited && string.Equals(tx.description, description, StringComparison.OrdinalIgnoreCase));
      return taken ? $"{description} {frequency / 1e6:0.000#}" : description;
    }

    private long? GetFrequency()
    {
      return double.TryParse(FrequencyTextBox.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out double mhz)
        && mhz is >= MIN_MHZ and <= MAX_MHZ ? (long)Math.Round(mhz * 1e6) : null;
    }

    private string? GetMode()
    {
      return ModeComboBox.SelectedItem is string mode && mode != UNKNOWN_MODE ? mode : null;
    }

    private float? GetBaud()
    {
      return float.TryParse(BaudTextBox.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out float baud)
        && baud is > 0 and < 10_000_000 ? baud : null;
    }
  }
}
