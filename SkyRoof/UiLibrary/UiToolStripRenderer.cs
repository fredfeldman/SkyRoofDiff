namespace SkyRoof
{
  // menus, context menus and the status bar in the look of UILibrary, Themes/Controls/Menus.xaml
  internal class UiToolStripRenderer : ToolStripProfessionalRenderer
  {
    public UiToolStripRenderer() : base(new UiColorTable())
    {
      RoundedEdges = false;
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
      if (e.ToolStrip is ToolStripDropDown) base.OnRenderToolStripBorder(e);
      else if (e.ToolStrip is StatusStrip) e.Graphics.DrawLine(UiPens.Border, 0, 0, e.ToolStrip.Width, 0);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
      if (!e.Item.Enabled || !(e.Item.Selected || e.Item.Pressed)) return;

      var strip = e.ToolStrip;
      int inset = strip?.LogicalToDeviceUnits(2) ?? 2;
      int radius = strip?.LogicalToDeviceUnits(4) ?? 4;
      var rect = new Rectangle(inset, 1, e.Item.Width - 2 * inset - 1, e.Item.Height - 3);
      UiDrawing.DrawRoundedRectangle(e.Graphics, rect, radius, UiColors.HoverOverlay, null);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
      if (e.Item.Enabled)
      {
        // the color of the item, not of the event: the base class puts the highlight color in the latter
        e.TextColor = UiColors.FromSystem(e.Item.ForeColor);
        base.OnRenderItemText(e);
        return;
      }

      // the base class has no way to change the color of a disabled item
      var color = UiColors.Blend(UiColors.Text, UiColors.SurfaceRaised, 102);
      TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, e.TextRectangle, color, e.TextFormat);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
      e.ArrowColor = UiColors.TextSecondary;
      base.OnRenderArrow(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
      // the item has its own image, only mark it as checked
      if (e.Item.Image != null)
      {
        UiDrawing.DrawRoundedRectangle(e.Graphics, Rectangle.Inflate(e.ImageRectangle, 2, 2), 3, null, UiColors.Accent);
        return;
      }

      var rect = e.ImageRectangle;
      float unit = rect.Width / 16f;
      var oldMode = e.Graphics.SmoothingMode;
      e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

      using var pen = new Pen(UiColors.AccentText, 1.6f * unit);
      e.Graphics.DrawLines(pen, new PointF[]
      {
        new(rect.Left + 3 * unit, rect.Top + 8 * unit),
        new(rect.Left + 6.5f * unit, rect.Top + 11.5f * unit),
        new(rect.Left + 13 * unit, rect.Top + 4.5f * unit)
      });

      e.Graphics.SmoothingMode = oldMode;
    }




    // ----------------------------------------------------------------------------------------------------
    //                                               colors
    // ----------------------------------------------------------------------------------------------------
    private class UiColorTable : ProfessionalColorTable
    {
      private static Color Hover => UiColors.Blend(UiColors.HoverOverlay, UiColors.Control, UiColors.HoverOverlay.A);

      public UiColorTable()
      {
        UseSystemColors = false;
      }

      public override Color MenuStripGradientBegin => UiColors.Control;
      public override Color MenuStripGradientEnd => UiColors.Control;
      public override Color StatusStripGradientBegin => UiColors.Control;
      public override Color StatusStripGradientEnd => UiColors.Control;
      public override Color ToolStripGradientBegin => UiColors.Control;
      public override Color ToolStripGradientMiddle => UiColors.Control;
      public override Color ToolStripGradientEnd => UiColors.Control;
      public override Color ToolStripPanelGradientBegin => UiColors.Control;
      public override Color ToolStripPanelGradientEnd => UiColors.Control;
      public override Color ToolStripBorder => UiColors.Control;

      public override Color ToolStripDropDownBackground => UiColors.SurfaceRaised;
      public override Color ImageMarginGradientBegin => UiColors.SurfaceRaised;
      public override Color ImageMarginGradientMiddle => UiColors.SurfaceRaised;
      public override Color ImageMarginGradientEnd => UiColors.SurfaceRaised;
      public override Color MenuBorder => UiColors.Border;
      public override Color SeparatorDark => UiColors.Border;
      public override Color SeparatorLight => Color.Transparent;

      public override Color ButtonSelectedGradientBegin => Hover;
      public override Color ButtonSelectedGradientMiddle => Hover;
      public override Color ButtonSelectedGradientEnd => Hover;
      public override Color ButtonSelectedBorder => UiColors.Border;
      public override Color ButtonPressedGradientBegin => UiColors.SurfaceRaised;
      public override Color ButtonPressedGradientMiddle => UiColors.SurfaceRaised;
      public override Color ButtonPressedGradientEnd => UiColors.SurfaceRaised;
      public override Color ButtonPressedBorder => UiColors.Border;

      public override Color GripDark => UiColors.BorderStrong;
      public override Color GripLight => Color.Transparent;
    }
  }
}
