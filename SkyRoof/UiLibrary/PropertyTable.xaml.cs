using System.Collections;
using System.Collections.ObjectModel;
using Newtonsoft.Json;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Controls;
  using System.Windows.Controls.Primitives;
  using System.Windows.Input;
  using System.Windows.Media;
  using UILibrary.Wpf.Controls;

  public class PropertyChangedArgs(PropertyRow row, object? oldValue, bool isReset) : EventArgs
  {
    public PropertyRow Row { get; } = row;
    public object? OldValue { get; } = oldValue;
    public bool IsReset { get; } = isReset;
  }




  // The properties of an object, described by their attributes, same as in the PropertyGrid of Windows Forms.
  // UiPropertyGrid of UILibrary does not show objects inside of an object
  public partial class PropertyTable : UserControl
  {
    // names of the web colors, brushes are the values
    private static readonly PropertyChoice[] KnownColors = Enum.GetValues<System.Drawing.KnownColor>()
      .Select(System.Drawing.Color.FromKnownColor)
      .Where(color => !color.IsSystemColor && color.A == 255)
      .Select(color => new PropertyChoice(WpfBrushes.Create(color), color.Name))
      .ToArray();

    public static readonly DependencyProperty LabelWidthProperty = DependencyProperty.Register(nameof(LabelWidth), typeof(double),
      typeof(PropertyTable), new PropertyMetadata(200d, (d, e) => ((PropertyTable)d).MoveDivider()));

    private readonly ObservableCollection<PropertyRow> VisibleRows = new();
    private IReadOnlyList<PropertyRow> Rows = [];

    // the user has changed or reset a value, it is already in the object
    public event EventHandler<PropertyChangedArgs>? ValueChanged;

    // has the Reset command
    public bool CanReset { get; set; }

    public double LabelWidth { get => (double)GetValue(LabelWidthProperty); set => SetValue(LabelWidthProperty, value); }

    private PropertyRow? SelectedRow => List.SelectedItem as PropertyRow;

    public PropertyTable()
    {
      InitializeComponent();
      List.ItemsSource = VisibleRows;
      MoveDivider();
    }

    public void SetRows(IReadOnlyList<PropertyRow> rows)
    {
      Rows = rows;
      VisibleRows.Clear();
      foreach (var row in rows.SelectMany(GetVisible)) VisibleRows.Add(row);
      ShowDescription();
    }

    public void Refresh()
    {
      foreach (var row in Rows) row.Refresh();
    }




    //----------------------------------------------------------------------------------------------
    //                                       label width
    //----------------------------------------------------------------------------------------------
    // saved in pixels, same as the column widths
    public void RestoreLabelWidth(string key, UiSettings ui)
    {
      if (ui.PropertyGridLabelWidths.TryGetValue(key, out int width)) LabelWidth = Math.Max(60, width / VisualTreeHelper.GetDpi(this).DpiScaleX);
    }

    public void SaveLabelWidth(string key, UiSettings ui)
    {
      ui.PropertyGridLabelWidths[key] = (int)Math.Round(LabelWidth * VisualTreeHelper.GetDpi(this).DpiScaleX);
    }

    private void MoveDivider()
    {
      Divider.Margin = new(LabelWidth - 4, 0, 0, 0);
    }

    private void Divider_DragDelta(object sender, DragDeltaEventArgs e)
    {
      LabelWidth = Math.Max(60, Math.Min(ActualWidth - 80, LabelWidth + e.HorizontalChange));
    }




    //----------------------------------------------------------------------------------------------
    //                                     expand and select
    //----------------------------------------------------------------------------------------------
    private static IEnumerable<PropertyRow> GetVisible(PropertyRow row)
    {
      yield return row;
      if (!row.IsExpanded) yield break;
      foreach (var child in row.Children.SelectMany(GetVisible)) yield return child;
    }

    private void SetExpanded(PropertyRow row, bool expanded)
    {
      if (!row.HasChildren || row.IsExpanded == expanded) return;

      int index = VisibleRows.IndexOf(row) + 1;
      if (!expanded)
      {
        // the focus must not stay in a row that disappears
        var hidden = GetVisible(row).Skip(1).ToHashSet();
        if (SelectedRow != null && hidden.Contains(SelectedRow)) SelectRow(row);
        for (int i = 0; i < hidden.Count; i++) VisibleRows.RemoveAt(index);
      }

      row.IsExpanded = expanded;

      if (expanded)
        foreach (var child in GetVisible(row).Skip(1)) VisibleRows.Insert(index++, child);
    }

    // expands a row of the top level and the rows in it
    public void ExpandSection(string id)
    {
      var section = Rows.FirstOrDefault(row => row.Id == id);
      if (section == null) return;

      SetExpanded(section, true);
      foreach (var row in section.Children) SetExpanded(row, true);

      List.SelectedItem = section;

      // the section is at the top if there is enough space after it
      Loaded += (s, e) =>
      {
        List.ScrollIntoView(VisibleRows[^1]);
        List.UpdateLayout();
        List.ScrollIntoView(section);
        SelectRow(section);
      };
    }

    private void SelectRow(PropertyRow row)
    {
      List.SelectedItem = row;
      List.ScrollIntoView(row);
      List.UpdateLayout();
      (List.ItemContainerGenerator.ContainerFromItem(row) as ListBoxItem)?.Focus();
    }

    private void Toggle_Click(object sender, RoutedEventArgs e)
    {
      var row = GetRow(sender);
      SetExpanded(row, !row.IsExpanded);
    }

    private void Row_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
      var row = GetRow(sender);
      if (e.ChangedButton == MouseButton.Left && row.HasChildren && FindParent<ToggleButton>(e.OriginalSource) == null)
        SetExpanded(row, !row.IsExpanded);
    }

    // also when the focus goes to the editor in the row
    private void Row_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
      ((ListBoxItem)sender).IsSelected = true;
    }

    // the focus must be in the row that the menu is for, because it returns to the same place when the menu closes,
    // and selects the row that it is in
    private void Row_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
      var item = (ListBoxItem)sender;
      if (!item.IsKeyboardFocusWithin) item.Focus();
      item.IsSelected = true;
    }

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
      // the event also comes from the combo boxes in the rows
      if (e.OriginalSource == List) ShowDescription();
    }

    private void ShowDescription()
    {
      DescriptionTitle.Text = SelectedRow?.Name ?? "";
      DescriptionText.Text = SelectedRow?.Description ?? "";
    }

    private static PropertyRow GetRow(object sender) => (PropertyRow)((FrameworkElement)sender).DataContext;

    private static T? FindParent<T>(object source) where T : DependencyObject
    {
      var element = source as DependencyObject;
      while (element != null && element is not T)
        element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);

      return element as T;
    }

    // the focusable control in the row
    private Control? FindEditor(PropertyRow row)
    {
      return List.ItemContainerGenerator.ContainerFromItem(row) is ListBoxItem item ? FindEditor(item) : null;
    }

    private static Control? FindEditor(DependencyObject parent)
    {
      for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
      {
        var child = VisualTreeHelper.GetChild(parent, i);
        if (child is Control { Focusable: true, IsEnabled: true, IsVisible: true } control and (TextBox or PasswordBox or ComboBox or ButtonBase)) return control;
        if (FindEditor(child) is Control found) return found;
      }

      return null;
    }




    //----------------------------------------------------------------------------------------------
    //                                        keyboard
    //----------------------------------------------------------------------------------------------
    private void List_PreviewKeyDown(object sender, KeyEventArgs e)
    {
      if (SelectedRow is not PropertyRow row) return;

      // the focus is on the row
      if (e.OriginalSource is ListBoxItem)
      {
        var editor = FindEditor(row);

        switch (e.Key)
        {
          case Key.Right or Key.Add when row.HasChildren: SetExpanded(row, true); break;
          case Key.Left or Key.Subtract when row.IsExpanded: SetExpanded(row, false); break;
          case Key.Left: if (FindParentRow(row) is PropertyRow parent) SelectRow(parent); break;
          case Key.Space when editor is CheckBox: SetValue(row, !row.IsChecked); break;
          case Key.Space when editor is Button button: OpenEditor(button, row); break;
          case Key.F2 when editor != null: editor.Focus(); break;
          case Key.Tab when editor != null && Keyboard.Modifiers == ModifierKeys.None: editor.Focus(); break;
          default: return;
        }
      }

      // the focus is in the editor
      else if (e.Key == Key.Tab && Keyboard.Modifiers == ModifierKeys.Shift) SelectRow(row);
      else return;

      e.Handled = true;
    }

    private PropertyRow? FindParentRow(PropertyRow row)
    {
      return VisibleRows.FirstOrDefault(parent => parent.Children.Contains(row));
    }

    // typing in a selected row replaces its value
    private void List_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
      if (e.OriginalSource is not ListBoxItem || SelectedRow is not PropertyRow row) return;
      if (e.Text.Length == 0 || char.IsControl(e.Text[0])) return;

      // the caret cannot be moved in a password box, send the text to it
      if (FindEditor(row) is PasswordBox passwordBox)
      {
        passwordBox.Focus();
        TextCompositionManager.StartComposition(new TextComposition(InputManager.Current, passwordBox, e.Text));
        e.Handled = true;
        return;
      }

      if (FindEditor(row) is not TextBox { IsReadOnly: false } box) return;

      box.Focus();
      box.SetCurrentValue(TextBox.TextProperty, e.Text);
      box.CaretIndex = box.Text.Length;
      e.Handled = true;
    }

    // the wheel over a combo box that has the focus scrolls the table, it does not change the value
    private void List_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
      if (FindParent<ComboBox>(e.OriginalSource) is not { IsDropDownOpen: false }) return;

      e.Handled = true;
      List.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, Source = List });
      var viewer = FindViewer(List);
      viewer?.ScrollToVerticalOffset(viewer.VerticalOffset - e.Delta / 120d * 48);
    }

    private static ScrollViewer? FindViewer(DependencyObject parent)
    {
      while (parent is not (null or ScrollViewer))
        parent = VisualTreeHelper.GetChildrenCount(parent) > 0 ? VisualTreeHelper.GetChild(parent, 0) : null!;

      return parent as ScrollViewer;
    }




    //----------------------------------------------------------------------------------------------
    //                                      set value
    //----------------------------------------------------------------------------------------------
    private void SetValue(PropertyRow row, object? value)
    {
      object? oldValue = row.Value;
      if (row.IsReadOnly || Equals(oldValue, value)) { row.Refresh(); return; }

      try
      {
        row.SetValue(value);
        ValueChanged?.Invoke(this, new(row, oldValue, false));
      }
      catch (Exception ex)
      {
        ShowError(ex.InnerException?.Message ?? ex.Message);
      }
      finally
      {
        // the new value may be corrected by the event handler, and may affect the other rows
        Refresh();
      }
    }

    private void SetText(PropertyRow row, string text)
    {
      if (row.IsReadOnly || text == row.Text) return;

      object? value;
      try
      {
        value = row.TextToValue(text);
      }
      catch (Exception)
      {
        row.Refresh();
        ShowError($"Invalid value of {row.Name}: \"{text}\"");
        return;
      }

      SetValue(row, value);
    }

    private void ShowError(string text)
    {
      UiMessage.Show(this, text, "Error", Tone.Warning);
    }

    private void ResetMNU_Click(object sender, RoutedEventArgs e)
    {
      if (SelectedRow is not { CanReset: true } row) return;

      object? oldValue = row.Value;
      row.ResetValue();
      ValueChanged?.Invoke(this, new(row, oldValue, true));
      Refresh();
    }

    private void List_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
      bool isText = FindParent<TextBox>(e.OriginalSource) != null;
      if (!isText && !CanReset || SelectedRow == null) e.Handled = true;

      CutMNU.Visibility = CopyMNU.Visibility = PasteMNU.Visibility = isText ? Visibility.Visible : Visibility.Collapsed;
      ResetMNU.Visibility = CanReset ? Visibility.Visible : Visibility.Collapsed;
      MenuSeparator.Visibility = isText && CanReset ? Visibility.Visible : Visibility.Collapsed;
      ResetMNU.IsEnabled = SelectedRow?.CanReset == true;
    }




    //----------------------------------------------------------------------------------------------
    //                                       editors
    //----------------------------------------------------------------------------------------------
    private void CheckBox_Click(object sender, RoutedEventArgs e)
    {
      var box = (CheckBox)sender;
      SetValue(GetRow(sender), box.IsChecked == true);

      // the click has changed the state of the check box, show the state of the property again
      box.GetBindingExpression(ToggleButton.IsCheckedProperty)?.UpdateTarget();
    }

    private void TextBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
      if (Mouse.LeftButton == MouseButtonState.Released) ((TextBox)sender).SelectAll();
    }

    private void TextBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
      // the menu of the text box, the box keeps its state
      if (e.NewFocus is ContextMenu || e.NewFocus is MenuItem) return;
      if (((TextBox)sender).DataContext is PropertyRow row) SetText(row, ((TextBox)sender).Text);
    }

    private void TextBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
      var box = (TextBox)sender;
      var row = GetRow(sender);
      if (!HandleTextKey(e.Key, row, box.Text)) return;

      e.Handled = true;
      box.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget();
      box.SelectAll();
    }

    // true if the key was used and the box must show the value of the row again
    private bool HandleTextKey(Key key, PropertyRow row, string text)
    {
      switch (key)
      {
        // these keys close the dialog if there is nothing to apply or to discard
        case Key.Enter when text != row.Text: SetText(row, text); return true;
        case Key.Escape when text != row.Text: return true;

        case Key.Up or Key.Down:
          int index = VisibleRows.IndexOf(row) + (key == Key.Up ? -1 : 1);
          if (index >= 0 && index < VisibleRows.Count) SelectRow(VisibleRows[index]);
          return true;

        default: return false;
      }
    }

    // the new password is set if something was entered. To delete the password, use the Reset command
    private void SetPassword(PasswordBox box)
    {
      string password = box.Password;
      box.Clear();
      if (password != "" && box.DataContext is PropertyRow { Kind: PropertyKind.Password } row) SetValue(row, password);
    }

    private void PasswordBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
      if (e.NewFocus is ContextMenu || e.NewFocus is MenuItem) return;
      SetPassword((PasswordBox)sender);
    }

    private void PasswordBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
      var box = (PasswordBox)sender;

      switch (e.Key)
      {
        // these keys close the dialog if there is nothing to apply or to discard
        case Key.Enter when box.Password != "": SetPassword(box); break;
        case Key.Escape when box.Password != "": box.Clear(); break;

        case Key.Up or Key.Down:
          int index = VisibleRows.IndexOf(GetRow(sender)) + (e.Key == Key.Up ? -1 : 1);
          if (index >= 0 && index < VisibleRows.Count) SelectRow(VisibleRows[index]);
          break;

        default: return;
      }

      e.Handled = true;
    }

    private void ComboBox_DropDownOpened(object sender, EventArgs e)
    {
      if (((ComboBox)sender).DataContext is PropertyRow { Kind: PropertyKind.Choice } row) row.LoadChoices();
    }

    private void ComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
      // the event comes also when the list is loaded, or the row gets another element
      var box = (ComboBox)sender;
      if (box.SelectedItem is not PropertyChoice choice || box.DataContext is not PropertyRow { Kind: PropertyKind.Choice } row) return;
      if (row.Choices.Contains(choice) && choice != row.SelectedChoice) SetValue(row, choice.Value);
    }

    // the text box in the combo box is made for a higher row
    private void ColorBox_Loaded(object sender, RoutedEventArgs e)
    {
      var box = (ComboBox)sender;
      if (box.Template?.FindName("PART_EditableTextBox", box) is TextBox textBox) textBox.Padding = new(5, 0, 0, 0);
    }

    private void ColorBox_DropDownOpened(object? sender, EventArgs e)
    {
      var box = (ComboBox)sender!;
      box.ItemsSource ??= KnownColors;
    }

    private void ColorBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
      // the choice is the same if only the text was edited
      var box = (ComboBox)sender;
      if (box.SelectedItem is PropertyChoice choice && box.DataContext is PropertyRow { Kind: PropertyKind.Color } row) SetText(row, choice.Text);
    }

    private void ColorBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
      var box = (ComboBox)sender;
      if (box.IsKeyboardFocusWithin || box.IsDropDownOpen || e.NewFocus is ContextMenu || e.NewFocus is MenuItem) return;
      if (box.DataContext is PropertyRow { Kind: PropertyKind.Color } row) SetText(row, box.Text);
    }

    private void ColorBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
      var box = (ComboBox)sender;
      if (box.IsDropDownOpen || Keyboard.Modifiers != ModifierKeys.None || !HandleTextKey(e.Key, GetRow(sender), box.Text)) return;

      e.Handled = true;
      box.GetBindingExpression(ComboBox.TextProperty)?.UpdateTarget();
    }

    private void EditorButton_Click(object sender, RoutedEventArgs e)
    {
      OpenEditor((Button)sender, GetRow(sender));
    }

    private void OpenEditor(Button button, PropertyRow row)
    {
      if (row.Kind == PropertyKind.Flags) OpenFlagsMenu(button, row);
      else EditCollection(row);
    }

    private void OpenFlagsMenu(Button button, PropertyRow row)
    {
      var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom };

      foreach (object flag in Enum.GetValues(row.PropertyType))
      {
        int bit = Convert.ToInt32(flag);
        var item = new MenuItem { Header = flag.ToString(), IsCheckable = true, StaysOpenOnClick = true, IsChecked = (Convert.ToInt32(row.Value) & bit) != 0 };
        item.Click += (s, e) =>
        {
          int value = Convert.ToInt32(row.Value);
          SetValue(row, Enum.ToObject(row.PropertyType, item.IsChecked ? value | bit : value & ~bit));
        };
        menu.Items.Add(item);
      }

      menu.IsOpen = true;
    }

    private void EditCollection(PropertyRow row)
    {
      // a copy, so that the changes can be cancelled
      var list = (IList)JsonConvert.DeserializeObject(row.Value == null ? "[]" : JsonConvert.SerializeObject(row.Value), row.PropertyType)!;
      if (new CollectionDialog(row.Name, list).ShowDialog()) SetValue(row, list);
    }
  }
}
