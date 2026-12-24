namespace SkyRoof
{
  // Base class of the panels written in WPF. Such a panel is the content of a dock pane, see PanelSlot
  public class WpfPanel : System.Windows.Controls.UserControl
  {
    private bool IsClosed;

    // the panel is gone, no matter who closed it
    internal event EventHandler? Closed;

    public void Close()
    {
      if (IsClosed) return;
      IsClosed = true;

      OnClosing();
      Closed?.Invoke(this, EventArgs.Empty);
    }

    // save the settings and release the resources
    protected virtual void OnClosing() { }
  }
}
