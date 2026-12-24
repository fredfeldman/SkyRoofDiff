namespace SkyRoof
{
  internal class TransmitterLabel
  {
    public SatellitePass Pass;
    public List<SatnogsDbTransmitter> Transmitters;
    internal readonly SatnogsDbTransmitter? Transponder;
    public long Frequency;

    public double x;
    public double? Span;
    public string Tooltip;

    public System.Windows.Rect Rect;
    internal double endX;


    public TransmitterLabel(SatellitePass pass, long freq)
    {
      Pass = pass;
      Frequency = freq;

      Transmitters = pass.Satellite.Transmitters.Where(tx => tx.downlink_low == freq).ToList();
      Tooltip = string
        .Join("\n", Transmitters.Select(tx => $"  - {tx.service}   {tx.type}   {tx.description}")
        .Distinct());

      Transponder = Transmitters.FirstOrDefault(t => t.downlink_high != null);
      Span = Transponder?.downlink_high - Transponder?.downlink_low;
    }
  }
}
