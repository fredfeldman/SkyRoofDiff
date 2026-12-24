using System.Drawing.Drawing2D;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace SkyRoof
{
  internal static class UiDrawing
  {
    // Ui.CornerRadius in the UILibrary palette
    public const int CornerRadius = 5;

    public static void DrawRoundedRectangle(Graphics g, Rectangle rect, int radius, Color? fill, Color? border)
    {
      if (rect.Width <= 0 || rect.Height <= 0) return;

      int diameter = Math.Min(2 * radius, Math.Min(rect.Width, rect.Height));
      using var path = new GraphicsPath();
      if (diameter < 2) path.AddRectangle(rect);
      else
      {
        path.AddArc(rect.Left, rect.Top, diameter, diameter, 180, 90);
        path.AddArc(rect.Right - diameter, rect.Top, diameter, diameter, 270, 90);
        path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rect.Left, rect.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
      }

      var oldMode = g.SmoothingMode;
      g.SmoothingMode = SmoothingMode.AntiAlias;

      if (fill != null)
      {
        using var brush = new SolidBrush(fill.Value);
        g.FillPath(brush, path);
      }

      if (border != null)
      {
        using var pen = new Pen(border.Value);
        g.DrawPath(pen, path);
      }

      g.SmoothingMode = oldMode;
    }

    public static TextFormatFlags ToTextFormatFlags(ContentAlignment alignment)
    {
      var flags = alignment switch
      {
        ContentAlignment.TopLeft or ContentAlignment.MiddleLeft or ContentAlignment.BottomLeft => TextFormatFlags.Left,
        ContentAlignment.TopRight or ContentAlignment.MiddleRight or ContentAlignment.BottomRight => TextFormatFlags.Right,
        _ => TextFormatFlags.HorizontalCenter
      };

      return flags | alignment switch
      {
        ContentAlignment.TopLeft or ContentAlignment.TopCenter or ContentAlignment.TopRight => TextFormatFlags.Top,
        ContentAlignment.BottomLeft or ContentAlignment.BottomCenter or ContentAlignment.BottomRight => TextFormatFlags.Bottom,
        _ => TextFormatFlags.VerticalCenter
      };
    }

    // the color that is actually seen behind a control that may be transparent
    public static Color SolidBackColor(Control? control)
    {
      while (control != null && control.BackColor.A < 255) control = control.Parent;
      return control?.BackColor ?? UiColors.Control;
    }
  }




  // ----------------------------------------------------------------------------------------------------
  //                                               buttons
  // ----------------------------------------------------------------------------------------------------
  // Paints the Ui.Button, Ui.Button.Primary and ToggleButton styles of UILibrary over what the button
  // itself has painted. The button is double buffered, so the original look is never seen.
  internal class UiButtonPainter
  {
    private static readonly ConditionalWeakTable<ButtonBase, UiButtonPainter> Painters = new();

    private readonly ButtonBase Button;
    private bool Hovered, Pressed, KeyboardFocus;

    public static void Attach(ButtonBase button)
    {
      if (!Painters.TryGetValue(button, out _)) Painters.Add(button, new(button));
    }

    private UiButtonPainter(ButtonBase button)
    {
      Button = button;

      // in the dark theme, a Standard button is painted after the Paint event, over this painter
      button.FlatStyle = FlatStyle.Flat;

      button.MouseEnter += (s, e) => SetState(ref Hovered, true);
      button.MouseLeave += (s, e) => SetState(ref Hovered, false);
      button.MouseDown += (s, e) => SetState(ref Pressed, e.Button == MouseButtons.Left);
      button.MouseUp += (s, e) => SetState(ref Pressed, false);

      // the focus frame is only for those who came here with the keyboard
      button.GotFocus += (s, e) => SetState(ref KeyboardFocus, Control.MouseButtons == MouseButtons.None);
      button.LostFocus += (s, e) => SetState(ref KeyboardFocus, false);

      button.Paint += Paint;
    }

    private void SetState(ref bool field, bool value)
    {
      field = value;
      Button.Invalidate();
    }

    private void Paint(object? sender, PaintEventArgs e)
    {
      var g = e.Graphics;
      var surface = UiDrawing.SolidBackColor(Button.Parent);
      bool primary = IsPrimary();
      bool isChecked = Button is CheckBox { Checked: true };

      Color fill, border, text;
      if (HasOwnBackColor(surface))
      {
        fill = Button.BackColor;
        border = UiColors.Blend(Color.Black, fill, 50);
        // the caption must be readable on a fill that is the same in both themes
        text = Button.ForeColor != UiColors.Text ? Button.ForeColor
          : fill.GetBrightness() > 0.5f ? Color.Black : Color.White;
      }
      else if (primary)
      {
        fill = border = UiColors.Accent;
        text = UiColors.OnAccent;
      }
      else if (isChecked)
      {
        fill = UiColors.AccentSubtle;
        border = UiColors.Accent;
        text = UiColors.AccentText;
      }
      else
      {
        fill = UiColors.ButtonFill;
        border = UiColors.Border;
        text = Button.ForeColor;
      }

      if (Button.Enabled && Hovered) fill = Overlay(UiColors.HoverOverlay, fill);
      if (Button.Enabled && Pressed) fill = Overlay(UiColors.PressedOverlay, fill);
      if (Button.Enabled && KeyboardFocus) border = primary ? UiColors.Text : UiColors.Accent;

      if (!Button.Enabled)
      {
        // opacity 0.4 in UILibrary
        fill = UiColors.Blend(fill, surface, 102);
        border = UiColors.Blend(border, surface, 102);
        text = UiColors.Blend(text, surface, 102);
      }

      g.Clear(surface);
      var rect = new Rectangle(0, 0, Button.Width - 1, Button.Height - 1);
      UiDrawing.DrawRoundedRectangle(g, rect, Button.LogicalToDeviceUnits(UiDrawing.CornerRadius), fill, border);

      if (Button.Image != null) DrawImage(g, Button.Image, fill);
      if (!string.IsNullOrEmpty(Button.Text)) DrawText(g, text);
    }

    private bool IsPrimary()
    {
      return Button is Button button && Button.FindForm()?.AcceptButton == button;
    }

    // true if the application marks a state of the button with a color, e.g. recording or transmitting
    private bool HasOwnBackColor(Color surface)
    {
      var color = Button.BackColor;
      return color.A == 255 && !color.IsSystemColor && color.ToArgb() != surface.ToArgb()
        && color.ToArgb() != UiColors.Control.ToArgb();
    }

    private static Color Overlay(Color overlay, Color fill)
    {
      return UiColors.Blend(overlay, fill, overlay.A);
    }

    private void DrawImage(Graphics g, Image image, Color fill)
    {
      int x = (Button.Width - image.Width) / 2;
      int y = (Button.Height - image.Height) / 2;

      if (Button.Enabled) g.DrawImage(image, x, y, image.Width, image.Height);
      else ControlPaint.DrawImageDisabled(g, image, x, y, fill);
    }

    private void DrawText(Graphics g, Color color)
    {
      var flags = TextFormatFlags.NoPadding | UiDrawing.ToTextFormatFlags(Button.TextAlign);
      flags |= Button.UseMnemonic ? TextFormatFlags.HidePrefix : TextFormatFlags.NoPrefix;

      // some buttons are just wide enough for a one-character glyph
      int margin = Button.Width < 40 ? 0 : 6;
      var rect = Rectangle.Inflate(Button.ClientRectangle, -margin, 0);
      flags |= TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
      TextRenderer.DrawText(g, Button.Text, Button.Font, rect, color, flags);
    }
  }




  // ----------------------------------------------------------------------------------------------------
  //                                               borders
  // ----------------------------------------------------------------------------------------------------
  // Repaints the border that Windows draws around lists, text boxes and bordered panels, in the
  // UILibrary border color, or in the accent color around the text box being edited
  internal class UiBorderPainter : NativeWindow
  {
    private static readonly ConditionalWeakTable<Control, UiBorderPainter> Painters = new();

    private const int WM_SETFOCUS = 0x07;
    private const int WM_KILLFOCUS = 0x08;
    private const int WM_PAINT = 0x0F;
    private const int WM_NCPAINT = 0x85;
    private const int WM_MOUSELEAVE = 0x2A3;

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindowDC(IntPtr hWnd);
    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    private readonly Control Control;

    public static bool HasBorder(Control control)
    {
      return GetBorderStyle(control) != BorderStyle.None;
    }

    public static void Attach(Control control)
    {
      if (!Painters.TryGetValue(control, out _)) Painters.Add(control, new(control));
    }

    private UiBorderPainter(Control control)
    {
      Control = control;
      control.HandleCreated += (s, e) => AssignHandle(control.Handle);
      control.HandleDestroyed += (s, e) => ReleaseHandle();
      if (control.IsHandleCreated) AssignHandle(control.Handle);
    }

    private static BorderStyle GetBorderStyle(Control control)
    {
      return control switch
      {
        TextBoxBase textBox => textBox.BorderStyle,
        ListView listView => listView.BorderStyle,
        TreeView treeView => treeView.BorderStyle,
        ListBox listBox => listBox.BorderStyle,
        Panel panel => panel.BorderStyle,
        UserControl userControl => userControl.BorderStyle,
        ComboBox => BorderStyle.FixedSingle,
        UpDownBase { BorderStyle: not BorderStyle.None } => BorderStyle.FixedSingle,
        _ => BorderStyle.None
      };
    }

    protected override void WndProc(ref Message m)
    {
      base.WndProc(ref m);

      // these paint their border in the client area
      if (Control is ComboBox or UpDownBase && m.Msg == WM_PAINT) PaintBorder();
      else if (m.Msg is WM_NCPAINT or WM_SETFOCUS or WM_KILLFOCUS or WM_MOUSELEAVE) PaintBorder();
    }

    private void PaintBorder()
    {
      var style = GetBorderStyle(Control);
      if (style == BorderStyle.None || Handle == IntPtr.Zero) return;

      IntPtr hdc = GetWindowDC(Handle);
      if (hdc == IntPtr.Zero) return;

      try
      {
        using var g = Graphics.FromHdc(hdc);
        bool editing = Control is TextBoxBase or ComboBox or UpDownBase && Control.ContainsFocus;
        var rect = new Rectangle(0, 0, Control.Width - 1, Control.Height - 1);

        using var pen = new Pen(editing ? UiColors.Accent : UiColors.Border);
        g.DrawRectangle(pen, rect);

        // the 3D border is two pixels wide
        if (style != BorderStyle.Fixed3D) return;
        using var innerPen = new Pen(UiDrawing.SolidBackColor(Control));
        g.DrawRectangle(innerPen, Rectangle.Inflate(rect, -1, -1));
      }
      finally
      {
        ReleaseDC(Handle, hdc);
      }
    }
  }
}
