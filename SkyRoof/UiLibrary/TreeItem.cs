using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows.Controls;

  // A node of a TreeView that has the Dialog.Tree.Item style
  public class TreeItem : INotifyPropertyChanged
  {
    private string text;
    private bool isExpanded, isSelected;

    public event PropertyChangedEventHandler? PropertyChanged;

    public TreeItem? Parent { get; private set; }
    public ObservableCollection<TreeItem> Children { get; } = new();

    public string Text { get => text; set => Set(ref text, value); }
    public bool IsExpanded { get => isExpanded; set => Set(ref isExpanded, value); }
    public bool IsSelected { get => isSelected; set => Set(ref isSelected, value); }

    public TreeItem(string text)
    {
      this.text = text;

      Children.CollectionChanged += (s, e) =>
      {
        foreach (TreeItem item in e.NewItems ?? Array.Empty<TreeItem>()) item.Parent = this;
      };
    }

    protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
      if (EqualityComparer<T>.Default.Equals(field, value)) return;
      field = value;
      PropertyChanged?.Invoke(this, new(name));
    }

    // the keyboard focus is lost when the focused item is removed, or moved to another place
    public static void FocusSelected(TreeView tree)
    {
      tree.UpdateLayout();

      ItemsControl? container = tree;
      if (tree.SelectedItem is TreeItem item)
      {
        if (item.Parent != null) container = tree.ItemContainerGenerator.ContainerFromItem(item.Parent) as ItemsControl;
        container = container?.ItemContainerGenerator.ContainerFromItem(item) as ItemsControl;
      }

      (container ?? tree).Focus();
    }
  }
}
