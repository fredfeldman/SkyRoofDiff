using System.ComponentModel;
using System.Text.RegularExpressions;
using VE3NEA;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Controls;
  using UILibrary.Wpf.Controls;

  internal partial class SettingsDialog : DialogWindow
  {
    private readonly Context ctx;
    private readonly List<string> ChangedFields = new();

    // a copy, so that the changes can be cancelled
    private readonly Settings EditedSettings;

    internal SettingsDialog(Context ctx, string? section = null)
    {
      InitializeComponent();
      this.ctx = ctx;
      EditedSettings = Utils.DeepClone(ctx.Settings);

      grid.SetRows(PropertyRow.CreateRows(EditedSettings));
      grid.RestoreLabelWidth("SettingsDialog", ctx.Settings.Ui);
      if (section != null) grid.ExpandSection(section);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
      base.OnClosing(e);
      grid.SaveLabelWidth("SettingsDialog", ctx.Settings.Ui);
    }

    private void applyBtn_Click(object sender, RoutedEventArgs e)
    {
      ReplaceSettings(Utils.DeepClone(EditedSettings));
      ApplyChangedSettings();
    }

    private void okBtn_Click(object sender, RoutedEventArgs e)
    {
      ReplaceSettings(EditedSettings);
      DialogResult = true;
      ApplyChangedSettings();
    }

    // The settings that are not in this window stay the same objects, not copies: the list of groups, the frequency
    // corrections of the selected satellite and the SDR refer to them
    private void ReplaceSettings(Settings settings)
    {
      settings.Ui = ctx.Settings.Ui;
      settings.Satellites = ctx.Settings.Satellites;
      settings.Sdr = ctx.Settings.Sdr;
      settings.LatestVersion = ctx.Settings.LatestVersion;
      ctx.Settings = settings;
    }




    //--------------------------------------------------------------------------------------------------------------
    //                                        validate changes
    //--------------------------------------------------------------------------------------------------------------
    private void grid_PropertyValueChanged(object? sender, PropertyChangedArgs e)
    {
      bool canChange = true;
      string label = e.Row.Id;

      if (e.IsReset)
      {
        ChangedFields.Add(label);
        return;
      }

      switch (label)
      {
        case "SkyRoof.UserSettings.Call":
          canChange = ValidateByRegex(e, Utils.CallsignRegex, "callsign", System.Windows.Controls.CharacterCasing.Upper);
          break;

        case "SkyRoof.UserSettings.Square":
          canChange = ValidateByRegex(e, Utils.GridSquare6Regex, "grid square", System.Windows.Controls.CharacterCasing.Upper);
          break;

        case "SkyRoof.UserSettings.Altitude":
          ValidateInt(e, 8849);
          break;

        case "SkyRoof.AnnouncerSettings.Voice":
          ctx.Announcer.SayVoiceName(e.Row.Value!.ToString());
          break;

        case "SkyRoof.AnnouncerSettings.Volume":
          ValidateInt(e, 100);
          break;

        case "SkyRoof.AosAnnouncement.Minutes":
          ValidateInt(e, 5);
          break;

        case "SkyRoof.PositionAnnouncement.Degrees":
          ValidateInt(e, 30, 1);
          break;

        case "SkyRoof.OutputStreamSettings.Gain":
          ValidateInt(e, 60, -60);
          break;

        case "SkyRoof.Ft4WaterfallSettings.Bandwidth":
          ValidateInt(e, 5000, 2000);
          break;

        case "SkyRoof.Ft4ConsoleSettings.TxGain":
          ValidateInt(e, 0, -60);
          break;

        case "SkyRoof.Ft4ConsoleSettings.EnableTransmit":
          canChange = ValidateFt4Transmit(e);
          break;

        case "SkyRoof.Ft4ConsoleSettings.TxWatchDog":
          ValidateInt(e, 20, 1);
          break;

        case "SkyRoof.RotatorSettings.StepSize":
          ValidateFloat(e, 30, 0.01f);
          break;
      }

      if (canChange) ChangedFields.Add(label);
    }

    private bool ValidateFt4Transmit(PropertyChangedArgs e)
    {
      var value = (bool)e.Row.Value!;
      var call = EditedSettings.User.Call;

      bool error = value && string.IsNullOrEmpty(call);

      if (error)
      {
        UiMessage.Show(this, "Enter your callsign before enabling FT4 transmission.", "SkyRoof FF", Tone.Warning);
        e.Row.SetValue(e.OldValue);
      }

      return !error;
    }

    private bool ValidateByRegex(PropertyChangedArgs e, Regex regEx, string fieldName, System.Windows.Controls.CharacterCasing casing)
    {
      string newValue = e.Row.Value?.ToString() ?? "";
      string cleanValue = Utils.SetCasing(newValue.Trim(), casing);

      if (!regEx.IsMatch(cleanValue))
      {
        e.Row.SetValue(e.OldValue);
        UiMessage.Show(this, $"Invalid {fieldName}: \"{newValue}\"", "Error", Tone.Warning);
        return false;
      }

      if (cleanValue != newValue) e.Row.SetValue(cleanValue);
      return true;
    }

    private void ValidateInt(PropertyChangedArgs e, int max, int min = 0)
    {
      int cleanValue = Math.Max(min, Math.Min(max, (int)e.Row.Value!));
      e.Row.SetValue(cleanValue);
    }
    private void ValidateFloat(PropertyChangedArgs e, float max, float min = 0)
    {
      float cleanValue = Math.Max(min, Math.Min(max, (float)e.Row.Value!));
      e.Row.SetValue(cleanValue);
    }




    //--------------------------------------------------------------------------------------------------------------
    //                                            apply changes
    //--------------------------------------------------------------------------------------------------------------
    private void ApplyChangedSettings()
    {
      if (ChangedFields.Contains("SkyRoof.UserSettings.Square") ||
          ChangedFields.Contains("SkyRoof.UserSettings.Altitude"))
        ctx.MainWindow.SetLocation();

      if (ChangedFields.Exists(s => s.StartsWith("SkyRoof.OutputStreamSettings.")))
        ctx.MainWindow.ApplyOutputStreamSettings();

      if (ChangedFields.Exists(s => s.StartsWith("SkyRoof.KissServerSettings.")))
        ctx.MainWindow.ApplyKissServerSettings();

      if (ChangedFields.Exists(s => s.StartsWith("SkyRoof.AudioSettings.")))
        ctx.MainWindow.ApplyAudioSettings();

      if (ChangedFields.Exists(s => s.StartsWith("SkyRoof.Announcement.Minutes")) ||
          ChangedFields.Exists(s => s.StartsWith("SkyRoof.Announcement.Enabled")))
        ctx.Announcer.RebuildQueue();

      if (ChangedFields.Exists(s => s.StartsWith("SkyRoof.CatSettings.")) ||
        ChangedFields.Exists(s => s.StartsWith("SkyRoof.CatRadioSettings")) ||
        ChangedFields.Exists(s => s.StartsWith("SkyRoof.IcomNetworkSettings.")))
      {
        ctx.CatControl.ApplySettings();
        ctx.MainWindow.ShowCatStatus();
      }

      if (ChangedFields.Exists(s => s.StartsWith("SkyRoof.RotatorSettings.")))
        ctx.RotatorControl.ApplySettings(true);

      if (ChangedFields.Exists(s => s.StartsWith("SkyRoof.WaterfallSettings.")))
        ctx.WaterfallPanel?.ApplySettings();

      if (ChangedFields.Exists(s => s.StartsWith("SkyRoof.AmsatSettings.")))
        if (ctx.Settings.Amsat.Enabled)
          ctx.AmsatStatusLoader.GetStatusesAsync(true).DoNotAwait();
        else
        {
          ctx.GroupViewPanel?.ShowAmsatStatuses();
          ctx.MainWindow.ShowSatDataStatus();
        }

      if (ChangedFields.Exists(s => s.StartsWith("SkyRoof.QsoEntrySettings.")))
        ctx.QsoEntryPanel?.ApplySettings();

      if (ChangedFields.Exists(s => 
        s.StartsWith("SkyRoof.Ft4ConsoleSettings.") ||
        s.StartsWith("SkyRoof.Ft4ReceiveSettings.") ||
        s.StartsWith("SkyRoof.Ft4TransmitSettings.") ||
        s.StartsWith("SkyRoof.Ft4WaterfallSettings.") ||
        s.StartsWith("SkyRoof.Ft4MessagesSettings.") ||
        s.StartsWith("SkyRoof.UdpSenderSettings.") ||
        s.StartsWith("SkyRoof.Ft4BackgroundColors.") ||
        s.StartsWith("SkyRoof.UserSettings.Call")
        ))
        ctx.Ft4ConsolePanel?.ApplySettings();

      ChangedFields.Clear();
    }
  }
}
