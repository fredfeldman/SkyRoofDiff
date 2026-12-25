using System.ComponentModel;
using System.Diagnostics;
using System.Runtime;
using System.Windows.Threading;
using CSCore.CoreAudioAPI;
using MathNet.Numerics;
using Serilog;
using SGPdotNET.Observation;
using VE3NEA;
using VE3NEA.Clock;
using UILibrary.Wpf.Controls;
using UILibrary.Wpf.Docking;
using WpfMenuItem = System.Windows.Controls.MenuItem;
using Visibility = System.Windows.Visibility;

namespace SkyRoof
{
  public partial class MainWindow : UiWindow
  {
    internal Context ctx = new();
    private readonly DispatcherTimer timer = new(DispatcherPriority.Normal);

    // shortcuts to the widgets on the toolbar
    private SatelliteSelectorWidget SatelliteSelecionWidget => Toolbar.SatelliteSelecionWidget;
    private FrequencyWidget FrequencyWidget => Toolbar.FrequencyWidget;
    private RotatorWidget RotatorWidget => Toolbar.RotatorWidget;
    private GainWidget GainWidget => Toolbar.GainWidget;
    private SatellitePhotoWidget SatellitePhotoWidget => Toolbar.SatellitePhotoWidget;
    private ClockWidget Clock => Toolbar.Clock;

    public MainWindow()
    {
      // the CAT and rotator engines send their events to the context of the thread that creates them, but WPF
      // sets the context only when the window is already running
      SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher));

      InitializeComponent();
      CreatePanes();

      Title = Utils.GetVersionString();
      ctx.MainWindow = this;

      GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;

      var bounds = ScreenInfo.Primary.Bounds;
      Log.Information($"Screen resolution: {bounds.Width}x{bounds.Height}");

      ctx.SatelliteSelector = SatelliteSelecionWidget;
      ctx.RotatorControl = RotatorWidget;
      ctx.SatellitePhotoWidget = SatellitePhotoWidget;
      SatelliteSelecionWidget.ctx = ctx;
      SatelliteSelecionWidget.SelectedGroupChanged += SatelliteSelector_SelectedGroupChanged;
      SatelliteSelecionWidget.SelectedSatelliteChanged += SatelliteSelector_SelectedSatelliteChanged;
      SatelliteSelecionWidget.SelectedTransmitterChanged += SatelliteSelector_SelectedTransmitterChanged;
      SatelliteSelecionWidget.SelectedPassChanged += SatelliteSelector_SelectedPassChanged;
      ctx.FrequencyControl.ctx = ctx;
      FrequencyWidget.SetContext(ctx);
      GainWidget.ctx = ctx;
      Clock.ctx = ctx;
      ctx.Announcer.ctx = ctx;
      ctx.AutoSelector.ctx = ctx;
      ctx.AutoSelector.Initialize();
      ctx.CatControl.ctx = ctx;
      ctx.RotatorControl.ctx = ctx;
      SatellitePhotoWidget.ctx = ctx;
      ctx.AmsatStatusLoader.ctx = ctx;
      ctx.UdpStreamSender.ctx = ctx;

      var settingsLoadResult = ctx.Settings.LoadFromFile();

      ShowThemeMenuChecks();

      ReportSettingsLoadResult(settingsLoadResult);

      EnsureUserDetails();

      ctx.GroupPasses = new(ctx);
      ctx.HamPasses = new(ctx);
      ctx.SdrPasses = new(ctx);
      ctx.LoggerInterface = new(ctx);
      ctx.ReceptionMonitor = new(ctx);
      ctx.ReceptionMonitor.Log.Load();

      timer.Interval = TimeSpan.FromMilliseconds(1000 / TICKS_PER_SECOND);
      timer.Tick += timer_Tick;

      ctx.SpeakerSoundcard.StateChanged += Soundcard_StateChanged;
      ctx.AudioVacSoundcard.StateChanged += Soundcard_StateChanged;
      ctx.IqVacSoundcard.StateChanged += Soundcard_StateChanged;

      ApplyAudioSettings();
      ApplyOutputStreamSettings();
      ApplyKissServerSettings();
      ctx.CatControl.ApplySettings();
      ctx.RotatorControl.ApplySettings();

