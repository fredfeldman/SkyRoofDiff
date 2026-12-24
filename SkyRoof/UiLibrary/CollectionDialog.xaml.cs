using System.Collections;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Controls;

  // Edits a list of objects that is a value of a property
  public partial class CollectionDialog : DialogWindow
  {
    private readonly IList Items;

    // the changes are made in this list, also if the user cancels the dialog
    public CollectionDialog(string title, IList items)
    {
      InitializeComponent();
      Title = title;
      Items = items;
      ShowItems(0);
    }

    private void ShowItems(int index)
    {
      // the names of the items may have changed
      ItemList.ItemsSource = Items.Cast<object>().Select((item, i) => new KeyValuePair<int, string>(i, item.ToString() ?? "")).ToArray();
      ItemList.DisplayMemberPath = "Value";
      ItemList.SelectedIndex = Math.Min(index, Items.Count - 1);
      EnableButtons();
    }

    private void EnableButtons()
    {
      int index = ItemList.SelectedIndex;
      RemoveBtn.IsEnabled = index >= 0;
      UpBtn.IsEnabled = index > 0;
      DownBtn.IsEnabled = index >= 0 && index < Items.Count - 1;
    }

    private object? ShownItem;

    private void ItemList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
      EnableButtons();

      object? item = ItemList.SelectedIndex < 0 ? null : Items[ItemList.SelectedIndex];
      if (item == null && Items.Count > 0 || item == ShownItem) return;

      ShownItem = item;
      Table.SetRows(item == null ? [] : PropertyRow.CreateRows(item));
    }

    private void Table_ValueChanged(object? sender, PropertyChangedArgs e)
    {
      ShowItems(ItemList.SelectedIndex);
    }

    private void AddBtn_Click(object sender, RoutedEventArgs e)
    {
      Items.Add(Activator.CreateInstance(Items.GetType().GetGenericArguments()[0]));
      ShowItems(Items.Count - 1);
    }

    private void RemoveBtn_Click(object sender, RoutedEventArgs e)
    {
      int index = ItemList.SelectedIndex;
      Items.RemoveAt(index);
      ShowItems(index);
    }

    private void UpBtn_Click(object sender, RoutedEventArgs e)
    {
      MoveItem(-1);
    }

    private void DownBtn_Click(object sender, RoutedEventArgs e)
    {
      MoveItem(1);
    }

    private void MoveItem(int delta)
    {
      int index = ItemList.SelectedIndex;
      (Items[index], Items[index + delta]) = (Items[index + delta], Items[index]);
      ShowItems(index + delta);
    }

    private void OkBtn_Click(object sender, RoutedEventArgs e)
    {
      DialogResult = true;
    }
  }
}
