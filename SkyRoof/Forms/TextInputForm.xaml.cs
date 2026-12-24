namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using UILibrary.Wpf.Controls;

  // simple modal text prompt
  public partial class TextInputForm : DialogWindow
  {
    private TextInputForm()
    {
      InitializeComponent();
    }

    // shows the prompt modally; returns the entered (trimmed) text, or null if cancelled
    public static string? PromptForText(string title, string prompt, string initial = "")
    {
      var form = new TextInputForm { Title = title };
      Field.SetLabel(form.InputBox, prompt);
      form.InputBox.Text = initial;
      form.InputBox.SelectAll();

      return form.ShowDialog() ? form.InputBox.Text.Trim() : null;
    }

    private void OkBtn_Click(object sender, RoutedEventArgs e)
    {
      DialogResult = true;
    }
  }
}
