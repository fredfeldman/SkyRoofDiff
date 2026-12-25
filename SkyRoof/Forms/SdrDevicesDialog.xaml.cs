using System.ComponentModel;
using System.Windows.Interop;
using Serilog;
using VE3NEA;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Controls;
  using System.Windows.Input;

  public partial class SdrDevicesDialog : DialogWindow
  {
    private readonly Context ctx;
    private List<SoapySdrDeviceInfo> Devices = [];
    private string? SelectedDeviceName;

    public SdrDevicesDialog(Context ctx)
    {
      this.ctx = ctx;
      InitializeComponent();

      Grid.RestoreLabelWidth("SdrDevicesDialog", ctx.Settings.Ui);
      SelectedDeviceName = ctx.Settings.Sdr.SelectedDeviceName;
      BuildDeviceList();
    }

    private void BuildDeviceList()
    {
      // previously detected devices
      Devices = Utils.DeepClone(ctx.Settings.Sdr.Devices);
      Devices.AddRange(AddedDevices);
      var oldNames = Devices.Select(x => x.Name).ToList();

      // look for the radios entered by address while the drivers look for the others
      var antSdrs = Devices.Where(dev => dev.IsAntSdr).ToList();
      var probes = antSdrs.Select(dev => Task.Run(() => AntSdr.Probe(dev.KwArgs[AntSdr.ADDRESS_KEY]))).ToArray();

      // currently available local devices
      var localDevices = SoapySdr.EnumerateDevices();

      // currently available remote devices
      IEnumerable<SoapySdrDeviceInfo> remoteDevices = [];
      if (ctx.Settings.SoapyRemote.Enabled)      
      {
        string host = $"{ctx.Settings.SoapyRemote.Host}:{ctx.Settings.SoapyRemote.Port}";
        Log.Information("Listing remote SDR devices...");
        remoteDevices = SoapySdr.EnumerateDevices($"remote={host}, driver=remote").Where(dev => dev.KwArgs["remote:driver"] != "audio");
        foreach (var device in remoteDevices) device.KwArgs["label"] = $"Remote: {device.Name}";
      }

      // merge local and remote devices
      var presentDevices = localDevices.Concat(remoteDevices);

      // keep previously detected devices 
      var presentNames = presentDevices.Select(x => x.Name).ToList();
      foreach (var dev in Devices) dev.Present = presentNames.Contains(dev.Name);

      try { Task.WaitAll(probes); } catch (AggregateException) { }
      for (int i = 0; i < antSdrs.Count; i++) antSdrs[i].Present = probes[i].IsCompletedSuccessfully;

      // add new devices. The driver of the PlutoSDR may find a radio that was entered by address
      var antSdrUris = antSdrs.Select(dev => dev.KwArgs["uri"]).ToList();
      var newDevices = presentDevices.Where(dev => !oldNames.Contains(dev.Name) &&
        !antSdrUris.Contains(dev.KwArgs.GetValueOrDefault("uri") ?? "")).ToList();
      foreach (var dev in newDevices) ctx.MainWindow.SuggestSdrSettings(dev);
      Devices.AddRange(newDevices);

      ShowDevices();
    }

    private void ShowDevices()
    {
      // the selection changes to nothing when the list is replaced
      string? name = SelectedDeviceName;
      DeviceList.ItemsSource = Devices.ToArray();

      var index = Devices.FindIndex(dev => dev.Name == name);
      if (index == -1) index = 0;
      if (Devices.Count > index) DeviceList.SelectedIndex = index;
    }




    //----------------------------------------------------------------------------------------------
    //                                       events
    //----------------------------------------------------------------------------------------------
    private void DeviceList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
      var sdr = DeviceList.SelectedItem as SoapySdrDeviceInfo;
      SelectedDeviceName = sdr?.Name;
      Grid.SetRows(sdr == null ? [] : PropertyRow.CreateCategories(sdr.Properties));
    }

    // the devices added since the dialog was opened, they are not in the settings yet
    private readonly List<SoapySdrDeviceInfo> AddedDevices = [];

    private async void AddAntSdrBtn_Click(object sender, RoutedEventArgs e)
    {
      string? text = TextInputForm.PromptForText("Add AntSDR E200", "Network address", AntSdr.DefaultAddress);
      if (string.IsNullOrEmpty(text)) return;

      IsEnabled = false;
      Mouse.OverrideCursor = Cursors.Wait;
      try
      {
        var device = await Task.Run(() => AntSdr.CreateDeviceInfo(text));
        if (!IsVisible) return;

        // keep the settings of the radio if it is already in the list
        var oldDevice = Devices.Find(dev => dev.Name == device.Name);
        if (oldDevice != null) oldDevice.Present = true;
        else
        {
          ctx.MainWindow.SuggestSdrSettings(device);
          AddedDevices.Add(device);
          Devices.Add(device);
        }

        SelectedDeviceName = device.Name;
        ShowDevices();
      }
      catch (Exception ex)
      {
        Log.Error(ex, "Could not add an AntSDR");
        Mouse.OverrideCursor = null;
        if (IsVisible) MessageBox.Show(this, ex.Message, "SkyRoof FF", MessageBoxButton.OK, MessageBoxImage.Warning);
      }
      finally
      {
        Mouse.OverrideCursor = null;
        IsEnabled = true;
      }
    }

    private void OkBtn_Click(object sender, RoutedEventArgs e)
    {
      ctx.Settings.Sdr.Devices = Devices;
      ctx.Settings.Sdr.SelectedDeviceName = SelectedDeviceName;
      DialogResult = true;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
      base.OnClosing(e);
      Grid.SaveLabelWidth("SdrDevicesDialog", ctx.Settings.Ui);
    }

    // the device that the menu is for, it does not have to be the selected one
    private SoapySdrDeviceInfo? ClickedDevice;

    private void Device_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
      ClickedDevice = ((ListBoxItem)sender).DataContext as SoapySdrDeviceInfo;
      e.Handled = true;
    }

    private void DeviceList_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
      // the position is negative if the menu is opened with the keyboard
      if (e.CursorLeft < 0) ClickedDevice = DeviceList.SelectedItem as SoapySdrDeviceInfo;

      SelectSdrMNU.IsEnabled = ClickedDevice != null;
      DeleteSdrMNU.IsEnabled = CanDelete(ClickedDevice);
    }

    private void SelectSdrMNU_Click(object sender, RoutedEventArgs e)
    {
      DeviceList.SelectedItem = ClickedDevice;
    }

    private void DeleteSdrMNU_Click(object sender, RoutedEventArgs e)
    {
      DeleteDevice(ClickedDevice);
    }

    private void DeviceList_KeyDown(object sender, KeyEventArgs e)
    {
      if (e.Key == Key.Delete) DeleteDevice(DeviceList.SelectedItem as SoapySdrDeviceInfo);
    }

    // a device that is present would be detected again, unless it was entered by address
    private static bool CanDelete(SoapySdrDeviceInfo? device) => device != null && (!device.Present || device.IsAntSdr);

    private void DeleteDevice(SoapySdrDeviceInfo? device)
    {
      if (!CanDelete(device)) return;

      Devices.Remove(device!);
      AddedDevices.Remove(device!);
      ShowDevices();
    }




    //----------------------------------------------------------------------------------------------
    //                              usb device list changed
    //----------------------------------------------------------------------------------------------
    private const int WM_DEVICECHANGE = 0x219;
    private const int DBT_DEVNODES_CHANGED = 7;
    protected override void OnSourceInitialized(EventArgs e)
    {
      base.OnSourceInitialized(e);
      ((HwndSource)PresentationSource.FromVisual(this)).AddHook(WndProc);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
      if (msg == WM_DEVICECHANGE && wParam == DBT_DEVNODES_CHANGED)
        Dispatcher.BeginInvoke(() => { if (IsVisible) BuildDeviceList(); });

      return IntPtr.Zero;
    }
  }
}
