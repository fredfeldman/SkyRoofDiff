using System.ComponentModel;
using UILibrary.Wpf.Docking;

namespace SkyRoof
{
  // A dock pane with a panel in it, see PanelSlot. The panel exists only while the pane is open
  internal class PanelPane : UiDockPane
  {
    public readonly PanelSlot Slot;
    public readonly string MenuText;
    public readonly Size FloatSize;

    public PanelPane(string id, string title, string menuText, Size floatSize, Func<WpfPanel> createPanel)
    {
      PaneId = id;
      Title = title;
      MenuText = menuText;
      FloatSize = floatSize;
      DefaultSide = DockSide.Bottom;
      IsOpen = false;

      // the panels have margins of their own
      Padding = new(2, 0, 2, 2);

      // a floating pane is still a logical child of the main window. Without a focus scope of its own the main
      // window would remember the focused element of the pane, and WPF would pass an unhandled command between
      // the two windows endlessly
      System.Windows.Input.FocusManager.SetIsFocusScope(this, true);

      Slot = new PanelSlot(this, createPanel);
      Slot.Closed += (s, e) => IsOpen = false;

      // not at once: the dock host may be in the middle of its layout, and closing a panel can show a message box
      DependencyPropertyDescriptor.FromProperty(IsOpenProperty, typeof(UiDockPane))
        .AddValueChanged(this, (s, e) => Dispatcher.BeginInvoke(SyncPanel));
    }

    // creates or closes the panel to match the state of the pane
    public void SyncPanel()
    {
      if (IsOpen) Slot.Open();

      // not else: the pane may have been closed while the panel was being created
      if (!IsOpen) Slot.Close();
    }
  }
}