using System.Windows.Controls;

namespace SkyRoof
{
  // The place of a Windows Forms panel in the WPF window. Creates the panel when it is opened and closes
  // it properly, so that its FormClosing handler always runs
  internal class PanelSlot
  {
    private readonly ContentControl Target;
    private readonly Func<DockedPanel> CreatePanel;
    private WinFormsHost? Host;
    private bool Opening;

    public DockedPanel? Panel { get; private set; }

    // the panel is gone, no matter who closed it
    public event EventHandler? Closed;

    public PanelSlot(ContentControl target, Func<DockedPanel> createPanel)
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

      Panel.FormClosed += Panel_FormClosed;

      Host = new WinFormsHost { Child = Panel };
      Panel.Show();
      Target.Content = Host;
    }

    public void Close()
    {
      if (Panel == null) return;

      // Form.Close skips the FormClosing event if the form has no window yet, which is the case
      // on a tab that was never selected
      if (!Panel.IsHandleCreated)
      {
        Host!.Child = null;
        _ = Panel.Handle;
      }

      Panel.Close();
    }

    private void Panel_FormClosed(object? sender, FormClosedEventArgs e)
    {
      var host = Host;
      Host = null;
      Panel = null;
      Target.Content = null;

      // the panel is still processing its close message, dispose its parent later
      if (host != null) Target.Dispatcher.BeginInvoke(host.Dispose);

      Closed?.Invoke(this, EventArgs.Empty);
    }
  }
}