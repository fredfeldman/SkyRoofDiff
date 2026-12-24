using VE3NEA;

namespace SkyRoof
{
  internal partial class PathOptimizerForm : DialogWindow
  {
    private const double ROTATION_SPEED = 6.0; // degrees per second

    public class PointData(Bearing? bearing)
    {
      public string Text { get; } = bearing == null ? "" : $"Az: {bearing.AzDeg:F0}°, El: {bearing.ElDeg:F0}°";
      public bool IsFlipped { get; } = bearing?.ElDeg > 90;
      public bool IsOverlap { get; } = bearing?.AzDeg > 360;
    }

    public class ItemData : TableItem
    {
      public required PointData Current { get; init; }
      public required string Rotation { get; init; }
      public required PointData First { get; init; }
      public required PointData Last { get; init; }
      public required bool IsBest { get; init; }

      public override string GetToolTipText() => "";
    }

    public PathOptimizerForm()
    {
      // Close form when Escape key is pressed
      ClosesOnEscape = true;
      InitializeComponent();

      // the rows are not selected
      Table.SelectionChanged += (s, e) => Dispatcher.BeginInvoke(Table.UnselectAll);
    }

    internal void UpdateContents(OptimizedRotationPath? path)
    {
      Table.ItemsSource = null;

      if (path?.Optimizer?.BestPaths == null)
      {
        Title = "Optimized Rotator Paths";
        return;
      }
      Title = $"Optimized Rotator Paths for {path.Satellite!.name}";

      var currentDirection = path.Optimizer.CurrentDirection;
      var bestPaths = path.Optimizer.BestPaths.Where(p => p.Count > 0);
      if (currentDirection != null) bestPaths = bestPaths.OrderBy(path => currentDirection.RotationTime(path[0]));

      Table.ItemsSource = bestPaths.Select((p, i) =>
      {
        double rotationTime = currentDirection != null ? currentDirection.RotationTime(p[0]) : 0;

        return new ItemData
        {
          Current = new(currentDirection),
          Rotation = $"{Trig.DinR * rotationTime / ROTATION_SPEED:F0} s",
          First = new(p[0]),
          Last = new(p[^1]),
          IsBest = i == 0,
        };
      }).ToArray();
    }
  }
}
