namespace SkyRoof
{
  // The Modern Dark and Modern Light palettes of UILibrary, https://github.com/fredfeldman/UILibrary,
  // src/UILibrary.Wpf/Themes/*/Palette.xaml. UILibrary is a WPF library and SkyRoof is a WinForms
  // application, so the values are copied here rather than referenced.
  //
  // The first group has the UILibrary names. The second group has the names of the SystemColors members
  // and gives the palette color that plays the same role, so that UiColors.Window is a drop-in
  // replacement for SystemColors.Window.
  public static class UiColors
  {
    private static Color Pick(int light, int dark)
    {
      return Color.FromArgb(unchecked((int)0xFF000000) | (Theme.IsDark ? dark : light));
    }




    // ----------------------------------------------------------------------------------------------------
    //                                         UILibrary palette
    // ----------------------------------------------------------------------------------------------------
    // surfaces, back to front
    public static Color Page => Pick(0xF3F4F7, 0x15171B);
    public static Color Surface => Pick(0xFFFFFF, 0x1C1F24);
    public static Color SurfaceRaised => Pick(0xFFFFFF, 0x25292F);
    public static Color TableHeader => Pick(0xF1F3F6, 0x21252B);
    public static Color Desk => Pick(0xDCE0E6, 0x25292F);

    // lines
    public static Color BorderSubtle => Pick(0xE2E5EA, 0x2A2E35);
    public static Color Border => Pick(0xC9CED6, 0x3A3F48);
    public static Color BorderStrong => Pick(0x7C8593, 0x6A7280);

    // text
    public static Color Text => Pick(0x1B1E24, 0xE9EBEF);
    public static Color TextSecondary => Pick(0x474F5D, 0xB0B7C3);
    public static Color TextMuted => Pick(0x596170, 0x8D95A3);

    // interactive fills. Hover and Pressed are overlays drawn on top of any fill
    public static Color ButtonFill => Pick(0xE7EAEF, 0x2D323A);
    public static Color HoverOverlay => Theme.IsDark ? Color.FromArgb(0x12, Color.White) : Color.FromArgb(0x0F, Color.Black);
    public static Color PressedOverlay => Theme.IsDark ? Color.FromArgb(0x0A, Color.White) : Color.FromArgb(0x14, Color.Black);

    // accent
    public static Color Accent => Pick(0x2B74D9, 0x2B74D9);
    public static Color AccentText => Pick(0x1D5DB8, 0x7FB3FF);
    public static Color OnAccent => Color.White;

    // UILibrary has these two as translucent brushes. GDI controls need opaque colors, so they are
    // blended with the surface they are drawn on
    public static Color AccentSubtle => Blend(Accent, Surface, Theme.IsDark ? 0x33 : 0x26);
    public static Color Selected => Blend(Accent, Surface, Theme.IsDark ? 0x40 : 0x33);

    // status
    public static Color Success => Pick(0x15703F, 0x5CC792);




    // ----------------------------------------------------------------------------------------------------
    //                                       SystemColors counterparts
    // ----------------------------------------------------------------------------------------------------
    public static Color Control => Page;
    public static Color ControlText => Text;
    public static Color ControlLight => TableHeader;
    public static Color ControlDark => Border;
    public static Color ControlDarkDark => BorderStrong;
    public static Color Window => Surface;
    public static Color WindowText => Text;
    public static Color GrayText => TextMuted;
    public static Color Highlight => Selected;
    public static Color HighlightText => Text;

    // the palette color for a system color, or the color itself if it is not a system one
    public static Color FromSystem(Color color)
    {
      if (!color.IsSystemColor) return color;

      return color.ToKnownColor() switch
      {
        KnownColor.Control or KnownColor.ButtonFace or KnownColor.Menu or KnownColor.MenuBar => Control,
        KnownColor.ControlLight => ControlLight,
        KnownColor.ControlDark or KnownColor.ButtonShadow or KnownColor.WindowFrame => ControlDark,
        KnownColor.ControlDarkDark => ControlDarkDark,
        KnownColor.Window or KnownColor.ControlLightLight or KnownColor.ButtonHighlight => Window,
        KnownColor.ControlText or KnownColor.WindowText or KnownColor.MenuText or KnownColor.InfoText => Text,
        KnownColor.GrayText => GrayText,
        KnownColor.Highlight or KnownColor.MenuHighlight => Highlight,
        KnownColor.HighlightText => HighlightText,
        KnownColor.HotTrack => Accent,
        KnownColor.Info => SurfaceRaised,
        _ => color
      };
    }

    // alpha is the share of the top color, 0..255
    public static Color Blend(Color top, Color bottom, int alpha)
    {
      return Color.FromArgb(
        (top.R * alpha + bottom.R * (255 - alpha)) / 255,
        (top.G * alpha + bottom.G * (255 - alpha)) / 255,
        (top.B * alpha + bottom.B * (255 - alpha)) / 255);
    }
  }




  // ----------------------------------------------------------------------------------------------------
  //                                          brushes and pens
  // ----------------------------------------------------------------------------------------------------
  // The counterparts of SystemBrushes and SystemPens. Like those, they are cached, one set per thread,
  // and must not be disposed.
  public static class UiBrushes
  {
    [ThreadStatic] private static Dictionary<Color, SolidBrush>? cache;

    public static Brush Control => Get(UiColors.Control);
    public static Brush ControlText => Get(UiColors.ControlText);
    public static Brush ControlDark => Get(UiColors.ControlDark);
    public static Brush Window => Get(UiColors.Window);
    public static Brush WindowText => Get(UiColors.WindowText);
    public static Brush GrayText => Get(UiColors.GrayText);
    public static Brush Highlight => Get(UiColors.Highlight);
    public static Brush HighlightText => Get(UiColors.HighlightText);

    private static SolidBrush Get(Color color)
    {
      cache ??= new();
      if (!cache.TryGetValue(color, out var brush)) cache[color] = brush = new SolidBrush(color);
      return brush;
    }
  }

  public static class UiPens
  {
    [ThreadStatic] private static Dictionary<Color, Pen>? cache;

    public static Pen ControlText => Get(UiColors.ControlText);
    public static Pen WindowText => Get(UiColors.WindowText);
    public static Pen GrayText => Get(UiColors.GrayText);
    public static Pen Border => Get(UiColors.Border);

    private static Pen Get(Color color)
    {
      cache ??= new();
      if (!cache.TryGetValue(color, out var pen)) cache[color] = pen = new Pen(color);
      return pen;
    }
  }
}
