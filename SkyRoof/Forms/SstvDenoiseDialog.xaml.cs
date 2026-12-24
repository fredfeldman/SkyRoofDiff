using Serilog;
using VE3NEA.SkySSTV;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Input;
  using System.Windows.Media;
  using UILibrary.Wpf.Controls;

  // Modal post-filter editor for a completed SSTV image (sstv-denoise-plan.md §8, D2/D12). The filter runs
  // on the RAW reconstruction carried by the image event, never on the picture currently displayed, so
  // re-applying at new settings always starts from the original and no amount of pressing Apply can compound
  // one filter onto another. That is also why there is no Undo button: selecting None IS the undo.
  //
  // Explicit Apply rather than live re-filtering (D12, closed 2026-08-08 on measured runtimes): the worst
  // case in the mode table is PD290 at 0.73 s two-pass NLM, and Robot 36 — 212 of 214 corpus images — is
  // ~0.2 s. Sub-second is why there is a wait cursor here and no progress bar, and why the library needs no
  // progress or cancellation hook.
  //
  // Settings are deliberately NOT remembered between images (user, 2026-08-07). The right strength depends
  // on the capture — §9.3 measured the working window moving with SNR — so a value carried over from a
  // different pass is a misleading starting point rather than a convenience.
  public partial class SstvDenoiseDialog : DialogWindow
  {
    // the raw, unfiltered reconstruction: the source every Apply starts from
    private SstvImagePlanes Planes = null!;

    // that same reconstruction as a picture — what None shows. NOT the image the panel was displaying:
    // that one has ALREADY been through the decode-time Wiener, which is the decoder's default (D15), so
    // showing it under None would label a filtered picture as unfiltered. None here means what it says.
    private RgbImage Unfiltered = null!;

    // the rendering currently on display, and what OK hands back
    public RgbImage Result { get; private set; } = null!;

    // the settings that produced Result, for the caller's status line
    public SstvDenoiseOptions Options { get; private set; } = new();

    public SstvDenoiseDialog()
    {
      InitializeComponent();
    }

    /// <summary>Open on one image. <paramref name="planes"/> is the event's raw reconstruction, which is
    /// both the source every filter runs on and the picture the dialog opens showing. The dialog is centered
    /// over <paramref name="anchor"/>, an area of the screen in pixels (the Telemetry panel).</summary>
    public bool Open(SstvImagePlanes planes, string caption, System.Drawing.Rectangle anchor)
    {
      Planes = planes;
      Unfiltered = planes.ToRgb();
      Result = Unfiltered;
      CenterOver = anchor;

      Title = $"Denoise Image — {caption}";
      LoadDefaults();
      ShowImage(Unfiltered, "unfiltered");
      return ShowDialog();
    }


    //----------------------------------------------------------------------------------------------
    //                                          controls
    //----------------------------------------------------------------------------------------------
    // The spinners open on the library defaults, which are the settled values of the plan's §9 sweeps and
    // are also what the decode path runs (D22), so every control is a departure from a known-good setting.
    // The METHOD opens on None, though, not on the library default: the dialog starts by showing the raw
    // reconstruction, and a radio button saying anything else would be describing a filter that has not run.
    private void LoadDefaults()
    {
      var d = new SstvDenoiseOptions();

      NoneRadio.IsChecked = true;

      WienerWidthSpinner.Value = d.WienerWindowW;
      WienerHeightSpinner.Value = d.WienerWindowH;

      NlmStrengthSpinner.Value = (decimal)d.NlmSig;
      NlmPatchSpinner.Value = d.NlmPatchWing;
      NlmTwoPassCheckBox.IsChecked = d.NlmTwoPass;

      SkipNoiseBandsCheckBox.IsChecked = d.SkipNoiseOnlyBands;

      EnableControls();
    }

    // only the selected filter's group is live: the other group's numbers describe a filter that is not
    // running, and leaving them editable invites the operator to tune something with no effect
    private void EnableControls()
    {
      WienerGroupBox.IsEnabled = WienerRadio.IsChecked == true;
      NlmGroupBox.IsEnabled = NlmRadio.IsChecked == true;
      // the noise-band gate is not a property of either filter — it decides which ROWS are filtered at all,
      // and both methods honor it — so it sits outside both groups and follows neither
      SkipNoiseBandsCheckBox.IsEnabled = NoneRadio.IsChecked != true;
    }

    private void MethodRadio_Checked(object sender, RoutedEventArgs e)
    {
      EnableControls();
    }

    // a field left empty goes back to the library default
    private void RestoreEmptyFields()
    {
      var d = new SstvDenoiseOptions();
      WienerWidthSpinner.Value ??= d.WienerWindowW;
      WienerHeightSpinner.Value ??= d.WienerWindowH;
      NlmStrengthSpinner.Value ??= (decimal)d.NlmSig;
      NlmPatchSpinner.Value ??= d.NlmPatchWing;
    }

    /// <summary>The settings the controls currently hold. Everything not named here keeps its library
    /// default — the §9.1 mapping law and the chroma arms because they are measurement axes rather than
    /// taste, and the search radius, both colour strengths and the Wiener gain floor because their sweeps
    /// are settled and re-litigating them per image is not what this dialog is for.</summary>
    private SstvDenoiseOptions CurrentOptions() => new()
    {
      Method = NoneRadio.IsChecked == true ? SstvDenoiseMethod.None
             : WienerRadio.IsChecked == true ? SstvDenoiseMethod.Wiener
             : SstvDenoiseMethod.Nlm,

      WienerWindowW = (int)WienerWidthSpinner.Value!,
      WienerWindowH = (int)WienerHeightSpinner.Value!,

      NlmSig = (double)NlmStrengthSpinner.Value!,
      NlmPatchWing = (int)NlmPatchSpinner.Value!,
      NlmTwoPass = NlmTwoPassCheckBox.IsChecked == true,

      SkipNoiseOnlyBands = SkipNoiseBandsCheckBox.IsChecked == true
    };


    //----------------------------------------------------------------------------------------------
    //                                           filtering
    //----------------------------------------------------------------------------------------------
    private void ApplyBtn_Click(object sender, RoutedEventArgs e)
    {
      RestoreEmptyFields();
      var options = CurrentOptions();

      if (options.Method == SstvDenoiseMethod.None)
      {
        Options = options;
        Result = Unfiltered;
        ShowImage(Unfiltered, "unfiltered");
        return;
      }

      string? error = null;

      // sub-second even for PD 290, so a wait cursor is the whole progress indication (D12)
      Mouse.OverrideCursor = Cursors.Wait;
      try
      {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var filtered = Planes.Denoise(options).ToRgb();
        sw.Stop();

        Options = options;
        Result = filtered;
        string name = options.Method == SstvDenoiseMethod.Wiener ? "Wiener" : "non-local means";
        ShowImage(filtered, $"{name}, {sw.Elapsed.TotalSeconds:0.00} s");
      }
      catch (Exception ex)
      {
        Log.Error(ex, "SSTV denoise failed");
        error = ex.Message;
      }
      finally
      {
        Mouse.OverrideCursor = null;
      }

      if (error != null) UiMessage.Show(this, error, "Denoise Failed", Tone.Danger);
    }

    private void OkBtn_Click(object sender, RoutedEventArgs e)
    {
      DialogResult = true;
    }


    //----------------------------------------------------------------------------------------------
    //                                            preview
    //----------------------------------------------------------------------------------------------
    private void ShowImage(RgbImage image, string status)
    {
      Displayed = image;
      DisplayStatus = status;
      PreviewBox.Source = image.ToBitmapSource();
      Zoom = ClampZoom(Zoom);                 // the picture may have changed shape, so the fit limit may have too
      RenderPreview();
    }

    private void RenderPreview()
    {
      if (Displayed == null) return;

      // a pixel of the picture takes Zoom pixels of the screen
      double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
      PreviewBox.Width = Displayed.Width * Zoom / scale;
      PreviewBox.Height = Displayed.Height * Zoom / scale;
      StatusLabel.Text = $"{Displayed.Width} x {Displayed.Height}  —  {DisplayStatus}  —  {Zoom:0.##}x";
    }


    //----------------------------------------------------------------------------------------------
    //                                             zoom
    //----------------------------------------------------------------------------------------------
    // Opens at 2x, because the artifacts at stake — residual speckle, the dash texture of §9.7, a stroke
    // thinned by the Wiener — are one to three pixels across and are simply not resolvable at 1:1 on a
    // modern display. The wheel then runs from 1x to the magnification at which the picture just fills the
    // pane, so it is always whole: there is nothing to scroll to and nothing hidden off the edge. Enlarging
    // the dialog raises that upper limit, which is what makes real magnification available — maximizing the
    // window is how you get to 5x or 6x on a Robot 36 image.

    private const double ZoomMin = 1.0;
    private const double ZoomStep = 0.25;

    // the picture on display, kept so a zoom can re-render without re-filtering
    private RgbImage? Displayed;
    private string DisplayStatus = "";
    private double Zoom = 2.0;

    // the wheel over the picture does not need the focus, which is in a field or a button
    private void PreviewPanel_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
      e.Handled = true;                       // never let it scroll the pane as well

      double zoom = ClampZoom(Zoom + (e.Delta > 0 ? ZoomStep : -ZoomStep));
      if (zoom == Zoom) return;

      Zoom = zoom;
      RenderPreview();
    }

    // The upper limit is the fit: the magnification at which the picture just fills the pane. Measured
    // against the size of PreviewPanel rather than its viewport deliberately — the viewport shrinks when a scroll bar
    // appears, so a fit derived from it would lower the limit, hide the bar, raise the limit again and
    // oscillate. The lower limit stands at 1x even for a picture too large to fit (PD 290 in a small
    // window), which is the one case the pane really does have to scroll.
    private double ClampZoom(double zoom)
    {
      if (Displayed == null || PreviewPanel.ActualWidth == 0) return zoom;
      double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
      double fit = Math.Min(PreviewPanel.ActualWidth * scale / Displayed.Width, PreviewPanel.ActualHeight * scale / Displayed.Height);
      return Math.Clamp(zoom, ZoomMin, Math.Max(ZoomMin, fit));
    }

    // resizing the dialog moves the fit limit, so a zoom sitting at the old one follows it up or down
    private void PreviewPanel_SizeChanged(object sender, SizeChangedEventArgs e)
    {
      double zoom = ClampZoom(Zoom);
      if (zoom != Zoom) { Zoom = zoom; RenderPreview(); }
    }
  }
}
