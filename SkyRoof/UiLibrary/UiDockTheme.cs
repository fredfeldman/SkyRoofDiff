using WeifenLuo.WinFormsUI.Docking;
using WeifenLuo.WinFormsUI.ThemeVS2012;

namespace SkyRoof
{
  // The VS2015 themes of DockPanelSuite with the UILibrary colors
  internal class UiDockDarkTheme : VS2015DarkTheme
  {
    public UiDockDarkTheme()
    {
      UiDockPalette.Apply(ColorPalette);
      // the glyphs are made of the palette colors when the service is created
      ImageService = new ImageService(this);
    }
  }

  internal class UiDockLightTheme : VS2015LightTheme
  {
    public UiDockLightTheme()
    {
      UiDockPalette.Apply(ColorPalette);
      ImageService = new ImageService(this);
    }
  }

  internal static class UiDockPalette
  {
    public static void Apply(DockPanelColorPalette palette)
    {
      var hover = UiColors.Blend(UiColors.HoverOverlay, UiColors.Surface, UiColors.HoverOverlay.A);
      var buttonHover = UiColors.ButtonFill;

      palette.MainWindowActive.Background = UiColors.Control;
      palette.ToolWindowBorder = UiColors.BorderSubtle;
      palette.ToolWindowSeparator = UiColors.BorderSubtle;

      // panel captions
      var activeCaption = palette.ToolWindowCaptionActive;
      activeCaption.Background = UiColors.AccentSubtle;
      activeCaption.Text = UiColors.AccentText;
      activeCaption.Button = UiColors.AccentText;
      activeCaption.Grip = UiColors.AccentSubtle;

      var inactiveCaption = palette.ToolWindowCaptionInactive;
      inactiveCaption.Background = UiColors.Surface;
      inactiveCaption.Text = UiColors.TextSecondary;
      inactiveCaption.Button = UiColors.TextSecondary;
      inactiveCaption.Grip = UiColors.Surface;

      foreach (var button in new[] { palette.ToolWindowCaptionButtonActiveHovered,
        palette.ToolWindowCaptionButtonInactiveHovered, palette.ToolWindowCaptionButtonPressed })
      {
        button.Background = button.Border = buttonHover;
        button.Glyph = UiColors.Text;
      }

      // tabs of the panels that share a place
      foreach (var tab in new[] { palette.ToolWindowTabSelectedActive, palette.ToolWindowTabSelectedInactive })
      {
        tab.Background = UiColors.Surface;
        tab.Text = UiColors.AccentText;
      }
      palette.ToolWindowTabUnselected.Background = UiColors.Control;
      palette.ToolWindowTabUnselected.Text = UiColors.TextSecondary;
      palette.ToolWindowTabUnselectedHovered.Background = hover;
      palette.ToolWindowTabUnselectedHovered.Text = UiColors.Text;

      // document tabs
      palette.TabSelectedActive.Background = UiColors.AccentSubtle;
      palette.TabSelectedActive.Text = UiColors.AccentText;
      palette.TabSelectedActive.Button = UiColors.AccentText;
      palette.TabSelectedInactive.Background = UiColors.Surface;
      palette.TabSelectedInactive.Text = UiColors.Text;
      palette.TabSelectedInactive.Button = UiColors.TextSecondary;
      palette.TabUnselected.Background = UiColors.Control;
      palette.TabUnselected.Text = UiColors.TextSecondary;
      palette.TabUnselectedHovered.Background = hover;
      palette.TabUnselectedHovered.Text = UiColors.Text;
      palette.TabUnselectedHovered.Button = UiColors.TextSecondary;

      foreach (var button in new[] { palette.TabButtonSelectedActiveHovered, palette.TabButtonSelectedActivePressed,
        palette.TabButtonSelectedInactiveHovered, palette.TabButtonSelectedInactivePressed,
        palette.TabButtonUnselectedTabHoveredButtonHovered, palette.TabButtonUnselectedTabHoveredButtonPressed })
      {
        button.Background = button.Border = buttonHover;
        button.Glyph = UiColors.Text;
      }

      palette.OverflowButtonDefault.Glyph = UiColors.TextSecondary;
      foreach (var button in new[] { palette.OverflowButtonHovered, palette.OverflowButtonPressed })
      {
        button.Background = button.Border = buttonHover;
        button.Glyph = UiColors.Text;
      }

      // panels collapsed to the edge
      palette.AutoHideStripDefault.Background = UiColors.Control;
      palette.AutoHideStripDefault.Border = UiColors.Border;
      palette.AutoHideStripDefault.Text = UiColors.TextSecondary;
      palette.AutoHideStripHovered.Background = UiColors.Control;
      palette.AutoHideStripHovered.Border = UiColors.Accent;
      palette.AutoHideStripHovered.Text = UiColors.AccentText;

      // the arrows shown while a panel is dragged
      var target = palette.DockTarget;
      target.Background = target.ButtonBackground = target.GlyphBackground = UiColors.SurfaceRaised;
      target.Border = target.ButtonBorder = UiColors.Border;
      target.GlyphArrow = UiColors.Text;
      target.GlyphBorder = UiColors.Accent;
    }
  }
}
