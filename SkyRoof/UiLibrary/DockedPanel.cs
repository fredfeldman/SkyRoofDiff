namespace SkyRoof
{
  // Base class of the panels that are still written in Windows Forms. Such a panel is a form without
  // a frame, shown inside a WPF dock pane by PanelSlot
  public class DockedPanel : Form
  {
    // a panel on a tab that was never selected has not been laid out, its splitters and columns
    // must not overwrite the saved ones
    protected bool WasShown { get; private set; }

    public DockedPanel()
    {
      TopLevel = false;
      FormBorderStyle = FormBorderStyle.None;
    }

    protected override void OnShown(EventArgs e)
    {
      WasShown = true;
      base.OnShown(e);
    }
  }
}