      RestoreWindowPosition();
      Loaded += MainWindow_Loaded;
    }

    // the window is already on the screen while the panels are being created, and WaitBox processes messages
    private bool Loading;

    private void MainWindow_Loaded(object sender, EventArgs e)
    {
      Loading = true;
      try { LoadPanelsAndData(); } finally { Loading = false; }
    }

    private void LoadPanelsAndData()
    {
      ReadOrDownloadSatelliteData();

      // apply settings
      RestoreDockingLayout();
      Clock.UtcMode = ctx.Settings.Ui.ClockUtcMode;

      // the layout is back, so the Auto Selection panel exists again if it was open at the last shutdown
      ctx.AutoSelector.RestoreEnabledIfRequested();

      StartSdrIfEnabled();

      VersionChecker = new VersionChecker(ctx.Settings.LatestVersion);
      VersionChecker.UpdateAvailable += UpdateAvailable_handler;
      VersionChecker.CheckVersionAsync().DoNotAwait();

      ctx.AmsatStatusLoader.GetStatusesAsync().DoNotAwait();

      timer.Start();
    }

    private void UpdateAvailable_handler(object? sender, EventArgs e)
    {
      if (InvokeIfRequired(() => UpdateAvailable_handler(sender, e))) return;

      UpdateLabelText.Text = $"Download {ctx.Settings.LatestVersion.Name}";
      UpdateLabel.Visibility = Visibility.Visible;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
      if (Loading) e.Cancel = true;
      base.OnClosing(e);
      if (e.Cancel) return;

      timer.Stop();
      if (ctx.Slicer != null) ctx.Slicer.Enabled = false;

      // stop auto-selection and flush any recording segment in progress (plan §1.8), keeping the
      // WasEnabled flag that the save below persists for the restore option
      ctx.AutoSelector.Shutdown();

      // save settings
      StoreDockingLayout();
      ctx.ClosePanels();
      ctx.ReceptionMonitor.Log.Save();

      StoreWindowPosition();
      ctx.Settings.Ui.ClockUtcMode = Clock.UtcMode;

      ctx.Settings.SaveToFile();

      ctx.CatControl.CloseNetwork();

      // dispose sdr and dsp
      ctx.Sdr?.Dispose();
      ctx.Slicer?.Dispose();
      ctx.SpeakerSoundcard.Dispose();
      ctx.RadioAudio.Dispose();
      ctx.AudioVacSoundcard?.Dispose();
      ctx.IqVacSoundcard?.Dispose();
      ctx.KissServer.Dispose();
      Fft<Complex32>.SaveWisdom();
    }

    // Settings.LoadFromFile recovers from a damaged settings file on its own. Name that file, so that the
    // settings coming back as they were at the previous shutdown, or as the defaults, does not look like
    // SkyRoof forgetting them for no reason.
    private void ReportSettingsLoadResult(SettingsLoadResult result)
    {
      if (result == SettingsLoadResult.Loaded) return;

      string text = $"The settings file\r\n\r\n{Settings.GetFileName()}\r\n\r\nis damaged and could not be read.\r\n\r\n";

      if (ctx.Settings.DamagedFileName != null)
        text += $"The damaged file was kept as {Path.GetFileName(ctx.Settings.DamagedFileName)}.\r\n\r\n";

      text += result == SettingsLoadResult.RestoredFromBackup
        ? "SkyRoof FF restored the settings saved at the previous shutdown. Settings changed after that are lost."
        : "No usable backup was found, SkyRoof FF reverted to the default settings.";

      MessageBox.Show(text, "SkyRoof FF Settings", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void EnsureUserDetails()
    {
      if (UserDetailsDialog.UserDetailsAvailable(ctx)) return;

      if (new UserDetailsDialog(ctx).ShowDialog())
        ctx.Settings.SaveToFile();
      else
        Environment.Exit(1); // unable to proceed without user details, terminate app
    }




    //----------------------------------------------------------------------------------------------
    //                                        sdr
    //----------------------------------------------------------------------------------------------
    internal SpectrumAnalyzer<Complex32>? WidebandSpectrumAnalyzer;
    private readonly object WidebandAnalyzerLock = new();

    public void CreateSpectrumAnalyzer()
    {
      Fft<Complex32>.LoadWisdom(Path.Combine(Utils.GetUserDataFolder(), "wsjtx_wisdom.dat"));

      // Show a wait box while the analyzer (and its FFTW plan) is built.
      WaitBox.Run(() =>
        WidebandSpectrumAnalyzer = new(ctx.WaterfallPanel!.WaterfallControl.SpectraWidth, 6_000_000));
      WidebandSpectrumAnalyzer!.SpectrumAvailable += Spect_SpectrumAvailable;
    }

    public void DestroySpectrumAnalyzer()
    {
      var analyzer = WidebandSpectrumAnalyzer!;

      // Sdr_DataAvailable may be using the analyzer in another thread. An exception there would stop the SDR
      lock (WidebandAnalyzerLock) WidebandSpectrumAnalyzer = null;

      analyzer.SpectrumAvailable -= Spect_SpectrumAvailable;
      analyzer.Dispose();
    }

    private void Spect_SpectrumAvailable(object? sender, DataEventArgs<float> e)
    {
      ctx.WaterfallPanel?.WaterfallControl?.AppendSpectrum(e.Data);
    }

    private void StartSdrIfEnabled()
    {
      var sdrProperties = ctx.Settings.Sdr.Devices.FirstOrDefault(d => d.Name == ctx.Settings.Sdr.SelectedDeviceName);
      ctx.Sdr = sdrProperties == null ? null : new(sdrProperties);

      if (ctx.Sdr != null)
      {
        ctx.Sdr.StateChanged += Sdr_StateChanged;
        ctx.Sdr.DataAvailable += Sdr_DataAvailable;

        GainWidget.ApplyRfGain();
        ConfigureSlicer();

        if (ctx.Settings.Sdr.Enabled) ctx.Sdr.Enabled = true;

        // the scale is centered on the SDR frequency only if the SDR is enabled, otherwise on the downlink
        ConfigureWaterfall();
      }

      UpdateSdrLabel();
    }

    private void StopSdr()
    {
      ctx.Sdr?.Dispose();
      ctx.Sdr = null;
      UpdateSdrLabel();
    }

    private void Sdr_StateChanged(object? sender, EventArgs e)
    {
      BeginInvoke(UpdateSdrLabel);
    }

    private void ToggleSdrEnabled()
    {
      StopSdr();
      ctx.Settings.Sdr.Enabled = !ctx.Settings.Sdr.Enabled;
      StartSdrIfEnabled();
    }

    private void Sdr_DataAvailable(object? sender, DataEventArgs<Complex32> e)
    {
      lock (WidebandAnalyzerLock) WidebandSpectrumAnalyzer?.StartProcessing(e);
      ctx.Slicer?.StartProcessing(e);
    }

    internal void ConfigureWaterfall()
    {
      if (ctx.WaterfallPanel == null || ctx.Sdr?.Info == null || WidebandSpectrumAnalyzer == null)
        return;

      SetWaterfallSpeed();
      ctx.WaterfallPanel?.SetPassband();
    }

    private void ConfigureSlicer()
    {
      if (ctx.Slicer != null) ctx.Slicer?.Dispose();

      var rate = ctx.Sdr!.Info.SampleRate;
      var mode = ctx.FrequencyControl.RadioLink.DownlinkMode;
      ctx.Slicer = new Slicer(rate, 0, mode);
      ctx.Slicer.AudioDataAvailable += Slicer_AudioDataAvailable;
      ctx.Slicer.IqDataAvailable += Slicer_IqDataAvailable;
      ctx.Slicer.Squelch.Enabled = ctx.Settings.Audio.Squelch;
    }

    private void Slicer_IqDataAvailable(object? sender, DataEventArgs<Complex32> e)
    {
      if (ctx.RecorderPanel?.isPlayingBack == true) return;

      // before the gain is applied, it may be zero
      if (sender is Slicer slicer) ctx.ReceptionMonitor.ProcessSamples(e, slicer.Bandwidth);

      ApplyIqOutputStreamGainAndRoute(e.Data, e.Count);
      ctx.RecorderPanel?.AddIqSamples(e);
      ctx.AutoSelector.AddIqSamples(e);
      ctx.TelemetryPanel?.ProcessSamples(e);
    }

    private void Slicer_AudioDataAvailable(object? sender, DataEventArgs<float> e)
    {
      ctx.Ft4ConsolePanel?.AddSamplesFromSdr(e);

      if (ctx.RecorderPanel?.isPlayingBack == true) return;

      ctx.SpeakerSoundcard.AddSamples(e.Data, 0, e.Count);

      ApplyAudioOutputStreamGainAndRoute(e.Data, e.Count);
      ctx.RecorderPanel?.AddAudioSamples(e);
      ctx.AutoSelector.AddAudioSamples(e);
    }

    private void ApplyAudioOutputStreamGainAndRoute(float[] data, int count)
    {
      float gain = Dsp.FromDb2(ctx.Settings.OutputStream.Gain);
      for (int i = 0; i < count; i++) data[i] *= gain;

      if (ctx.Settings.OutputStream.Type == DataStreamType.AudioToVac)
        ctx.AudioVacSoundcard.AddSamples(data, 0, count);
      else if (ctx.Settings.OutputStream.Type == DataStreamType.AudioToUdp)
        ctx.UdpStreamSender.Send(data, count);
    }

    private void ApplyIqOutputStreamGainAndRoute(Complex32[] data, int count)
    {
      float gain = Dsp.FromDb2(ctx.Settings.OutputStream.Gain);
      for (int i = 0; i < count; i++) data[i] *= gain;

      if (ctx.Settings.OutputStream.Type == DataStreamType.IqToVac)
        ctx.IqVacSoundcard.AddSamples(data, 0, count);
      else if (ctx.Settings.OutputStream.Type == DataStreamType.IqToUdp)
        ctx.UdpStreamSender.Send(data, count);
    }

    internal void RoutePlaybackAudio(float[] data, int offset, int count)
    {
      if (count <= 0) return;

      ctx.SpeakerSoundcard.AddSamples(data, offset, count);

      float[] streamData = new float[count];
      Array.Copy(data, offset, streamData, 0, count);
      ApplyAudioOutputStreamGainAndRoute(streamData, count);
    }

    internal void RoutePlaybackIq(Complex32[] data, int offset, int count)
    {
      if (count <= 0) return;

      Complex32[] streamData = new Complex32[count];
      Array.Copy(data, offset, streamData, 0, count);
      ApplyIqOutputStreamGainAndRoute(streamData, count);
    }

    private void UpdateSdrLabel()
    {
      if (InvokeIfRequired(UpdateSdrLabel)) return;

      Color color;
      string tooltip;

      if (ctx.Sdr == null || !ctx.Sdr.Enabled)
      {
        color = Theme.LampOff;
        if (string.IsNullOrEmpty(ctx.Settings.Sdr.SelectedDeviceName))
          tooltip = "Not configured. Click to configure";
        else
          tooltip = $"{ctx.Settings.Sdr.SelectedDeviceName}   Disabled\nClick to enable";
      }
      else if (ctx.Sdr.IsRunning())
      {
        color = Color.Lime;
        tooltip = $"{ctx.Sdr.Info.Name}   Running\nClick to disable";
      }
      else
      {
        color = Color.Red;
        tooltip = $"{ctx.Settings.Sdr.SelectedDeviceName}   {ctx.Sdr.LastError ?? "FAILED"}\nClick to disable";
      }

      SdrLamp.LampColor = color;
      SdrLamp.ToolTip = tooltip;
    }

    private void EditSdrDevices()
    {
      StopSdr();

      if (new SdrDevicesDialog(ctx).ShowDialog())
        ctx.WaterfallPanel?.Redraw();

      StartSdrIfEnabled();
    }


    internal void SetWaterfallSpeed()
    {
      // setting the step discards the row that is being computed. This function is called on every move of a slider,
      // the waterfall would stop if the step was set each time
      if (ctx.Sdr != null && WidebandSpectrumAnalyzer != null)
      {
        double step = ctx.Sdr.Info.SampleRate / ctx.Settings.Waterfall.Speed;
        if (WidebandSpectrumAnalyzer.Spectrum!.Step != step) WidebandSpectrumAnalyzer.Spectrum.Step = step;
      }

      if (ctx.WaterfallPanel?.WaterfallControl != null)
      {
        bool change = ctx.Settings.Waterfall.Speed != ctx.WaterfallPanel.WaterfallControl.ScrollSpeed;
        ctx.WaterfallPanel.WaterfallControl.ScrollSpeed = ctx.Settings.Waterfall.Speed;
        if (change) ctx.WaterfallPanel.ClearWaterfall();
      }
    }

    internal void SuggestSdrSettings(SoapySdrDeviceInfo info)
    {
      info.Frequency = 436_500_000;
      info.Gain = info.GainRange.maximum;


      if (info.Name.ToLower().Contains("airspy"))
      {
        info.SampleRate = 6_000_000;
        info.MaxBandwidth = SdrConst.MAX_BANDWIDTH;
      }
      else if (info.Name.ToLower().Contains("rtl"))
      {
        info.SampleRate = 2_500_000;
        info.MaxBandwidth = 1_900_000;
      }
      else if (info.Name.ToLower().Contains("sdrplay"))
      {
        //info.SampleRate = 8_000_000;
        //info.HardwareBandwidth = 5_000_000;
        //info.MaxBandwidth = SdrConst.MAX_BANDWIDTH;

        info.SampleRate = 4_000_000;
        info.HardwareBandwidth = 5_000_000;
        info.MaxBandwidth = SdrConst.MAX_BANDWIDTH;
      }
      else
      {
        info.SampleRate = 4_000_000;
        info.MaxBandwidth = SdrConst.MAX_BANDWIDTH;
      }

      info.ValidateRateAndBandwidth();
    }





    //----------------------------------------------------------------------------------------------
    //                                     soundcards
    //----------------------------------------------------------------------------------------------
    internal void ApplyAudioSettings()
    {
      ctx.SpeakerSoundcard.SetDeviceId(ctx.Settings.Audio.SpeakerSoundcard);
      ctx.RadioAudio.SetDeviceId(ctx.Settings.Audio.SpeakerSoundcard);
      GainWidget.ApplyAfGain();
      ctx.SpeakerSoundcard.Enabled = ctx.Settings.Audio.SpeakerEnabled;
      EnableRadioAudio();
      if (ctx.Slicer != null) ctx.Slicer.Squelch.Enabled = ctx.Settings.Audio.Squelch;
    }

    // the audio from the IC-9700 connected via the network
    internal void EnableRadioAudio()
    {
      ctx.RadioAudio.Enabled = ctx.Settings.Audio.SpeakerEnabled && ctx.CatControl.HasRadioAudio;
    }

    internal void ApplyKissServerSettings()
    {
      var sett = ctx.Settings.Telemetry.KissServer;

      ctx.KissServer.Stop(); 
      if (sett.Enabled) ctx.KissServer.Start(sett.Port);      
    }

    internal void ApplyOutputStreamSettings()
    {
      var sett = ctx.Settings.OutputStream;

      ctx.AudioVacSoundcard.SetDeviceId(sett.Vac);
      ctx.IqVacSoundcard.SetDeviceId(sett.Vac);
      EnableDisableVac();
    }

    private void EnableDisableVac()
    {
      var sett = ctx.Settings.OutputStream;

      ctx.AudioVacSoundcard.Enabled = false;
      ctx.IqVacSoundcard.Enabled = sett.Enabled && sett.Type == DataStreamType.IqToVac;
      ctx.AudioVacSoundcard.Enabled = sett.Enabled && sett.Type == DataStreamType.AudioToVac;

      ctx.AudioVacSoundcard.Volume = 1;
      ctx.IqVacSoundcard.Volume = 1;
    }

    private void Soundcard_StateChanged(object? sender, EventArgs e)
    {
      ShowSoundcardLabels();
    }

    public void ShowSoundcardLabels()
    {
      if (InvokeIfRequired(ShowSoundcardLabels)) return;

      if (!ctx.SpeakerSoundcard.Enabled)
        SoundcardLamp.LampColor = Theme.LampOff;
      else if (!ctx.SpeakerSoundcard.IsRunning)
        SoundcardLamp.LampColor = Color.Red;
      else
        SoundcardLamp.LampColor = Color.Lime;

      if (!ctx.Settings.OutputStream.Enabled)
        VacLamp.LampColor = Theme.LampOff;
      else if (ctx.Settings.OutputStream.Type == DataStreamType.AudioToVac && !ctx.AudioVacSoundcard.IsRunning)
        VacLamp.LampColor = Color.Red;
      else if (ctx.Settings.OutputStream.Type == DataStreamType.IqToVac && !ctx.IqVacSoundcard.IsRunning)
        VacLamp.LampColor = Color.Red;
      else
        VacLamp.LampColor = Color.Lime;

      SoundcardLamp.ToolTip = ctx.SpeakerSoundcard.GetDisplayName();
      VacLamp.ToolTip = OutputStreamTooltip();
    }

    private string OutputStreamTooltip()
    {
      switch (ctx.Settings.OutputStream.Type)
      {
        case DataStreamType.IqToVac:
          return $"I/Q to {ctx.IqVacSoundcard.GetDisplayName()}";
        case DataStreamType.AudioToVac:
          return $"Audio to {ctx.AudioVacSoundcard.GetDisplayName()}";
        case DataStreamType.IqToUdp:
          return $"I/Q to UDP port {ctx.Settings.OutputStream.UdpPort}";
        case DataStreamType.AudioToUdp:
          return $"Audio to UDP port {ctx.Settings.OutputStream.UdpPort}";
        default:
          return "No output stream";
      }
    }




    //----------------------------------------------------------------------------------------------
    //                                      sat data
    //----------------------------------------------------------------------------------------------
    const int LIST_DOWNLOAD_DAYS = 7;
    const int TLE_DOWNLOAD_DAYS = 1;

    bool DownloadOk = true;

    private void ReadOrDownloadSatelliteData()
    {
      LoadSatelliteData();
      CheckDownloadSatelliteList();
      if (!ctx.SatnogsDb.Loaded) Environment.Exit(1);

      CheckDownloadTle();
    }

    private void LoadSatelliteData()
    {
      ctx.SatnogsDb = new();
      ctx.SatnogsDb.ListUpdated += SatnogsDb_ListUpdated;
      ctx.SatnogsDb.TleUpdated += SatnogsDb_TleUpdated;

      ctx.SatnogsDb.LoadFromFile();
      if (ctx.SatnogsDb.Loaded)
        SatnogsDb_ListUpdated(null, EventArgs.Empty);
    }

    private void CheckDownloadSatelliteList()
    {
      var nextDownloadTime = ctx.Settings.Satellites.LastDownloadTime.AddDays(LIST_DOWNLOAD_DAYS);

      if (!ctx.SatnogsDb.Loaded || DateTime.UtcNow > nextDownloadTime)
        DownloadSatList();
    }

    private void DownloadSatList()
    {
      DownloadOk = DownloadDialog.Download(ctx);
      ShowSatDataStatus();
    }

    public void CheckDownloadTle()
    {
      if (DateTime.UtcNow < ctx.Settings.Satellites.LastTleTime.AddDays(TLE_DOWNLOAD_DAYS)) return;
      DownloadTle().DoNotAwait();
    }

    private async Task<bool> DownloadTle()
    {
      try
      {
        SatDataLamp.LampColor = Theme.LampOff;
        SatDataLamp.ToolTip = "Downloading TLE...";


        await ctx.SatnogsDb.DownloadTle();
        DownloadOk = true;
        Log.Information("TLE downloaded");
        return true;
      }
      catch (Exception ex)
      {
        DownloadOk = false;
        Log.Error(ex, "TLE download failed");
        ShowSatDataStatus();
        return false;
      }
    }





    //----------------------------------------------------------------------------------------------
    //                                      menu
    //----------------------------------------------------------------------------------------------
    private void ExitMNU_Click(object sender, EventArgs e)
    {
      Close();
    }

    private void DownloadSatDataMNU_Click(object sender, EventArgs e)
    {
      DownloadSatList();
    }

    private async void DownloadTleMNU_Click(object sender, EventArgs e)
    {
      bool ok = await DownloadTle();
      if (!ok)
        MessageBox.Show("Failed to download TLE data",
          "Error", MessageBoxButton.OK, MessageBoxImage.Error);
    }

    private void LoadTleMNU_Click(object sender, EventArgs e)
    {
      var dlg = new Microsoft.Win32.OpenFileDialog();
      dlg.Filter = "JSON Files (*.json)|*.json|Text Files (*.txt)|*.txt|All Files (*.*)|*.*";
      if (dlg.ShowDialog() != true) return;

      ctx.SatnogsDb.LoadTleFromFile(dlg.FileName);
    }

    private void DataFolderMNU_Click(object sender, EventArgs e)
    {
      Process.Start("explorer.exe", Utils.GetUserDataFolder());
    }

    private void EditGroupsMNU_Click(object sender, EventArgs e)
    {
      if (!new SatelliteGroupsForm(ctx).ShowDialog()) return;
      ctx.Settings.Satellites.DeleteInvalidData(ctx.SatnogsDb);
      SatelliteSelecionWidget.LoadSatelliteGroups();
    }

    private void SettingsMNU_Click(object sender, EventArgs e)
    {
      new SettingsDialog(ctx).ShowDialog();
      ctx.ReceptionLogPanel?.ApplySettings();
    }

    private void WebsiteMNU_Click(object sender, EventArgs e)
    {
      Process.Start(new ProcessStartInfo(Utils.HelpUrl) { UseShellExecute = true });
    }

    private void ReportProblemMNU_Click(object sender, EventArgs e)
    {
      Process.Start(new ProcessStartInfo(Utils.IssuesUrl) { UseShellExecute = true });
    }

    private void AboutMNU_Click(object sender, EventArgs e)
    {
      new AboutBox().ShowDialog();
    }

    private void SdrDevicesMNU_Click(object sender, EventArgs e)
    {
      EditSdrDevices();
    }

    private async void DownloadAmsatMNU_Click(object sender, EventArgs e)
    {
      ctx.Settings.Amsat.Enabled = true;
      bool ok = await ctx.AmsatStatusLoader.GetStatusesAsync(true);
      if (!ok)
        MessageBox.Show($"Failed to download AMSAT statuses:\n\n{ctx.AmsatStatusLoader.LastError}",
          "Error", MessageBoxButton.OK, MessageBoxImage.Error);
    }

    private void ResetWindowLayoutMNU_Click(object sender, EventArgs e)
    {
      ResetDockingLayout();
    }

    private void UpdateLabel_Click(object sender, EventArgs e)
    {
      Process.Start(new ProcessStartInfo(ctx.Settings.LatestVersion.Url!) { UseShellExecute = true });
    }

    private void RotatorTrackMNU_CheckedChanged(object sender, EventArgs e)
    {
      RotatorWidget.ToggleTracking();
    }




    //----------------------------------------------------------------------------------------------
    //                                       theme
    //----------------------------------------------------------------------------------------------
    private void ShowThemeMenuChecks()
    {
      var mode = ctx.Settings.Ui.Theme;
      ThemeSystemMNU.IsChecked = mode == SkyRoof.ThemeMode.System;
      ThemeLightMNU.IsChecked = mode == SkyRoof.ThemeMode.Light;
      ThemeDarkMNU.IsChecked = mode == SkyRoof.ThemeMode.Dark;
    }

    private void ThemeSystemMNU_Click(object sender, EventArgs e)
    {
      SelectTheme(SkyRoof.ThemeMode.System);
    }

    private void ThemeLightMNU_Click(object sender, EventArgs e)
    {
      SelectTheme(SkyRoof.ThemeMode.Light);
    }

    private void ThemeDarkMNU_Click(object sender, EventArgs e)
    {
      SelectTheme(SkyRoof.ThemeMode.Dark);
    }

    private void SelectTheme(ThemeMode mode)
    {
      if (mode == ctx.Settings.Ui.Theme) return;

      ctx.Settings.Ui.Theme = mode;
      ctx.Settings.SaveToFile();
      ShowThemeMenuChecks();

      MessageBox.Show("The new theme will be applied the next time SkyRoof FF starts.",
        "Theme", MessageBoxButton.OK, MessageBoxImage.Information);
    }





    //----------------------------------------------------------------------------------------------
    //                                     statusbar
    //----------------------------------------------------------------------------------------------
    public void ShowSatDataStatus()
    {
      if (InvokeIfRequired(ShowSatDataStatus)) return;

      var sett = ctx.Settings.Satellites;
      bool upToDate =
        sett.LastDownloadTime < DateTime.UtcNow.AddDays(-LIST_DOWNLOAD_DAYS) &&
        sett.LastTleTime < DateTime.UtcNow.AddDays(-TLE_DOWNLOAD_DAYS);

      // AMSAT status is optional: its failures turn the light gold, never red
      var amsat = ctx.AmsatStatusLoader;
      bool amsatEnabled = ctx.Settings.Amsat.Enabled;
      bool amsatFailed = amsatEnabled && amsat.LastError != null;

      if (upToDate) SatDataLamp.LampColor = Color.Red;
      else if (!DownloadOk || amsatFailed) SatDataLamp.LampColor = Color.Gold;
      else SatDataLamp.LampColor = Color.Lime;

      string tooltip =
        $"Satellite List:  {ClockWidget.Stamp(sett.LastDownloadTime, "yyyy-MM-dd HH:mm")}\n" +
        $"TLE:                 {ClockWidget.Stamp(sett.LastTleTime, "yyyy-MM-dd HH:mm")}";

      if (amsatEnabled)
      {
        string amsatTime = amsat.LastSuccessTime == null ? "n/a" :
          ClockWidget.Stamp(amsat.LastSuccessTime.Value, "yyyy-MM-dd HH:mm") + (amsat.Expired ? " (expired)" : "");
        tooltip += $"\nAMSAT Status:  {amsatTime}";
      }

      if (!DownloadOk) tooltip += "\nSatellite list / TLE download failed";
      if (amsatFailed) tooltip += $"\nAMSAT status download failed: {amsat.LastError}";

      SatDataLamp.ToolTip = tooltip;
    }

    DateTime StartTime;
    double StartSeconds;
    private void ShowCpuUsage()
    {
      var time = DateTime.UtcNow;
      var usedSeconds = AppDomain.CurrentDomain.MonitoringTotalProcessorTime.TotalSeconds;
      var usage = (usedSeconds - StartSeconds) / (time - StartTime).TotalSeconds * 100d / Environment.ProcessorCount;
      StartTime = time;
      StartSeconds = usedSeconds;

      CpuLoadlabel.Text = $"CPU Load: {usage:00.0}%";
    }

    private void SdrStatus_Click(object sender, System.Windows.RoutedEventArgs e)
    {
      if (System.Windows.Input.Keyboard.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Control) || string.IsNullOrEmpty(ctx.Settings.Sdr.SelectedDeviceName))
        EditSdrDevices();
      else
        ToggleSdrEnabled();
    }

    private void SoundcardLabel_Click(object sender, System.Windows.RoutedEventArgs e)
    {
      var sett = ctx.Settings.Audio;
      sett.SpeakerEnabled = !sett.SpeakerEnabled;
      ctx.SpeakerSoundcard.Enabled = sett.SpeakerEnabled;
      EnableRadioAudio();
      ShowSoundcardLabels();
    }

    private void VacLabel_Click(object sender, System.Windows.RoutedEventArgs e)
    {
      ctx.Settings.OutputStream.Enabled = !ctx.Settings.OutputStream.Enabled;
      EnableDisableVac();
      ShowSoundcardLabels();
    }

    private void SoundcardDropdownBtn_DropDownOpening(object sender, EventArgs e)
    {
      SoundcardDropdownBtn.Items.Clear();
      foreach (var dev in OutputSoundcard<float>.ListDevices(DataFlow.Render))
      {
        // text in a TextBlock, because an underscore in a header is an access key
        var item = new WpfMenuItem { Header = new System.Windows.Controls.TextBlock { Text = dev.Name } };
        item.IsChecked = dev.Id == ctx.Settings.Audio.SpeakerSoundcard;

        item.Click += (s, e) =>
        {
          ctx.Settings.Audio.SpeakerSoundcard = dev.Id;
          ApplyAudioSettings();
        };
        SoundcardDropdownBtn.Items.Add(item);
      }
    }

    private void RxCatLabel_Click(object sender, System.Windows.RoutedEventArgs e)
    {
      ctx.Settings.Cat.RxCat.Enabled = !ctx.Settings.Cat.RxCat.Enabled;
      ctx.CatControl.ApplySettings();
      ShowCatStatus();
    }

    private void TxCatLabel_Click(object sender, System.Windows.RoutedEventArgs e)
    {
      ctx.Settings.Cat.TxCat.Enabled = !ctx.Settings.Cat.TxCat.Enabled;
      ctx.CatControl.ApplySettings();
      ShowCatStatus();
    }

    private void RotLedLabel_Click(object sender, System.Windows.RoutedEventArgs e)
    {
      ctx.Settings.Rotator.Enabled = !ctx.Settings.Rotator.Enabled;
      ctx.RotatorControl.ApplySettings();
    }


    public void ShowCatStatus()
    {
      if (InvokeIfRequired(ShowCatStatus)) return;

      bool rxOutOfBand = ctx.FrequencyControl.IsRxCatTransverterOutOfBand;
      bool txOutOfBand = ctx.FrequencyControl.IsTxCatTransverterOutOfBand;

      if (ctx.CatControl.Rx == null) RxCatLamp.LampColor = Theme.LampOff;
      else if (!ctx.CatControl.Rx!.IsRunning) RxCatLamp.LampColor = Color.Red;
      else if (rxOutOfBand) RxCatLamp.LampColor = Color.Yellow;
      else RxCatLamp.LampColor = Color.Lime;

      if (!ctx.Settings.Cat.TxCat.Enabled) TxCatLamp.LampColor = Theme.LampOff;
      else if (!ctx.FrequencyControl.RadioLink.HasUplink) TxCatLamp.LampColor = Theme.LampIdle;
      else if (!ctx.CatControl.Tx?.IsRunning ?? false) TxCatLamp.LampColor = Color.Red;
      else if (txOutOfBand) TxCatLamp.LampColor = Color.Yellow;
      else TxCatLamp.LampColor = Color.Lime;

      string rxTip = rxOutOfBand
        ? ctx.FrequencyControl.GetRxCatTransverterOutOfBandMessage()
        : ctx.CatControl.Rx?.GetStatusString() ?? "Disabled";
      RxCatLamp.ToolTip = rxTip;

      string? txTip;
      if (!ctx.Settings.Cat.TxCat.Enabled)
        txTip = "Disabled";
      else if (!ctx.FrequencyControl.RadioLink.HasUplink)
        txTip = "No Uplink";
      else if (txOutOfBand)
        txTip = ctx.FrequencyControl.GetTxCatTransverterOutOfBandMessage();
      else
        txTip = ctx.CatControl.Tx?.GetStatusString();
      TxCatLamp.ToolTip = txTip;
    }

    public void ShowRotatorStatus()
    {
      if (InvokeIfRequired(ShowRotatorStatus)) return;

      if (!ctx.Settings.Rotator.Enabled) RotatorLamp.LampColor = Theme.LampOff;
      else if (ctx.FrequencyControl.RadioLink.IsTerrestrial) RotatorLamp.LampColor = Theme.LampIdle;
      else if (ctx.RotatorControl.IsRunning()) RotatorLamp.LampColor = Color.Lime;
      else RotatorLamp.LampColor = Color.Red;

      EnableRotatorMNU.IsChecked = ctx.Settings.Rotator.Enabled;
      TrackRotatorMNU.IsChecked = ctx.RotatorControl.IsTrackChecked;

      RotatorLamp.ToolTip = ctx.RotatorControl.GetStatusString();
    }




    //----------------------------------------------------------------------------------------------
    //                                     threads
    //----------------------------------------------------------------------------------------------
    // the soundcards, the SDR and the CAT engines report their status from their own threads
    private bool InvokeIfRequired(Action action)
    {
      if (Dispatcher.CheckAccess()) return false;
      Dispatcher.BeginInvoke(action);
      return true;
    }

    internal void BeginInvoke(Action action)
    {
      Dispatcher.BeginInvoke(action);
    }




    //----------------------------------------------------------------------------------------------
    //                                     window position
    //----------------------------------------------------------------------------------------------
    // the settings are in pixels, WPF measures in units of 1/96 inch. The app is system DPI aware,
    // so the ratio is the same on all screens
    private double PixelsPerUnit => System.Windows.Media.VisualTreeHelper.GetDpi(this).PixelsPerDip;

    private void RestoreWindowPosition()
    {
      var sett = ctx.Settings.Ui;
      if (sett.MainWindowSize.Width <= 0) return;

      var bounds = Utils.EnsureVisible(new Rectangle(sett.MainWindowLocation, sett.MainWindowSize));
      Left = bounds.X / PixelsPerUnit;
      Top = bounds.Y / PixelsPerUnit;
      Width = bounds.Width / PixelsPerUnit;
      Height = bounds.Height / PixelsPerUnit;
    }

    private void StoreWindowPosition()
    {
      var bounds = WindowState == System.Windows.WindowState.Normal ? new(Left, Top, Width, Height) : RestoreBounds;
      if (bounds.IsEmpty) return;

      var sett = ctx.Settings.Ui;
      sett.MainWindowLocation = new((int)Math.Round(bounds.X * PixelsPerUnit), (int)Math.Round(bounds.Y * PixelsPerUnit));
      sett.MainWindowSize = new((int)Math.Round(bounds.Width * PixelsPerUnit), (int)Math.Round(bounds.Height * PixelsPerUnit));
    }




    //----------------------------------------------------------------------------------------------
    //                                     docking
    //----------------------------------------------------------------------------------------------
    private readonly List<PanelPane> Panes = new();
    private PanelSlot WaterfallSlot = null!;
    private WpfMenuItem WaterfallMNU = null!;

    private void CreatePanes()
    {
      AddPane("GroupViewPanel", "Current Satellite Group", "_Group", 414, 406, () => new GroupViewPanel(ctx));
      AddPane("SatelliteDetailsPanel", "Satellite Details", "Satellite _Details", 356, 584, () => new SatelliteDetailsPanel(ctx));
      AddPane("TransmittersPanel", "Satellite Transmitters", "Satellite _Transmitters", 471, 348, () => new TransmittersPanel(ctx));
      AddPane("PassesPanel", "Satellite Passes", "Satellite _Passes", 434, 584, () => new PassesPanel(ctx));

      // the waterfall is not a pane, it is always in the center
      WaterfallSlot = new(WaterfallPlace, () => new WaterfallPanel(ctx));
      WaterfallSlot.Closed += (s, e) => WaterfallMNU.IsChecked = false;
      WaterfallMNU = AddViewMenuItem("Wideband _Waterfall", () => ShowWaterfall(WaterfallSlot.Panel == null));

      AddPane("TimelinePanel", "Timeline", "T_imeline", 966, 185, () => new TimelinePanel(ctx));
      AddPane("SkyViewPanel", "Sky View", "_Sky View", 314, 295, () => new SkyViewPanel(ctx));
      AddPane("EarthViewPanel", "Earth View", "_Earth View", 400, 379, () => new EarthViewPanel(ctx));
      AddPane("QsoEntryPanel", "QSO Entry", "_QSO Entry", 734, 128, () => new QsoEntryPanel(ctx));
      AddPane("Ft4ConsolePanel", "FT4 Console", "_FT4 Console", 800, 533, () => new Ft4ConsolePanel(ctx));
      AddPane("RecorderPanel", "Recorder", "_Recorder", 612, 172, () => new RecorderPanel(ctx));
      AddPane("QsoSchedulerPanel", "QSO Scheduler", "QSO _Scheduler", 600, 400, () => new QsoSchedulerPanel(ctx));
      AddPane("TelemetryPanel", "Telemetry", "Te_lemetry", 669, 572, () => new TelemetryPanel(ctx));
      AddPane("AutoSelectionPanel", "Auto Selection", "_Auto Selection", 600, 60, () => new AutoSelectionPanel(ctx));
      AddPane("ReceptionLogPanel", "Reception Log", "Reception L_og", 900, 300, () => new ReceptionLogPanel(ctx));
    }

    private void AddPane(string id, string title, string menuText, int width, int height, Func<WpfPanel> createPanel)
    {
      var pane = new PanelPane(id, title, menuText, new Size(width, height), createPanel);
      if (id != "TimelinePanel") pane.TabWith = "TimelinePanel";
      Panes.Add(pane);
      DockHost.Panes.Add(pane);

      var item = AddViewMenuItem(menuText, () => { if (pane.IsOpen) DockHost.Close(pane); else OpenPane(pane); });
      item.SetBinding(WpfMenuItem.IsCheckedProperty,
        new System.Windows.Data.Binding(nameof(pane.IsOpen)) { Source = pane, Mode = System.Windows.Data.BindingMode.OneWay });
    }

    // before the separator and the Reset command
    private WpfMenuItem AddViewMenuItem(string text, Action action)
    {
      var item = new WpfMenuItem { Header = text };
      item.Click += (s, e) => action();
      ViewMNU.Items.Insert(ViewMNU.Items.Count - 2, item);
      return item;
    }

    internal void OpenPanel(string id)
    {
      OpenPane(Panes.First(p => p.PaneId == id));
    }

    // the panel exists when this method returns
    private void OpenPane(PanelPane pane)
    {
      // a panel that was never open gets a window of its own in the middle of the main window, after that
      // it opens where the user has left it
      if (ctx.Settings.Ui.PlacedPanels.Add(pane.PaneId!))
      {
        const int HEADER_HEIGHT = 44;
        double width = pane.FloatSize.Width, height = pane.FloatSize.Height + HEADER_HEIGHT;
        DockHost.Float(pane, new(Left + (ActualWidth - width) / 2, Top + (ActualHeight - height) / 2, width, height));
      }
      else
        DockHost.Show(pane);

      pane.SyncPanel();
    }

    internal bool IsFloating(object panel)
    {
      return Panes.Any(p => p.Slot.Panel == panel && p.State == DockPaneState.Floating);
    }

    private void ShowWaterfall(bool visible)
    {
      if (visible) WaterfallSlot.Open(); else WaterfallSlot.Close();
      WaterfallMNU.IsChecked = visible;
    }

    private void StoreDockingLayout()
    {
      ctx.Settings.Ui.DockLayout = DockHost.SaveLayout();
      ctx.Settings.Ui.WaterfallVisible = WaterfallSlot.Panel != null;
    }

    private void RestoreDockingLayout()
    {
      var sett = ctx.Settings.Ui;

      if (string.IsNullOrEmpty(sett.DockLayout))
      {
        DockHost.LoadLayout(UiSettings.DefaultDockLayout);
        ImportOldLayout();
      }
      else
        try
        {
          DockHost.LoadLayout(sett.DockLayout);
        }
        catch (InvalidDataException ex)
        {
          Log.Error(ex, "Invalid docking layout in the settings");
          DockHost.LoadLayout(UiSettings.DefaultDockLayout);
        }

      SyncPanels();
      ShowWaterfall(sett.WaterfallVisible);
    }

    // SkyRoof with the Windows Forms main window saved its layout in another format. The places of the
    // panels cannot be converted, but the same panels are opened
    private void ImportOldLayout()
    {
      var openPanels = ctx.Settings.Ui.GetOpenPanelsFromOldLayout();
      if (openPanels == null) return;

      foreach (var pane in Panes) pane.IsOpen = openPanels.Contains(pane.PaneId!);
      ctx.Settings.Ui.WaterfallVisible = openPanels.Contains("WaterfallPanel");
    }

    private void ResetDockingLayout()
    {
      ctx.Settings.Ui.PlacedPanels.Clear();
      DockHost.LoadLayout(UiSettings.DefaultDockLayout);
      SyncPanels();
      ShowWaterfall(true);
    }

    private void SyncPanels()
    {
      foreach (var pane in Panes)
      {
        if (pane.IsOpen) ctx.Settings.Ui.PlacedPanels.Add(pane.PaneId!);
        pane.SyncPanel();
      }
    }



    //----------------------------------------------------------------------------------------------
    //                                       timer
    //----------------------------------------------------------------------------------------------
    private const int TICKS_PER_SECOND = 8;
    nuint TickCount;
    private VersionChecker VersionChecker = null!;

    private void timer_Tick(object? sender, EventArgs e)
    {
      // 8 Hz (125 ms) ticks
      TickCount += 1;

      EightHzTick();
      if (TickCount % (TICKS_PER_SECOND / 4) == 0) FourHertzTick();
      if (TickCount % TICKS_PER_SECOND == 0) OneSecondTick();
      if (TickCount % (TICKS_PER_SECOND * 60) == 0) OneMinuteTick().DoNotAwait();
      if (TickCount % (TICKS_PER_SECOND * 3600) == 0) OneHourTick();
    }

    private void EightHzTick()
    {
      ctx.EarthViewPanel?.Advance();
    }

    private void FourHertzTick()
    {
      Clock.ShowTime();
      ctx.SkyViewPanel?.Advance();
      ctx.WaterfallPanel?.ScaleControl?.InvalidateVisual();
      ctx.FrequencyControl.ClockTick();
    }

    private void OneSecondTick()
    {
      ctx.GroupViewPanel?.UpdatePassTimes();
      ctx.PassesPanel?.UpdatePassTimes();
      ctx.TimelinePanel?.Advance();
      ctx.QsoSchedulerPanel?.UpdateWaitTimes();
      ctx.Sdr?.Retry();
      ctx.CatControl.Rx?.Retry();
      ctx.CatControl.Tx?.Retry();
      ctx.Announcer.AnnouncePasses();
      ctx.AutoSelector.Tick();
      ctx.AutoSelectionPanel?.UpdateStatus();
      RotatorWidget.Retry();
      RotatorWidget.Advance();
      ctx.QsoEntryPanel?.SetUtc();
      ctx.TelemetryPanel?.UpdateTxStatus();

      ShowCpuUsage();
    }
    private async Task OneMinuteTick()
    {
      ctx.GroupPasses.PredictMorePasses();
      ctx.HamPasses.PredictMorePasses();
      ctx.SdrPasses.PredictMorePasses();
      ctx.PassesPanel?.ShowPasses();
      ctx.WaterfallPanel?.ScaleControl?.BuildLabels();
      ctx.AmsatStatusLoader.OneMinuteTick();
      ctx.ReceptionMonitor.Log.Save();
    }

    private void OneHourTick()
    {
      CheckDownloadSatelliteList();
      CheckDownloadTle();
    }




    //----------------------------------------------------------------------------------------------
    //                                  time display mode
    //----------------------------------------------------------------------------------------------
    // called by the clock widget when the user switches between UTC and local time. The panels
    // listed here keep the times in UTC and format them when they are shown.
    // The telemetry tree is not redrawn: its captions are dated records of what was received
    // and each one carries the marker of the mode it was written in
    internal void RefreshTimeDisplay()
    {
      ctx.PassesPanel?.RefreshTimes();
      ctx.TimelinePanel?.RefreshTimes();
      ctx.QsoSchedulerPanel?.RefreshTimes();
      ctx.ReceptionLogPanel?.RefreshTimes();
      ctx.SkyViewPanel?.Refresh();
    }




    //----------------------------------------------------------------------------------------------
    //                                 change
    //----------------------------------------------------------------------------------------------
    private void SatnogsDb_ListUpdated(object? sender, EventArgs e)
    {
      if (sender != null)
      {
        ctx.Settings.Satellites.LastDownloadTime = DateTime.UtcNow;
        ctx.Settings.Satellites.LastTleTime = ctx.Settings.Satellites.LastDownloadTime;
        ctx.Settings.SaveToFile();
      }

      ctx.SatnogsDb.Customize(ctx.Settings.Satellites.SatelliteCustomizations);
      ctx.AmsatStatusLoader.ApplyCatalog();
      ctx.Settings.Satellites.DeleteInvalidData(ctx.SatnogsDb);

      SatelliteSelecionWidget.LoadSatelliteGroups();
      SatellitePhotoWidget.SetSatellite(ctx.SatelliteSelector.SelectedSatellite);

      ctx.HamPasses.FullRebuild();
      ctx.GroupPasses.FullRebuild();
      ctx.SdrPasses.FullRebuild();

      ctx.PassesPanel?.ShowPasses();
      ctx.SkyViewPanel?.ClearPass();
      ctx.WaterfallPanel?.ScaleControl?.BuildLabels();
      ctx.QsoSchedulerPanel?.SetSatelliteList();

      ShowSatDataStatus();
    }

    internal void SetLocation()
    {
      // update data
      ctx.GroupPasses = new(ctx);
      ctx.GroupPasses.FullRebuild();

      ctx.HamPasses = new(ctx);
      ctx.HamPasses.FullRebuild();

      ctx.SdrPasses = new(ctx);
      ctx.SdrPasses.FullRebuild();

      ctx.SatelliteSelector.SetSelectedPass(null);
      ctx.WaterfallPanel?.ScaleControl?.BuildLabels();
      ctx.GroupViewPanel?.LoadGroup();
      ctx.PassesPanel?.ShowPasses();
      ctx.EarthViewPanel?.SetGridSquare();
      ctx.SkyViewPanel?.ClearPass();
      ctx.QsoSchedulerPanel?.UpdatePredictions();
    }

    private void SatnogsDb_TleUpdated(object? sender, EventArgs e)
    {
      ctx.Settings.Satellites.LastTleTime = DateTime.UtcNow;
      ShowSatDataStatus();
      SatelliteSelecionWidget.TleChanged();

      ctx.HamPasses.Rebuild();
      ctx.GroupPasses.Rebuild();
      ctx.SdrPasses.Rebuild();

      ctx.SatelliteSelector.SetSelectedPass(null);
      ctx.GroupViewPanel?.LoadGroup(); // replace passes attached to sats
      ctx.PassesPanel?.ShowPasses();
      ctx.SkyViewPanel?.ClearPass();
      ctx.WaterfallPanel?.ScaleControl?.BuildLabels();
      ctx.QsoSchedulerPanel?.UpdatePredictions();
    }

    private void SatelliteSelector_SelectedGroupChanged(object? sender, EventArgs e)
    {
      ctx.GroupViewPanel?.LoadGroup();
      ctx.GroupPasses.FullRebuild();
      ctx.PassesPanel?.ShowPasses();
      ctx.SkyViewPanel?.ClearPass();
      ctx.QsoSchedulerPanel?.SetSatelliteList();
    }

    private void SatelliteSelector_SelectedSatelliteChanged(object? sender, EventArgs e)
    {
      ctx.GroupViewPanel?.ShowSelectedSat();
      ctx.EarthViewPanel?.SetSatellite();
      ctx.SatelliteDetailsPanel?.SetSatellite();
      ctx.TransmittersPanel?.SetSatellite();
      ctx.PassesPanel?.ShowPasses();
      ctx.QsoEntryPanel?.SetSatellite();
      SatellitePhotoWidget.SetSatellite(ctx.SatelliteSelector.SelectedSatellite);
    }

    private void SatelliteSelector_SelectedTransmitterChanged(object? sender, EventArgs e)
    {
      ctx.FrequencyControl.SetTransmitter();
      ctx.TransmittersPanel?.ShowSelectedTransmitter();
      ctx.WaterfallPanel?.BringInView(ctx.FrequencyControl.RadioLink.CorrectedDownlinkFrequency);
      ctx.SdrPasses.UpdateFrequencyRange();
      ctx.WaterfallPanel?.ScaleControl?.BuildLabels();
      ctx.QsoEntryPanel?.SetBand();
      ctx.QsoEntryPanel?.SetMode();
      ctx.RecorderPanel?.RememberRecordingEvents();
      ctx.TelemetryPanel?.SetTransmitter();
    }

    // the user has added, edited or deleted a transmitter
    internal void TransmittersChanged(SatnogsDbSatellite satellite, SatnogsDbTransmitter? selected)
    {
      SatelliteSelecionWidget.TransmittersChanged(satellite, selected);
      ctx.TransmittersPanel?.SetSatellite();
      ctx.WaterfallPanel?.ScaleControl?.BuildLabels();
    }

    private void SatelliteSelector_SelectedPassChanged(object? sender, EventArgs e)
    {
      SatellitePass? pass = ctx.SatelliteSelector.SelectedPass;
      ctx.SkyViewPanel?.SetPass(pass);
      ctx.EarthViewPanel?.SetPass(pass);
      RotatorWidget.SetPass(pass);
    }
  }
}
