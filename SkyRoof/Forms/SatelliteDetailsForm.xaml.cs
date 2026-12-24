using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Data;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Controls;
  using System.Windows.Media;

  public partial class SatelliteDetailsForm : DialogWindow
  {
    private const string LayoutKey = "SatelliteDetailsForm";

    private readonly UiSettings ui;
    private readonly SatnogsDbSatellite Satellite;

    private SatelliteDetailsForm(SatnogsDbSatellite satellite, UiSettings ui)
    {
      this.ui = ui;
      Satellite = satellite;

      InitializeComponent();

      foreach (var table in new[] { PropertyTable, TransmitterTable })
        table.GroupStyle.Add(new() { ContainerStyle = (Style)FindResource("Panel.Table.Group") });
      foreach (var column in TransmitterTable.Columns.OfType<DataGridTextColumn>())
        column.ElementStyle = (Style)FindResource("Panel.Table.Text");

      RestoreLayout();
      ShowSatellite();
    }

    internal static void ShowSatellite(SatnogsDbSatellite? satellite, Context ctx)
    {
      if (satellite != null) new SatelliteDetailsForm(satellite, ctx.Settings.Ui).ShowDialog();
    }

    private void ShowSatellite()
    {
      Satellite.ComputeOrbitDetails();
      SatNameLabel.Text = Satellite.name;
      SatAkaLabel.Visibility = VisibleIf(Satellite.AllNames.Count > 1);
      SatAkaLabel.Text = $"a.k.a. {string.Join(", ", Satellite.AllNames.Where(s => s != Satellite.name))}";
      SatAkaLabel.ToolTip = SatAkaLabel.Text;

      ImageLabel.Visibility = VisibleIf(!string.IsNullOrEmpty(Satellite.image));
      WebsiteLabel.Visibility = VisibleIf(!string.IsNullOrEmpty(Satellite.website));

      PropertyTable.ItemsSource = GroupItems(SatelliteDetailsPanel.ItemData.FromSatellite(Satellite));
      TransmitterTable.ItemsSource = GroupItems(TransmittersPanel.ItemData.FromSatellite(Satellite));
    }

    private static ListCollectionView GroupItems(TableItem[] items)
    {
      var view = new ListCollectionView(items);
      view.GroupDescriptions.Add(new PropertyGroupDescription("Group"));
      return view;
    }

    private static Visibility VisibleIf(bool visible)
    {
      return visible ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ImageLabel_Click(object sender, RoutedEventArgs e)
    {
      Process.Start(new ProcessStartInfo($"https://db-satnogs.freetls.fastly.net/media/{Satellite.image}") { UseShellExecute = true });
    }

    private void WebsiteLabel_Click(object sender, RoutedEventArgs e)
    {
      Process.Start(new ProcessStartInfo(Satellite.website) { UseShellExecute = true });
    }

    private void SatnogsLabel_Click(object sender, RoutedEventArgs e)
    {
      Process.Start(new ProcessStartInfo($"https://db.satnogs.org/satellite/{Satellite.sat_id}") { UseShellExecute = true });
    }




    //----------------------------------------------------------------------------------------------
    //                                          layout
    //----------------------------------------------------------------------------------------------
    // all sizes are saved in pixels
    private double PixelsPerUnit => VisualTreeHelper.GetDpi(this).DpiScaleX;

    private void RestoreLayout()
    {
      var sett = ui.SatelliteDetailsForm;
      if (sett.Size.Width > 0) (Width, Height) = (sett.Size.Width / PixelsPerUnit, sett.Size.Height / PixelsPerUnit);

      ui.RestoreColumnWidths(LayoutKey, TransmitterTable);
      if (ui.PropertyGridLabelWidths.TryGetValue(LayoutKey, out int width)) LabelColumn.Width = new(width / PixelsPerUnit);

      // a fraction, not the height, so that the tables are resized together with the window
      if (sett.SplitterDistance > 0)
        Loaded += (s, e) =>
        {
          double total = UpperRow.ActualHeight + LowerRow.ActualHeight;
          double maximum = Math.Max(UpperRow.MinHeight, total - LowerRow.MinHeight);
          double upper = Math.Clamp(sett.SplitterDistance / PixelsPerUnit, UpperRow.MinHeight, maximum);
          UpperRow.Height = new(upper, GridUnitType.Star);
          LowerRow.Height = new(total - upper, GridUnitType.Star);
        };
    }

    protected override void OnClosing(CancelEventArgs e)
    {
      base.OnClosing(e);

      if (WindowState == WindowState.Normal)
        ui.SatelliteDetailsForm.Size = new((int)Math.Round(ActualWidth * PixelsPerUnit), (int)Math.Round(ActualHeight * PixelsPerUnit));

      ui.SatelliteDetailsForm.SplitterDistance = (int)Math.Round(UpperRow.ActualHeight * PixelsPerUnit);
      ui.SaveColumnWidths(LayoutKey, TransmitterTable);
      ui.PropertyGridLabelWidths[LayoutKey] = (int)Math.Round(LabelColumn.ActualWidth * PixelsPerUnit);
    }
  }
}
