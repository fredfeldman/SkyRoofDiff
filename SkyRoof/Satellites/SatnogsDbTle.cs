namespace SkyRoof
{
  public class SatnogsDbTle
  {
    public string tle0 { get; set; } = null!;
    public string tle1 { get; set; } = null!;
    public string tle2 { get; set; } = null!;
    public string tle_source { get; set; } = null!;
    public string sat_id { get; set; } = null!;
    public int? norad_cat_id { get; set; }
    public DateTime updated { get; set; }
  }


  public class SatnogsDbTleList : List<SatnogsDbTle> { }
}
