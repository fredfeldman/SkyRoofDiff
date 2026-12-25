using System.Drawing;
using FluentAssertions;
using SkyRoof;
using Xunit;

namespace VE3NEA.Dsp.Tests
{
  // there is another Bearing in VE3NEA
  using Bearing = SkyRoof.Bearing;

  public class TrellisTests
  {
    private static Bearing Deg(double az, double el) => new(az * Geo.RinD, el * Geo.RinD);

    private static RectangleF Limits(double minAz, double maxAz, double minEl, double maxEl) => new(
      (float)(minAz * Geo.RinD), (float)(minEl * Geo.RinD),
      (float)((maxAz - minAz) * Geo.RinD), (float)((maxEl - minEl) * Geo.RinD));

    // a pass from the south-west to the north-east, almost overhead
    private static List<Bearing> HighPass()
    {
      var path = new List<Bearing>();
      for (int i = -60; i <= 60; i++)
      {
        double x = i / 10d, y = 0.1;
        double az = Math.Atan2(y, x) + Math.PI / 4;
        path.Add(new Bearing(Trig.NormalizeTwoPi(az), Math.Atan2(1, Math.Sqrt(x * x + y * y))));
      }
      return path;
    }

    [Theory]
    [InlineData(0, 450, 0, 90)]
    [InlineData(-180, 180, 0, 180)]
    [InlineData(0, 180, 25, 60)]
    [InlineData(-90, 90, 40, 90)]
    public void Trellis_HasNoDuplicateNodes(double minAz, double maxAz, double minEl, double maxEl)
    {
      var trellis = new Trellis(HighPass(), Limits(minAz, maxAz, minEl, maxEl), 5);

      foreach (var state in trellis.States)
        state.Select(node => (node.Az, node.El)).Should().NotBeEmpty().And.OnlyHaveUniqueItems();
    }

    [Fact]
    public void Trellis_KeepsAllAzimuthsWithinLimits()
    {
      // with 450 degrees of rotation, azimuth 45 can also be reached as 405
      var nodes = new Trellis([Deg(45, 30)], Limits(0, 450, 0, 90), 5)[0];

      nodes.Select(node => Math.Round(node.AzDeg)).Should().BeEquivalentTo([45d, 405d]);
    }
  }
}
