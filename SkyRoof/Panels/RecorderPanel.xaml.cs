using CSCore.SoundIn;
using MathNet.Numerics;
using MultimediaTimer;
using NAudio.MediaFoundation;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Serilog;
using VE3NEA;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Input;
  using System.Windows.Media;
  using System.Windows.Threading;

  public partial class RecorderPanel : WpfPanel
  {
    private readonly Context ctx = null!;
    private const int PLAYBACK_TIMER_INTERVAL_MS = 20;
    private const int PLAYBACK_UI_INTERVAL_MS = 100;
    private readonly DispatcherTimer recordingTimer = new();
    private readonly DispatcherTimer playbackUiTimer = new();
    private MultimediaTimer.Timer? playbackTimer;
    private RecordingManager recordingManager = null!;
    private DateTime RecordingStart;

    public RecordingEvents RecordingEvents => recordingManager.RecordingEvents;
    internal bool isPlayingBack => recordingManager?.IsPlayingBack == true;

    //----------------------------------------------------------------------------------------------
    //                                        startup
    //----------------------------------------------------------------------------------------------
    public RecorderPanel(Context ctx)
    {
      InitializeComponent();

      this.ctx = ctx;
      recordingManager = new(ctx);
      WaveformWidget.RecordingManager = recordingManager;
      WaveformWidget.GainDb = (int)GainSlider.Value;
      Log.Information("Creating RecorderPanel");

      ctx.RecorderPanel = this;

      // Initialize recording timer
      recordingTimer.Interval = TimeSpan.FromSeconds(1);
      recordingTimer.Tick += RecordingTimer_Tick;

      playbackUiTimer.Interval = TimeSpan.FromMilliseconds(PLAYBACK_UI_INTERVAL_MS);
      playbackUiTimer.Tick += PlaybackUiTimer_Tick;

      playbackTimer = new MultimediaTimer.Timer();
      playbackTimer.Mode = TimerMode.Periodic;
      playbackTimer.Interval = TimeSpan.FromMilliseconds(PLAYBACK_TIMER_INTERVAL_MS);
      playbackTimer.Resolution = TimeSpan.FromMilliseconds(1);
      playbackTimer.Elapsed += PlaybackTimer_Elapsed;

      ApplySettings();
    }

    protected override void OnClosing()
    {
      Log.Information("Closing RecorderPanel");

      // Stop recording if active
      if (recordingManager.IsRecording) StopRecording();
      if (recordingManager.IsPlayingBack) StopPlayback();

      // Dispose timer
      recordingTimer.Stop();
      playbackUiTimer.Stop();
      if (playbackTimer != null)
      {
        playbackTimer.Stop();
        playbackTimer.Elapsed -= PlaybackTimer_Elapsed;
        playbackTimer = null;
      }

      WaveformWidget.RecordingManager = null;
      ctx.RecorderPanel = null;

      // Save UI state to settings if needed
      // ctx.Settings.Recorder.SplitterDistance = SplitContainer.SplitterDistance;

      // Dispose of any resources here
    }

    public void ApplySettings()
    {
      // Apply settings when the panel is created or settings are changed
      // var sett = ctx.Settings.Recorder;
    }




    //----------------------------------------------------------------------------------------------
    //                                        commands
    //----------------------------------------------------------------------------------------------
    private void RecordBtn_Click(object sender, RoutedEventArgs e)
    {
      if (recordingManager.IsRecording) StopRecording();
      else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) RecordIqMNU_Click(sender, e);
      else RecordAudioMNU_Click(sender, e);
    }

    private void RecordAudioMNU_Click(object sender, RoutedEventArgs e)
    {
      StartRecording(true);
    }

    private void RecordIqMNU_Click(object sender, RoutedEventArgs e)
    {
      StartRecording(false);
    }

    private void SaveBtn_Click(object sender, RoutedEventArgs e)
    {
      if (recordingManager.IsRecordingAudio) SaveMp3MNU_Click(sender, e);
      else SaveWavMNU_Click(sender, e);
    }

    private void SaveMenu_Opened(object sender, RoutedEventArgs e)
    {
      SaveMp3MNU.IsEnabled = recordingManager.IsRecordingAudio;
    }

    private void SaveMp3MNU_Click(object sender, RoutedEventArgs e)
    {
      SaveRecordingWithDialog("mp3");
    }

    private void SaveWavMNU_Click(object sender, RoutedEventArgs e)
    {
      SaveRecordingWithDialog("wav");
    }

    private void LoadBtn_Click(object sender, RoutedEventArgs e)
    {
      var dialog = new Microsoft.Win32.OpenFileDialog();
      dialog.Filter = "Audio Files (*.wav;*.mp3)|*.wav;*.mp3|All Files (*.*)|*.*";
      dialog.InitialDirectory = GetRecordingsPath();
      dialog.Title = "Load Recording";

      if (dialog.ShowDialog() != true) return;

      try
      {
        LoadRecording(dialog.FileName);
      }
      catch (Exception ex)
      {
        MessageBox.Show($"Error loading file: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        Log.Error(ex, "Error loading recording");
      }
    }

    private void PlaybackBtn_Click(object sender, RoutedEventArgs e)
    {
      if (recordingManager.IsPlayingBack) StopPlayback();
      else StartPlayback();
    }




    //----------------------------------------------------------------------------------------------
    //                                        record
    //----------------------------------------------------------------------------------------------
    private void StartRecording(bool isAudio)
    {
      SetActive(RecordBtn, Brushes.LightCoral);
      recordingManager.StartRecording(isAudio);
      StatusLabel.Text = recordingManager.GetRecordingStatus();
      recordingTimer.Start();
      RecordingStart = DateTime.Now;

      // Disable controls during recording
      SetRecordMenuEnabled(false);
      SetSaveButtonsEnabled(false);
      LoadBtn.IsEnabled = false;
      PlaybackBtn.IsEnabled = false;
      RecordBtn.ToolTip = "Stop Recording";

      WaveformWidget.InvalidateVisual();
    }

    private void StopRecording()
    {
      TimeSpan duration = recordingManager.StopRecording();

      SetActive(RecordBtn, null);
      recordingTimer.Stop();

      StatusLabel.Text = $"Recording stopped - Duration: {duration:mm\\:ss}";
      Log.Information($"Recording stopped - {recordingManager.SamplesInBuffer} samples recorded");

      // Enable Save button if we have data
      SetSaveButtonsEnabled(recordingManager.HasData);

      // Re-enable controls
      SetRecordMenuEnabled(true);
      LoadBtn.IsEnabled = true;
      PlaybackBtn.IsEnabled = recordingManager.HasData;
      RecordBtn.ToolTip = "Record Audio";

      WaveformWidget.InvalidateVisual();
    }

    private void SetSaveButtonsEnabled(bool enabled)
    {
      SaveBtn.IsEnabled = enabled;
    }

    // the button itself stays enabled during recording, it stops the recording then
    private void SetRecordMenuEnabled(bool enabled)
    {
      RecordAudioMNU.IsEnabled = enabled;
      RecordIqMNU.IsEnabled = enabled;
    }

    // a bright button shows that recording or playback is running, null restores the normal colors
    private static void SetActive(System.Windows.Controls.Button button, Brush? brush)
    {
      if (brush == null)
      {
        button.ClearValue(BackgroundProperty);
        button.ClearValue(ForegroundProperty);
      }
      else
      {
        button.Background = brush;
        button.Foreground = Brushes.Black; // fixed: on a light color
      }
    }

    private void HandleBufferFull()
    {
      StopRecording();
      StatusLabel.Text = "Recording stopped - Buffer full (30 min)";
    }




    //----------------------------------------------------------------------------------------------
    //                                        play back
    //----------------------------------------------------------------------------------------------
    private void StartPlayback()
    {
      if (!recordingManager.StartPlayback()) return;

      SetActive(PlaybackBtn, Brushes.LightGreen);
      PlaybackBtn.ToolTip = "Stop Playback";
      UpdatePlaybackStatus();
      Log.Information("Starting playback");

      RecordBtn.IsEnabled = false;
      LoadBtn.IsEnabled = false;
      SetSaveButtonsEnabled(false);

      playbackUiTimer.Start();
      playbackTimer?.Start();
      WaveformWidget.InvalidateVisual();
    }

    private void StopPlayback(bool resetPosition = false)
    {
      playbackUiTimer.Stop();
      playbackTimer?.Stop();
      recordingManager.StopPlayback(resetPosition);

      SetActive(PlaybackBtn, null);
      PlaybackBtn.ToolTip = "Start Playback";
      StatusLabel.Text = "Playback stopped";
      Log.Information("Playback stopped");

      RecordBtn.IsEnabled = true;
      LoadBtn.IsEnabled = true;
      SetSaveButtonsEnabled(recordingManager.HasData);
      WaveformWidget.InvalidateVisual();
    }

    private void PlaybackTimer_Elapsed(object? sender, EventArgs e)
    {
      if (recordingManager.PumpPlaybackChunk()) return;

      Dispatcher.BeginInvoke(() => StopPlayback(true));
    }

    private void PlaybackUiTimer_Tick(object? sender, EventArgs e)
    {
      if (!recordingManager.IsPlayingBack) return;

      UpdatePlaybackStatus();
      WaveformWidget.InvalidateVisual();
    }

    private void UpdatePlaybackStatus()
    {
      StatusLabel.Text = recordingManager.GetPlaybackStatus();
    }

    private void WaveformWidget_SeekRequested(object? sender, WaveformWidget.SeekRequestedEventArgs e)
    {
      if (!recordingManager.IsPlayingBack) return;

      playbackTimer?.Stop();
      bool ok = recordingManager.SeekPlaybackToPosition(e.Position);
      if (!ok)
      {
        StopPlayback(true);
        return;
      }

      UpdatePlaybackStatus();
      WaveformWidget.InvalidateVisual();
      playbackTimer?.Start();
    }




    //----------------------------------------------------------------------------------------------
    //                                        data in
    //----------------------------------------------------------------------------------------------
    internal void AddIqSamples(DataEventArgs<Complex32> e)
    {
      if (!recordingManager.AddIqSamples(e)) return;
      Dispatcher.BeginInvoke(HandleBufferFull);
    }

    internal void AddAudioSamples(DataEventArgs<float> e)
    {
      if (!recordingManager.AddAudioSamples(e)) return;
      Dispatcher.BeginInvoke(HandleBufferFull);
    }




    //----------------------------------------------------------------------------------------------
    //                                        read/write file
    //----------------------------------------------------------------------------------------------
    private void LoadRecording(string filename)
    {
      bool hasData = recordingManager.LoadRecording(filename);
      SetSaveButtonsEnabled(hasData);
      PlaybackBtn.IsEnabled = hasData;

      StatusLabel.Text = $"Loaded {Path.GetFileName(filename)}";
      Log.Information($"Recording loaded from {filename}");
      WaveformWidget.InvalidateVisual();
    }

    private void SaveRecordingWithDialog(string ext)
    {
      bool isMp3 = ext == "mp3";
      bool isIqWav = ext == "wav" && !recordingManager.IsRecordingAudio;

      var dialog = new Microsoft.Win32.SaveFileDialog();
      dialog.Filter = isMp3
        ? "MP3 Files (*.mp3)|*.mp3|All Files (*.*)|*.*"
        : isIqWav
          ? "I/Q WAV Files (*.iq.wav)|*.iq.wav|WAV Files (*.wav)|*.wav|All Files (*.*)|*.*"
          : "WAV Files (*.wav)|*.wav|All Files (*.*)|*.*";
      dialog.DefaultExt = isIqWav ? "iq.wav" : ext;
      dialog.InitialDirectory = GetRecordingsPath();
      dialog.FileName = BuildRecordingFileName(ext, isIqWav);

      if (dialog.ShowDialog() != true) return;

      string fileName = isIqWav ? EnsureIqWavExtension(dialog.FileName) : dialog.FileName;

      try
      {
        recordingManager.SaveRecording(fileName, isMp3);
        StatusLabel.Text = $"Saved to {Path.GetFileName(fileName)}";
        Log.Information($"Recording saved to {fileName}");
      }
      catch (Exception ex)
      {
        MessageBox.Show($"Error saving file: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        Log.Error(ex, "Error saving recording");
      }
    }

    private string EnsureIqWavExtension(string fileName)
    {
      if (fileName.EndsWith(".iq.wav", StringComparison.OrdinalIgnoreCase)) return fileName;
      if (fileName.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
        return fileName[..^4] + ".iq.wav";

      return fileName + ".iq.wav";
    }

    private string GetRecordingsPath()
    {
      string path = Path.Combine(Utils.GetUserDataFolder(), "Recordings");
      Directory.CreateDirectory(path);
      return path;
    }

    private string BuildRecordingFileName(string ext, bool isIqWav)
    {
      string? satelliteName = recordingManager.RecordingEvents.GetSingleSatelliteName();
      return RecordingManager.BuildRecordingFileName(RecordingStart, satelliteName, ext, isIqWav);
    }




    //----------------------------------------------------------------------------------------------
    //                                        widget
    //----------------------------------------------------------------------------------------------
    private void GainSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
      double db = GainSlider.Value;
      GainSlider.ToolTip = $"Gain {db:F0} dB";
      WaveformWidget.GainDb = (int)db;
      WaveformWidget.InvalidateVisual();
    }

    private void RecordingTimer_Tick(object? sender, EventArgs e)
    {
      if (!recordingManager.IsRecording) return;

      RememberRecordingEvents();
      StatusLabel.Text = recordingManager.GetRecordingStatus();
      WaveformWidget.InvalidateVisual();
    }

    internal void RememberRecordingEvents()
    {
      if (!recordingManager.RememberRecordingEvents()) return;
      WaveformWidget.InvalidateVisual();
    }

    internal void RememberQsoSaved(string callsign)
    {
      if (!recordingManager.RememberQsoSaved(callsign)) return;
      WaveformWidget.InvalidateVisual();
    }
  }
}
