using System.Windows.Controls;

namespace SkyRoof
{
  // The place of a panel in the WPF window. Creates the panel when it is opened and closes it properly, so
  // that its closing code always runs
  internal class PanelSlot
  {
    private readonly ContentControl Target;
    private readonly Func<WpfPanel> CreatePanel;
    private bool Opening;

    public WpfPanel? Panel { get; private set; }

    // the panel is gone, no matter who closed it
    public event EventHandler? Closed;

    public PanelSlot(ContentControl target, Func<WpfPanel> createPanel)
    {
      Target = target;
      CreatePanel = createPanel;
    }

    public void Open()
    {
      // some panels show a WaitBox in the constructor. It processes messages, and one of them may be
      // another request to open the same panel
      if (Panel != null || Opening) return;

      Opening = true;
      try { Panel = CreatePanel(); } finally { Opening = false; }

      Panel.Closed += Panel_Closed;
      Target.Content = Panel;
    }

    public void Close()
    {
      Panel?.Close();
    }

    private void Panel_Closed(object? sender, EventArgs e)
    {
      Panel = null;
      Target.Content = null;
      Closed?.Invoke(this, EventArgs.Empty);
    }
  }
}
