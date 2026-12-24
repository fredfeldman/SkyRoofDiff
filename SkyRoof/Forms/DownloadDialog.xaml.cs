using System.ComponentModel;
using Serilog;

namespace SkyRoof
{
  public partial class DownloadDialog : DialogWindow
  {
    private readonly Context ctx;
    private SatnogsDb? db;
    private bool IsClosed;

    private DownloadDialog(Context ctx)
    {
      InitializeComponent();
      this.ctx = ctx;
    }

    public static bool Download(Context ctx)
    {
      return new DownloadDialog(ctx).ShowDialog();
    }

    // the download must not go on and replace the list later, no matter how the dialog was closed
    protected override void OnClosed(EventArgs e)
    {
      base.OnClosed(e);
      IsClosed = true;
      db?.AbortDownload();
    }

    private async void DownloadDialog_Shown(object? sender, EventArgs e)
    {
      db = new();
      db.DownloadProgress += SatnogsDb_DownloadProgress;

      // download files
      try
      {
        await db.DownloadAll();
      }
      catch (Exception ex)
      {
        ShowError(ex, "Download Failed");
        return;
      }
      if (IsClosed) return;

      // import files
      try
      {
        db.ImportAll();
        ctx.SatnogsDb.ReplaceSatelliteList(db);
      }
      catch (Exception ex)
      {
        ShowError(ex, "Data Import Failed");
        return;
      }

      db = null;
      DialogResult = true;
    }

    private void ShowError(Exception ex, string text)
    {
      Log.Error(ex, text);
      db = null;
      ErrorLabel.Text = text;
      CloseBtn.Content = "Close";
    }

    private void SatnogsDb_DownloadProgress(object? sender, ProgressChangedEventArgs e)
    {
      DownloadProgressBar.Value = e.ProgressPercentage;
    }
  }
}
