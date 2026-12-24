using System.Globalization;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Controls;
  using System.Windows.Input;

  // Date and time as MM/dd HH:mm. The Up and Down keys change the number at the caret
  public class UtcTextBox : TextBox
  {
    private const string FORMAT = "MM/dd HH:mm";
    private static readonly string[] InputFormats = { "M/d H:mm", "M/d Hmm" };
    private DateTime time;

    // the last valid time, if the text is not valid
    public DateTime Value { get => time; set => SetValue(value); }
    public bool IsValid { get; private set; } = true;

    public UtcTextBox()
    {
      // the style of a TextBox does not apply to the classes derived from it
      SetResourceReference(StyleProperty, typeof(TextBox));
    }

    private void SetValue(DateTime value)
    {
      time = value;

      // the clock changes the text while the user may be in the field. The caret tells the Up and Down keys what to change
      (int start, int length) = (SelectionStart, SelectionLength);
      Text = FormatTime(value);
      Select(Math.Min(start, Text.Length), Math.Min(length, Text.Length - Math.Min(start, Text.Length)));
    }

    private static string FormatTime(DateTime value) => value.ToString(FORMAT, CultureInfo.InvariantCulture);

    protected override void OnTextChanged(TextChangedEventArgs e)
    {
      // the seconds are not in the text, keep them until the text says something else
      IsValid = Text == FormatTime(time);
      if (!IsValid && Parse(Text) is DateTime newTime)
      {
        time = newTime;
        IsValid = true;
      }

      if (IsValid) ClearValue(ForegroundProperty);
      else SetResourceReference(ForegroundProperty, "Ui.Brush.Danger");

      base.OnTextChanged(e);
    }

    // there is no year in the text. A QSO cannot be in the future, so on January 1 the 12/31 is last year
    private static DateTime? Parse(string text)
    {
      var tomorrow = DateTime.UtcNow.AddDays(1);

      for (int year = tomorrow.Year; year > tomorrow.Year - 8; year--)
        if (DateTime.TryParseExact($"{year} {text.Trim()}", InputFormats.Select(f => "yyyy " + f).ToArray(),
          CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var result) && result < tomorrow)
          return result;

      return null;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
      base.OnPreviewKeyDown(e);
      if (e.Key is not (Key.Up or Key.Down) || !IsValid) return;

      e.Handled = true;
      int step = e.Key == Key.Up ? 1 : -1;
      int caret = CaretIndex;

      var newTime = caret switch
      {
        <= 2 => time.AddMonths(step),
        <= 5 => time.AddDays(step),
        <= 8 => time.AddHours(step),
        _ => time.AddMinutes(step)
      };

      if (newTime < DateTime.UtcNow.AddDays(1)) Value = newTime;
      CaretIndex = caret;
    }
  }
}
