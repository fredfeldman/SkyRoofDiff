using System.Collections.ObjectModel;
using System.ComponentModel;

namespace SkyRoof
{
  // A node of the telemetry tree. Tag tells what it stands for, see TelemetryItems.cs
  internal class TelemetryNode(string text = "") : INotifyPropertyChanged
  {
    private const int INDENT = 10;

    public event PropertyChangedEventHandler? PropertyChanged;

    internal object? Tag;
    internal TelemetryNode? Parent;
    internal readonly List<TelemetryNode> Children = new();

    public string Text { get; set => SetValue(ref field, value, nameof(Text)); } = text;
    public bool IsGrayed { get; set => SetValue(ref field, value, nameof(IsGrayed)); }
    // use TelemetryTree.SetExpanded to change it
    public bool IsExpanded { get; internal set => SetValue(ref field, value, nameof(IsExpanded)); }
    public bool HasChildren { get; internal set => SetValue(ref field, value, nameof(HasChildren)); }
    public int Level { get; internal set; }
    public double Indent => Level * INDENT;

    private void SetValue<T>(ref T field, T value, string name)
    {
      if (EqualityComparer<T>.Default.Equals(field, value)) return;
      field = value;
      PropertyChanged?.Invoke(this, new(name));
    }
  }


  // The passes and what was received in them. The nodes that are not hidden in a collapsed parent are also in the
  // flat list Rows, so that they can be shown in a list box that creates only the rows on the screen: there may be
  // thousands of image fragments in one pass
  internal class TelemetryTree
  {
    internal readonly List<TelemetryNode> Nodes = new();
    public ObservableCollection<TelemetryNode> Rows { get; } = new();

    internal TelemetryNode? SelectedNode { get; private set; }
    internal event Action? SelectionChanged;

    // the most recently added tree node: either the pass node itself (before it has any leaves) or its
    // last-added leaf. Used only to keep the tree selection following new content (see TrackNewNode).
    // It used to double as "the current pass node" (this node's parent, or itself when it has no leaves),
    // but a co-channel pair has TWO live pass nodes at once, so the pass a frame or image belongs to is
    // resolved by identity in EnsureCurrentPassNode instead of by position here.
    private TelemetryNode? Current;




    //----------------------------------------------------------------------------------------------
    //                                        add nodes
    //----------------------------------------------------------------------------------------------
    internal void AddPass(TelemetryNode node)
    {
      Nodes.Add(node);
      Rows.Add(node);
      TrackNewNode(node);
    }

    /// <summary>Selects the newly added node (pass or leaf) if the tree selection was tracking the previously
    /// current node, or nothing was selected at all; otherwise leaves the user's selection alone. The panel
    /// scrolls a newly selected node into view.</summary>
    internal void TrackNewNode(TelemetryNode newNode)
    {
      bool mustSelect = SelectedNode == null || SelectedNode == Current;
      Current = newNode;
      if (mustSelect) Select(newNode);
    }

    /// <summary>Adds a leaf under the given pass node. Expands the pass node so the new leaf is visible, unless
    /// the user deliberately collapsed it while it already had leaves and is still looking at its summary —
    /// popping it open on every new frame/image would fight that choice.
    /// <para><paramref name="track"/> false adds the leaf without offering it the selection, for a node that
    /// has nothing to show yet: an image node is created on its first fragment, long before it can render,
    /// and following it there replaces whatever is on screen with a blank rectangle. Such a node is tracked
    /// later, on the first update that gives it content — see <c>ShowSsdvImage</c>.</para></summary>
    internal void AddLeaf(TelemetryNode passNode, TelemetryNode leaf, bool track = true)
    {
      bool keepCollapsed = !passNode.IsExpanded && passNode.Children.Count > 0 && SelectedNode == passNode;
      Add(passNode, leaf);
      if (!keepCollapsed) SetExpanded(passNode, true);
      if (track) TrackNewNode(leaf);
    }

    /// <summary>Adds a fragment leaf under the picture or message it belongs to. Deliberately not
    /// <see cref="AddLeaf"/>: it neither expands the parent nor offers the leaf the selection, because a
    /// picture is meant to stay one line in the tree with its fragments folded away underneath. Expanding
    /// here would unfold it on every fragment — nine a second on a Geoscan pass — and selecting a child
    /// would do the same indirectly, since Select expands a node's ancestors to bring it into view.
    /// <para>The picture's own node keeps the selection instead, which <c>ShowSsdvImage</c> gives it once
    /// there is something to look at. Selecting THAT leaves it collapsed: only ancestors are expanded.</para>
    /// </summary>
    internal void AddFragment(TelemetryNode parent, TelemetryNode leaf) => Add(parent, leaf);


    private void Add(TelemetryNode parent, TelemetryNode node)
    {
      node.Parent = parent;
      node.Level = parent.Level + 1;
      if (parent.IsExpanded && IsVisible(parent)) Rows.Insert(EndOf(parent), node);
      parent.Children.Add(node);
      parent.HasChildren = true;
    }

    internal void Clear()
    {
      Current = null;
      Nodes.Clear();
      Select(null);
      Rows.Clear();
    }




    //----------------------------------------------------------------------------------------------
    //                                     select and expand
    //----------------------------------------------------------------------------------------------
    internal void Select(TelemetryNode? node)
    {
      if (node == SelectedNode) return;

      // bring the node into view
      for (var parent = node?.Parent; parent != null; parent = parent.Parent) SetExpanded(parent, true);

      SelectedNode = node;
      SelectionChanged?.Invoke();
    }

    internal void SetExpanded(TelemetryNode node, bool expanded)
    {
      if (node.IsExpanded == expanded) return;

      if (!expanded)
      {
        // the selection must not be hidden
        for (var parent = SelectedNode?.Parent; parent != null; parent = parent.Parent)
          if (parent == node) { Select(node); break; }

        if (IsVisible(node))
        {
          int start = IndexOf(node) + 1;
          for (int i = EndOf(node) - 1; i >= start; i--) Rows.RemoveAt(i);
        }
        node.IsExpanded = false;
      }
      else
      {
        node.IsExpanded = true;
        if (!IsVisible(node)) return;

        int index = IndexOf(node) + 1;
        foreach (var row in VisibleDescendants(node)) Rows.Insert(index++, row);
      }
    }

    private static IEnumerable<TelemetryNode> VisibleDescendants(TelemetryNode node)
    {
      if (!node.IsExpanded) yield break;

      foreach (var child in node.Children)
      {
        yield return child;
        foreach (var row in VisibleDescendants(child)) yield return row;
      }
    }

    private static bool IsVisible(TelemetryNode node)
    {
      for (var parent = node.Parent; parent != null; parent = parent.Parent)
        if (!parent.IsExpanded) return false;
      return true;
    }

    // new nodes are added near the end, so the search starts there
    private int IndexOf(TelemetryNode node)
    {
      for (int i = Rows.Count - 1; i >= 0; i--)
        if (Rows[i] == node) return i;
      return -1;
    }

    // index of the first row that is not under the node
    private int EndOf(TelemetryNode node)
    {
      // the common case, the node is in the last pass
      int end = Rows.Count;
      for (int i = Rows.Count - 1; i >= 0 && Rows[i] != node; i--)
        if (Rows[i].Level <= node.Level) end = i;
      return end;
    }
  }
}
