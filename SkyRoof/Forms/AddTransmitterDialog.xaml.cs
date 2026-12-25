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
  /// tracked, decoded and logged as any other one</summary>
  internal partial class AddTransmitterDialog : DialogWindow
  {
    private const string UNKNOWN_MODE = "Unknown";
    private static readonly string[] Modes = [UNKNOWN_MODE, "FM", "CW", "USB", "FSK", "GFSK", "GMSK", "AFSK", "BPSK", "SSTV"];
    private const double MIN_MHZ = 1, MAX_MHZ = 30_000;

    private readonly Context ctx;
    private readonly SatnogsDbSatellite Satellite;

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
      string mode = (string)ModeComboBox.SelectedItem;

      try
      {
        var transmitter = UserTransmitters.Add(Satellite, frequency, GetDescription(frequency), mode == UNKNOWN_MODE ? null : mode, GetBaud());
        DialogResult = true;
        ctx.MainWindow.TransmittersChanged(transmitter);
      }
      catch (Exception ex)
      {
        Log.Error(ex, "Failed to add a transmitter");
        UiMessage.Show(this, $"The transmitter was not added.\n\n{ex.Message}", "SkyRoof FF", Tone.Danger);
      }
    }

    private void TextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
      // the first ones come while the dialog is being created
      if (IsInitialized) ValidateAll();
    }

    private void ValidateAll()
    {
      var frequency = GetFrequency();
      bool baudOk = BaudTextBox.Text.Trim() == "" || GetBaud() != null;
      Field.SetErrorText(FrequencyTextBox, frequency == null ? "Enter the frequency in MHz, for example 137.740" : null);
      Field.SetErrorText(BaudTextBox, baudOk ? null : "Enter a number, for example 9600");
      OkBtn.IsEnabled = frequency != null && baudOk && DescriptionTextBox.Text.Trim() != "";

      HintLabel.Text = frequency is long hz && SignalParamsResolver.IsOrbcommDownlink(Satellite, hz)
        ? "This is an Orbcomm channel, it is decoded with any mode."
        : "If you do not know the parameters of the signal, start Discover in the Signal Details of the Telemetry panel during a pass.";
    }

    // the transmitters are listed by their descriptions on the toolbar, two equal ones cannot be told apart
    private string GetDescription(long frequency)
    {
      string description = DescriptionTextBox.Text.Trim();
      bool taken = Satellite.Transmitters.Any(tx => string.Equals(tx.description, description, StringComparison.OrdinalIgnoreCase));
      return taken ? $"{description} {frequency / 1e6:F3}" : description;
    }

    private long? GetFrequency()
    {
      return double.TryParse(FrequencyTextBox.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out double mhz)
        && mhz is >= MIN_MHZ and <= MAX_MHZ ? (long)Math.Round(mhz * 1e6) : null;
    }

    private float? GetBaud()
    {
      return float.TryParse(BaudTextBox.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out float baud)
        && baud is > 0 and < 10_000_000 ? baud : null;
    }
  }
}
