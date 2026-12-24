using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Controls;
  using System.Windows.Input;
  using System.Windows.Media;

  // A row of PanelTable
  public abstract class TableItem : INotifyPropertyChanged
  {
    private bool isCurrent;

    public event PropertyChangedEventHandler? PropertyChanged;

    public Brush? Tint { get; protected init; }
    public bool IsBold { get; protected init; }
    public bool IsInactive { get; protected init; }
    public bool IsStruckOut { get; protected init; }

    // has a check mark
    public bool IsCurrent { get => isCurrent; set => Set(ref isCurrent, value); }

    // called when the tooltip is about to open
    public abstract string GetToolTipText();

    protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
      if (EqualityComparer<T>.Default.Equals(field, value)) return;
      field = value;
      PropertyChanged?.Invoke(this, new(name));
    }
  }




  // A read-only table for the panels. The user does not select a row in it but picks one, and the panel
  // marks the picked item with TableItem.IsCurrent. Looks are in PanelStyles.xaml
  public class PanelTable : DataGrid
  {
    // the user has clicked on a row or moved to it with the keyboard
    public event EventHandler<TableItem>? ItemPicked;

    // the row that the context menu is for
    public TableItem? ContextItem { get; private set; }

    public PanelTable()
    {
      // the style of a DataGrid does not apply to the classes derived from it
      SetResourceReference(StyleProperty, typeof(DataGrid));

      // otherwise the table selects the first row of a new list, and that looks like a choice of the user
      IsSynchronizedWithCurrentItem = false;

      AutoGenerateColumns = false;
      IsReadOnly = true;
      CanUserAddRows = false;
      CanUserDeleteRows = false;
      CanUserReorderColumns = false;
      CanUserResizeRows = false;
      CanUserSortColumns = false;
      SelectionMode = DataGridSelectionMode.Single;
      SelectionUnit = DataGridSelectionUnit.FullRow;
      BorderThickness = new(0);

      AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnScrollChanged));
    }

    // when the rows are in groups, the DataGrid does not fit its star columns to the new width
    private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
      if (e.ViewportWidthChange == 0) return;

      foreach (var column in Columns.Where(c => c.Width.IsStar))
      {
        var width = column.Width;
        column.Width = new(column.ActualWidth);
        column.Width = new(width.Value, DataGridLengthUnitType.Star);
      }
    }

    protected override void OnLoadingRow(DataGridRowEventArgs e)
    {
      base.OnLoadingRow(e);

      var row = e.Row;
      row.Background = (row.Item as TableItem)?.Tint ?? Brushes.Transparent;

      // the event comes only if there is something to show, the text is replaced in the handler
      row.ToolTip = " ";
      row.ToolTipOpening -= Row_ToolTipOpening;
      row.ToolTipOpening += Row_ToolTipOpening;
    }

    private static void Row_ToolTipOpening(object sender, ToolTipEventArgs e)
    {
      var row = (DataGridRow)sender;
      string text = (row.Item as TableItem)?.GetToolTipText() ?? "";
      if (text == "") e.Handled = true;
      else row.ToolTip = text;
    }




    //----------------------------------------------------------------------------------------------
    //                                        pick
    //----------------------------------------------------------------------------------------------
    // the mouse does not go through the selection of the DataGrid, because that also follows the pointer
    // while the button is down, and does not report a click on the row that is already selected
    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
      base.OnPreviewMouseLeftButtonDown(e);
      if (ItemPicked == null || FindItem(e.OriginalSource) is not TableItem item) return;

      e.Handled = true;
      Focus();
      CurrentCell = new(item, Columns[0]); // the arrow keys start from here
      ItemPicked(this, item);
    }

    protected override void OnPreviewMouseRightButtonDown(MouseButtonEventArgs e)
    {
      base.OnPreviewMouseRightButtonDown(e);
      if (ItemPicked != null && FindItem(e.OriginalSource) != null) e.Handled = true;
    }

    protected override void OnContextMenuOpening(ContextMenuEventArgs e)
    {
      // the position is negative if the menu is opened with the keyboard
      ContextItem = e.CursorLeft < 0 ? CurrentItem as TableItem : FindItem(e.OriginalSource);
      if (ContextItem == null) e.Handled = true;
      base.OnContextMenuOpening(e);
    }

    protected override void OnSelectionChanged(SelectionChangedEventArgs e)
    {
      base.OnSelectionChanged(e);
      if (ItemPicked == null || SelectedItem is not TableItem item) return;

      // the DataGrid marks the cells after this event, if the row is unselected now they stay marked
      Dispatcher.BeginInvoke(UnselectAll);
      ItemPicked(this, item);
    }

    // when the row with the keyboard focus is replaced or moved, the table loses the focus and the arrow
    // keys do not continue from that row
    public void ChangeRows(Action change)
    {
      bool focused = IsKeyboardFocusWithin;
      object? current = CurrentItem;
      change();

      if (!Items.Contains(current)) current = Items.OfType<TableItem>().FirstOrDefault(item => item.IsCurrent);
      if (current != null) CurrentCell = new(current, Columns[0]);
      if (!focused) return;

      // the arrow keys work only if the focus is on a cell. A row that is scrolled out of view has no cells,
      // it is not scrolled back because of a refresh
      UpdateLayout();
      var cell = current == null ? null : Columns[0].GetCellContent(current)?.Parent as DataGridCell;
      if (cell?.Focus() != true) Focus();
    }

    private static TableItem? FindItem(object source)
    {
      var element = source as DependencyObject;
      while (element != null && element is not DataGridRow)
        element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);

      return (element as DataGridRow)?.Item as TableItem;
    }
  }
}
