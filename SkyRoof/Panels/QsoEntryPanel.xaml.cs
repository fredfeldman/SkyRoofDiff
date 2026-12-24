using Serilog;
using VE3NEA;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Controls;
  using System.Windows.Controls.Primitives;
  using System.Windows.Input;
  using System.Windows.Threading;

  public partial class QsoEntryPanel : WpfPanel
  {
    private const string States = "AL,AK,AZ,AR,CA,CO,CT,DE,FL,GA,HI,ID,IL,IN,IA,KS,KY,LA,ME,MD," +
      "MA,MI,MN,MS,MO,MT,NE,NV,NH,NJ,NM,NY,NC,ND,OH,OK,OR,PA,RI,SC,SD,TN,TX,UT,VT,VA,WA,WV,WI,WY";
    private readonly Context ctx;
    private bool Changing;

    public Slicer.Mode? LastSetMode = null;

    public bool ShouldClose = false;

    private IEnumerable<QsoField> QsoFields => FieldsPanel.Children.OfType<QsoField>();

    public QsoEntryPanel(Context ctx)
    {
      this.ctx = ctx;
      Log.Information("Creating QsoEntryPanel");
      InitializeComponent();

      ApplySettings();

      ctx.QsoEntryPanel = this;

      BandComboBox.ItemsSource = new string[] { "2m", "70cm", "23cm", "13cm" };
      ModeComboBox.ItemsSource = new string[] { "CW", "SSB", "FM", "MFSK" };
      StateComboBox.ItemsSource = States.Split(',');
      SatComboBox.ItemsSource = new SatelliteNames().Lotw.Values.ToArray();

      ClearFields();
    }

    private void ClearFields()
    {
      foreach (var field in QsoFields) field.IsEdited = false;

      SetUtc();

      Changing = true;

      SetSatellite();
      SetBand();
      SetMode();
      SetReport();

      CallEdit.Text = GridEdit.Text = NameEdit.Text = NotesEdit.Text = string.Empty;
      CallEdit.ClearValue(BackgroundProperty);
      CallEdit.ClearValue(ForegroundProperty);
      CallEdit.ToolTip = null;
      StateComboBox.SetText("");

      Changing = false;
    }

    protected override void OnClosing()
    {
      Log.Information("Closing QsoEntryPanel");
      ctx.QsoEntryPanel = null;
    }

    internal void ApplySettings()
    {
      ShowHideFields();
    }

    private void ShowHideFields()
    {
      var visibleFields = ctx.Settings.QsoEntry.Fields;

      foreach (var field in QsoFields)
        field.Visibility = visibleFields.HasFlag(field.Field) ? Visibility.Visible : Visibility.Collapsed;
    }

    // ready for typing the callsign
    public new void Focus()
    {
      Window.GetWindow(this)?.Activate();

      // later, because the panel may have been opened just now
      Dispatcher.BeginInvoke(DispatcherPriority.Input, () => CallEdit.Focus());
    }

    internal void SetUtc()
    {
      if (UtcField.IsEdited) return;

      Changing = true;
      UtcEdit.Value = DateTime.UtcNow;
      Changing = false;
    }

    internal void SetSatellite()
    {
      SatComboBox.Text = SatComboBox.FindItem(ctx.SatelliteSelector.SelectedSatellite?.LotwName) ?? "";
      SatField.IsEdited = false;
    }

    internal void SetBand()
    {
      BandComboBox.SetText(ctx.FrequencyControl.GetBandName(true));
      BandField.IsEdited = false;
    }

    internal void SetMode()
    {
      Slicer.Mode? mode = ctx.FrequencyControl.RadioLink.HasUplink ? ctx.FrequencyControl.RadioLink.UplinkMode : null;
      if (mode == LastSetMode) return;
      LastSetMode = mode;

      string newMode;

      if (mode == Slicer.Mode.USB || mode == Slicer.Mode.LSB)
        newMode = "SSB";
      else if (mode == Slicer.Mode.CW)
        newMode = "CW";
      else if (mode == Slicer.Mode.FM || mode == Slicer.Mode.FM_D)
        newMode = "FM";
      else if (mode == Slicer.Mode.USB_D || mode == Slicer.Mode.LSB_D)
        newMode = "MFSK";
      else
        newMode = string.Empty;

      ModeComboBox.SetText(newMode);

      ModeField.IsEdited = false;
      SetReport();
    }

    private void SetReport()
    {
      string defaultReport;

      if (ModeComboBox.Text == "CW") defaultReport = "599";
      else if (ModeComboBox.Text == "SSB") defaultReport = "59";
      else if (ModeComboBox.Text == "FM") defaultReport = "59";
      else defaultReport = string.Empty;

      SentEdit.Text = RecvEdit.Text = defaultReport;
      SentField.IsEdited = RecvField.IsEdited = false;
    }

    private void ClearBtn_Click(object sender, RoutedEventArgs e)
    {
      ClearFields();
    }

    private void Field_Changed(object? sender, EventArgs e)
    {
      if (sender == ModeComboBox) SetReport(); // report is mode-specific
      if (Changing) return;

      // the ring around the field indicates that the value was entered manually

      string text = sender is EditableComboBox comboBox ? comboBox.Text : ((TextBox)sender!).Text;
      ((QsoField)((FrameworkElement)sender).Parent).IsEdited = text != "";

      var qso = FieldsToQsoInfo(true);

      // call changed, look up grid and state
      if (sender == CallEdit)
      {
        qso = ctx.LoggerInterface.Augment(qso);
        AugmentedInfoToFields(qso);
      }

      // any field changed, update status
      qso = ctx.LoggerInterface.GetStatus(qso);
      QsoInfoToStatus(qso);
    }

    private void UtcEdit_TextChanged(object sender, TextChangedEventArgs e)
    {
      Field_Changed(sender, e);
    }

    private void UtcEdit_PreviewKeyDown(object sender, KeyEventArgs e)
    {
      // these only move the focus
      if (e.Key is Key.Tab or Key.LeftShift or Key.RightShift) return;

      // saves the QSO
      if (e.Key == Key.Enter) return;

      UtcField.IsEdited = true;
    }

    // the editor handles the clicks on itself, so this is a click on the label
    private void UtcField_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
      UtcField.IsEdited = !UtcField.IsEdited;
    }


    // not IsDefault of the button, it would react to Enter in the whole window. An open list and the buttons
    // handle the key themselves
    private void FieldsPanel_KeyDown(object sender, KeyEventArgs e)
    {
      if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None) return;

      e.Handled = true;
      if (!e.IsRepeat) SaveQso();
    }

    // typing replaces the old value after moving to a field with the keyboard, as in all Windows programs
    private void FieldsPanel_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
      // the focus comes back from another window, a menu or a list, or a mouse click puts the caret
      if (e.OldFocus is null or MenuBase or MenuItem or ComboBoxItem) return;
      if (Mouse.LeftButton == MouseButtonState.Pressed || Mouse.RightButton == MouseButtonState.Pressed) return;

      if (e.OriginalSource is TextBox textBox) textBox.SelectAll();
    }

    private void LogBtn_Click(object sender, RoutedEventArgs e)
    {
      SaveQso();
    }

    private void SaveQso()
    {
      var qso = FieldsToQsoInfo();

      if (!UtcEdit.IsValid) { ErrBox("Invalid UTC, enter it as MM/dd HH:mm"); return; }
      if (!Utils.CallsignRegex.IsMatch(qso.Call)) { ErrBox("Invalid callsign"); return; }
      if (qso.Band == string.Empty) { ErrBox("Invalid band"); return; }
      if (qso.Mode == string.Empty) { ErrBox("Invalid mode"); return; }

      if (!Utils.GridSquare4Regex.IsMatch(qso.Grid) && !Ask("Invalid or empty grid square")) return;
      if (qso.Sat == string.Empty && !Ask("Satellite not specified")) return;
      if (qso.Sent == string.Empty && !Ask("Sent report not specified")) return;
      if (qso.Recv == string.Empty && !Ask("Received report not specified")) return;

      if (qso.TxFreq == 0) qso.TxFreq = FrequencyOfBand(qso.Band);

      ctx.Ft4ConsolePanel?.WsjtxUdpSender?.SendLogQsoMessage(qso);

      ctx.LoggerInterface.SaveQso(qso);
      ClearFields();

      if (ShouldClose && ctx.MainWindow.IsFloating(this)) Close();
      else CallEdit.Focus();
    }

    private ulong FrequencyOfBand(string band)
    {
      switch (band)
      {
        case "2m": return 145_800_000;
        case "70cm": return 435_000_000;
        default: return 1_240_000_000;
      }
    }

    private QsoInfo FieldsToQsoInfo(bool onlyEdited = false)
    {
      QsoInfo info = new();
      info.StationCallsign = ctx.Settings.User.Call;
      info.MyGridSquare = ctx.Settings.User.Square;

      if (onlyEdited)
      {
        if (UtcField.IsEdited) info.Utc = UtcEdit.Value;
        if (BandField.IsEdited) info.Band = BandComboBox.Text.ToUpper();
        if (ModeField.IsEdited) info.Mode = ModeComboBox.Text.ToUpper();
        if (SatField.IsEdited) info.Sat = SatComboBox.Text.Trim();
        if (CallField.IsEdited) info.Call = CallEdit.Text.ToUpper();
        if (GridField.IsEdited) info.Grid = GridEdit.Text.ToUpper();
        if (StateField.IsEdited) info.State = StateComboBox.Text.ToUpper();
        if (SentField.IsEdited) info.Sent = SentEdit.Text;
        if (RecvField.IsEdited) info.Recv = RecvEdit.Text;
        if (NameField.IsEdited) info.Name = NameEdit.Text;
        if (NotesField.IsEdited) info.Notes = NotesEdit.Text;
      }
      else
      {
        info.Utc = UtcEdit.Value;
        info.Band = BandComboBox.Text.ToLower();
        info.Mode = ModeComboBox.Text.ToUpper();
        info.Sat = SatComboBox.Text.Trim();
        info.Call = CallEdit.Text.ToUpper();
        info.Grid = GridEdit.Text.ToUpper();
        info.State = StateComboBox.Text.ToUpper();
        info.Sent = SentEdit.Text;
        info.Recv = RecvEdit.Text;
        info.Name = NameEdit.Text;
        info.Notes = NotesEdit.Text;
      }

      return info;
    }

    public void AugmentedInfoToFields(QsoInfo qso)
    {
      Changing = true;

      if (!GridField.IsEdited) GridEdit.Text = qso.Grid;
      if (!NameField.IsEdited) NameEdit.Text = qso.Name;

      if (!StateField.IsEdited)
      {
        if (qso.State == "") StateComboBox.Text = "";
        else if (StateComboBox.FindItem(qso.State) is string state) StateComboBox.Text = state;
      }

      Changing = false;
    }

    public void QsoInfoToStatus(QsoInfo qso)
    {
      // the logger returns white on black when it has nothing to say about the call, i.e. when the
      // field is empty. That is "unstyled", not a status color, so let the theme paint it instead
      bool unstyled = string.Equals(qso.BackColor, "#FFFFFF", StringComparison.OrdinalIgnoreCase);

      if (unstyled)
      {
        CallEdit.ClearValue(BackgroundProperty);
        CallEdit.ClearValue(ForegroundProperty);
      }
      else
      {
        CallEdit.Background = WpfBrushes.Create(System.Drawing.ColorTranslator.FromHtml(qso.BackColor));
        CallEdit.Foreground = WpfBrushes.Create(System.Drawing.ColorTranslator.FromHtml(qso.ForeColor));
      }

      CallEdit.ToolTip = string.IsNullOrEmpty(qso.StatusString) ? null : qso.StatusString;
    }

    private void ErrBox(string message)
    {
      MessageBox.Show(message, "Invalid Data", MessageBoxButton.OK, MessageBoxImage.Error);
    }

    private bool Ask(string question)
    {
      return MessageBox.Show(question + ". Save anyway?", "Invalid Data",
        MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    }

    internal void SetQsoInfo(QsoInfo qso)
    {
      Changing = true;

      UtcEdit.Value = qso.Utc;
      UtcField.IsEdited = true; // i.e. modified

      BandComboBox.SetText(qso.Band);
      ModeComboBox.SetText(qso.Mode);
      SatComboBox.SetText(qso.Sat);
      CallEdit.Text = qso.Call;
      GridEdit.Text = qso.Grid;
      StateComboBox.SetText(qso.State);
      SentEdit.Text = qso.Sent;
      RecvEdit.Text = qso.Recv;
      NameEdit.Text = qso.Name;
      NotesEdit.Text = qso.Notes;

      Changing = false;

      qso = ctx.LoggerInterface.Augment(qso);
      AugmentedInfoToFields(qso);
    }
  }
}
