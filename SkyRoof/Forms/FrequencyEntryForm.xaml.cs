namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Input;

  /// <summary>A dialog for manual entry of the frequency.</summary>
  /// <remarks>This dialog is used in the <see cref="FrequencyWidget"/> control
  /// for manual entry of the frequency to tune to.</remarks>
  public partial class FrequencyEntryForm : DialogWindow
  {
    // the last one is first
    private static readonly List<string> RecentFrequencies = new();

    // in Hertz
    private Int64 EnteredFrequency;

    /// <summary>Initializes a new instance of the <see cref="FrequencyEntryForm" /> class.</summary>
    private FrequencyEntryForm()
    {
      ClosesOnEscape = true;
      InitializeComponent();
      FrequencyComboBox.ItemsSource = RecentFrequencies;
    }

    /// <summary>Asks the user for the frequency.</summary>
    /// <returns>The frequency in Hertz, or 0 if the user closed the dialog.</returns>
    public static Int64 AskFrequency()
    {
      var dialog = new FrequencyEntryForm { TopLeft = ScreenInfo.CursorPosition };
      return dialog.ShowDialog() ? dialog.EnteredFrequency : 0;
    }

    private void ComboBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
      //allow only digits, control keys and a  single decimal point
      if (e.Text.Any(c => !char.IsControl(c) && !char.IsDigit(c) && c != '.')) e.Handled = true;
      if (e.Text.Contains('.') && FrequencyComboBox.Text.Contains('.')) e.Handled = true;
    }

    private void TuneBtn_Click(object sender, RoutedEventArgs e)
    {
      if (!double.TryParse(FrequencyComboBox.Text, out double result))
      {
        //invalid input, e.g., copy-pasted
        Console.Beep();
        return;
      }

      //save entered value
      EnteredFrequency = (Int64)Math.Round(result);

      //format and add to MRU
      string formattedResult = $"{result:N0}";
      RecentFrequencies.Remove(formattedResult);
      RecentFrequencies.Insert(0, formattedResult);

      DialogResult = true;
    }
  }
}
