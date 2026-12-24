using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows.Data;
using Serilog;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Media;

  public partial class SatelliteDetailsPanel : WpfPanel
  {
    // a property of SatnogsDbSatellite, described by its attributes
    public class ItemData : TableItem
    {
      private readonly string Description;

      public string Group { get; }
      public string Name { get; }
      public string Value { get; }

      public ItemData(SatnogsDbSatellite sat, PropertyDescriptor property)
      {
        Group = property.Category;
        Name = property.DisplayName;
        Description = property.Description;

        object? value = property.GetValue(sat);
        Value = value == null ? "" : property.Converter.ConvertToString(null, CultureInfo.CurrentCulture, value) ?? "";
      }

      public override string GetToolTipText()
      {
        return string.Join("\n", new[] { Description, Value }.Where(s => !string.IsNullOrEmpty(s)));
      }

      public static ItemData[] FromSatellite(SatnogsDbSatellite sat)
      {
        return TypeDescriptor.GetProperties(sat).Cast<PropertyDescriptor>()
          .Where(p => p.IsBrowsable)
          .Select(p => new ItemData(sat, p))
          .OrderBy(item => item.Group).ThenBy(item => item.Name)
          .ToArray();
      }
    }

    private readonly Context ctx;
    private SatnogsDbSatellite Satellite = null!;

    public SatelliteDetailsPanel(Context ctx)
    {
      Log.Information("Creating SatelliteDetailsPanel");
      this.ctx = ctx;

      InitializeComponent();

      ctx.SatelliteDetailsPanel = this;

      // saved in pixels, same as the column widths
      if (ctx.Settings.Ui.PropertyGridLabelWidths.TryGetValue("SatelliteDetailsPanel", out int width))
        LabelColumn.Width = new(width / PixelsPerUnit);

      SetSatellite();
    }

    protected override void OnClosing()
    {
      Log.Information("Closing SatelliteDetailsPanel");
      ctx.SatelliteDetailsPanel = null;

      // a panel that was never on the screen has no width yet
      if (LabelColumn.ActualWidth > 0)
        ctx.Settings.Ui.PropertyGridLabelWidths["SatelliteDetailsPanel"] = (int)Math.Round(LabelColumn.ActualWidth * PixelsPerUnit);
    }

    private double PixelsPerUnit => VisualTreeHelper.GetDpi(this).DpiScaleX;

    public void SetSatellite(SatnogsDbSatellite? sat = null)
    {
      sat ??= ctx.SatelliteSelector.SelectedSatellite;
      sat.ComputeOrbitDetails();

      Satellite = sat;
      SatNameLabel.Text = sat.name;

      SatAkaLabel.Visibility = VisibleIf(sat.AllNames.Count > 1);
      SatAkaLabel.Text = $"a.k.a. {string.Join(", ", sat.AllNames.Where(s => s != sat.name))}";
      SatAkaLabel.ToolTip = SatAkaLabel.Text;

      ImageLabel.Visibility = VisibleIf(!string.IsNullOrEmpty(sat.image));
      WebsiteLabel.Visibility = VisibleIf(!string.IsNullOrEmpty(sat.website));

      ShowProperties();
    }

    private static Visibility VisibleIf(bool visible)
    {
      return visible ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowProperties()
    {
      var view = new ListCollectionView(ItemData.FromSatellite(Satellite));
      view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ItemData.Group)));
      Table.ItemsSource = view;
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
  }
}
