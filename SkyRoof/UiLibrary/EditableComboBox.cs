namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Controls;
  using System.Windows.Input;

  // A combo box where the text is what counts, and the list only helps to enter it. The text may be not in
  // the list. The text search of WPF is off because it completes the text with the first item that starts
  // with it, e.g. AO-7 with AO-73
  public class EditableComboBox : ComboBox
  {
    private bool Synchronizing;

    // comes when the text is changed either by the user or by the program
    public event EventHandler? TextEdited;

    public EditableComboBox()
    {
      // the style of a ComboBox does not apply to the classes derived from it
      SetResourceReference(StyleProperty, typeof(ComboBox));
      IsEditable = true;
      IsTextSearchEnabled = false;
    }

    // spelled as in the list, if it is there
    public void SetText(string? text)
    {
      Text = FindItem(text) ?? text ?? "";
    }

    public string? FindItem(string? text)
    {
      return Items.OfType<string>().FirstOrDefault(s => s.Equals(text, StringComparison.OrdinalIgnoreCase));
    }

    // the selected item may be left from before the text was changed. If the user picked the same item
    // again, the text would not follow
    private void SelectItemByText()
    {
      string text = Text;
      Synchronizing = true;
      SelectedItem = FindItem(text);
      Text = text;
      Synchronizing = false;
    }

    protected override void OnDropDownOpened(EventArgs e)
    {
      SelectItemByText();
      base.OnDropDownOpened(e);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
      if (!IsDropDownOpen && e.Key is Key.Up or Key.Down) SelectItemByText();
      base.OnPreviewKeyDown(e);
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
      base.OnPropertyChanged(e);
      if (e.Property == TextProperty && !Synchronizing) TextEdited?.Invoke(this, EventArgs.Empty);
    }
  }
}
