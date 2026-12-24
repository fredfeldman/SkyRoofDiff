namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Controls;

  // A card in the QSO Entry panel with the name of a field and its editor. Looks are in QsoEntryPanel.xaml
  public class QsoField : HeaderedContentControl
  {
    public static readonly DependencyProperty IsEditedProperty = DependencyProperty.Register(nameof(IsEdited), typeof(bool),
      typeof(QsoField), new PropertyMetadata(false));

    // the bit in the settings that makes the field visible
    public QsoFields Field { get; set; }

    // the value was entered by the operator and must not be replaced by the program. Shown as a colored ring
    public bool IsEdited { get => (bool)GetValue(IsEditedProperty); set => SetValue(IsEditedProperty, value); }
  }
}
