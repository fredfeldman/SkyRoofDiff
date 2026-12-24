using System.Runtime.InteropServices;
using VE3NEA;
using WeifenLuo.WinFormsUI.Docking;

namespace SkyRoof
{
  // Gives the standard WinForms controls the look of UILibrary. Every form and dock panel calls Apply()
  // right after InitializeComponent(). The designer files keep their SystemColors values: Apply() replaces
  // them with the palette colors and leaves the colors that carry a meaning of their own alone.
  public static class UiStyle
  {
    // must be called before any window is created
    public static void Initialize()
    {
      ToolStripManager.Renderer = new UiToolStripRenderer();
    }

    public static void Apply(Control control)
    {
      ApplyColors(control);

      switch (control)
      {
        // these manage their own child windows
        case DockPanel:
          return;

        case UpDownBase:
        case ComboBox:
          UiBorderPainter.Attach(control);
          return;

        case ToolStrip strip:
          // the status bar defaults to the system renderer
          strip.RenderMode = ToolStripRenderMode.ManagerRenderMode;
          return;

        case PropertyGrid grid:
          StylePropertyGrid(grid);
          return;

        case DataGridView grid:
          StyleDataGrid(grid);
          return;

        case Form form:
          StyleTitleBar(form);
          break;

        case Button:
        case CheckBox { Appearance: Appearance.Button }:
          UiButtonPainter.Attach((ButtonBase)control);
          break;

        case CheckBox:
        case RadioButton:
        case Label and not LinkLabel:
          if (Theme.IsDark) control.Paint += DisabledText_Paint;
          break;

        case GroupBox groupBox:
          groupBox.Paint += GroupBox_Paint;
          break;

        case LinkLabel link:
          link.LinkColor = link.VisitedLinkColor = UiColors.AccentText;
          link.ActiveLinkColor = UiColors.Accent;
          break;
      }

      if (UiBorderPainter.HasBorder(control)) UiBorderPainter.Attach(control);

      foreach (Control child in control.Controls) Apply(child);
      control.ControlAdded += Control_ControlAdded;
    }

    private static void Control_ControlAdded(object? sender, ControlEventArgs e)
    {
      // a dock panel applies the style in its constructor, and is re-parented when the user drags it
      if (e.Control is Form) return;

      // likewise a control that is moved between parents must not be subscribed twice
      e.Control!.ControlAdded -= Control_ControlAdded;
      Apply(e.Control);
    }




    // ----------------------------------------------------------------------------------------------------
    //                                               colors
    // ----------------------------------------------------------------------------------------------------
    // The parent is always processed before its children, so a child that inherits its colors already
    // reports palette ones here and keeps inheriting them
    private static void ApplyColors(Control control)
    {
      var backColor = control.BackColor;
      if (backColor.IsSystemColor && control is not DockPanel)
        // as a background, this color is the backdrop of an image
        control.BackColor = backColor.ToKnownColor() == KnownColor.ControlDarkDark
          ? UiColors.Desk : UiColors.FromSystem(backColor);

      var foreColor = control.ForeColor;
      if (foreColor.IsSystemColor) control.ForeColor = UiColors.FromSystem(foreColor);
    }

    private static void StylePropertyGrid(PropertyGrid grid)
    {
      grid.ViewBackColor = UiColors.Window;
      grid.ViewForeColor = UiColors.WindowText;
      grid.ViewBorderColor = UiColors.Border;
      // the grid paints the arrows in the category rows black in both themes
      grid.LineColor = Theme.IsDark ? UiColors.Border : UiColors.TableHeader;
      grid.CategoryForeColor = UiColors.Text;
      grid.CategorySplitterColor = UiColors.BorderSubtle;
      grid.HelpBackColor = UiColors.Control;
      grid.HelpForeColor = UiColors.TextSecondary;
      grid.HelpBorderColor = UiColors.Border;
      grid.CommandsBackColor = UiColors.Control;
      grid.CommandsForeColor = UiColors.ControlText;
      grid.SelectedItemWithFocusBackColor = UiColors.Selected;
      grid.SelectedItemWithFocusForeColor = UiColors.Text;
      grid.DisabledItemForeColor = UiColors.FromSystem(grid.DisabledItemForeColor);
    }

    private static void StyleDataGrid(DataGridView grid)
    {
      grid.EnableHeadersVisualStyles = false;
      grid.BorderStyle = BorderStyle.None;
      grid.BackgroundColor = UiColors.Control;
      grid.GridColor = UiColors.BorderSubtle;
      grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
      grid.RowHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;

      var cells = grid.DefaultCellStyle;
      cells.BackColor = UiColors.Window;
      cells.ForeColor = UiColors.WindowText;
      cells.SelectionBackColor = UiColors.Highlight;
      cells.SelectionForeColor = UiColors.HighlightText;

      foreach (var headers in new[] { grid.ColumnHeadersDefaultCellStyle, grid.RowHeadersDefaultCellStyle })
      {
        headers.BackColor = headers.SelectionBackColor = UiColors.TableHeader;
        headers.ForeColor = headers.SelectionForeColor = UiColors.TextSecondary;
      }
    }




    // ----------------------------------------------------------------------------------------------------
    //                                              title bar
    // ----------------------------------------------------------------------------------------------------
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    private const int DWMWA_CAPTION_COLOR = 35;
    private const int DWMWA_TEXT_COLOR = 36;

    private static void StyleTitleBar(Form form)
    {
      form.HandleCreated += (s, e) => SetTitleBarColors(form);
      if (form.IsHandleCreated) SetTitleBarColors(form);
    }

    private static void SetTitleBarColors(Form form)
    {
      if (!form.TopLevel) return;

      // Windows 10 returns an error code and keeps its own colors
      try
      {
        int caption = ColorTranslator.ToWin32(UiColors.Control);
        int text = ColorTranslator.ToWin32(UiColors.Text);
        DwmSetWindowAttribute(form.Handle, DWMWA_CAPTION_COLOR, ref caption, sizeof(int));
        DwmSetWindowAttribute(form.Handle, DWMWA_TEXT_COLOR, ref text, sizeof(int));
      }
      catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
      {
        // Wine
      }
    }




    // ----------------------------------------------------------------------------------------------------
    //                                            disabled text
    // ----------------------------------------------------------------------------------------------------
    // The framework makes the color of disabled text by darkening the background, which leaves it
    // unreadable on the dark surfaces
    private static void DisabledText_Paint(object? sender, PaintEventArgs e)
    {
      var control = (Control)sender!;
      if (control.Enabled || control.Text == "") return;

      var rect = control.ClientRectangle;
      var flags = TextFormatFlags.NoPadding | TextFormatFlags.HidePrefix | TextFormatFlags.WordBreak;

      if (control is Label label)
      {
        if (label.Image != null) return;
        flags |= UiDrawing.ToTextFormatFlags(label.TextAlign);
      }
      else
      {
        // keep the glyph, replace the text
        int glyph = control is CheckBox
          ? CheckBoxRenderer.GetGlyphSize(e.Graphics, System.Windows.Forms.VisualStyles.CheckBoxState.UncheckedNormal).Width
          : RadioButtonRenderer.GetGlyphSize(e.Graphics, System.Windows.Forms.VisualStyles.RadioButtonState.UncheckedNormal).Width;
        if (((control as CheckBox)?.CheckAlign ?? ((RadioButton)control).CheckAlign) != ContentAlignment.MiddleLeft) return;
        int offset = glyph + control.LogicalToDeviceUnits(3);
        rect = new Rectangle(offset, 0, rect.Width - offset, rect.Height);
        flags |= TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
      }

      var backColor = UiDrawing.SolidBackColor(control);
      using var backBrush = new SolidBrush(backColor);
      e.Graphics.FillRectangle(backBrush, rect);
      TextRenderer.DrawText(e.Graphics, control.Text, control.Font, rect, UiColors.Blend(UiColors.Text, backColor, 102), flags);
    }




    // ----------------------------------------------------------------------------------------------------
    //                                              group box
    // ----------------------------------------------------------------------------------------------------
    private static void GroupBox_Paint(object? sender, PaintEventArgs e)
    {
      var box = (GroupBox)sender!;
      var g = e.Graphics;
      const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.HidePrefix;

      // replaces what the control has just painted
      g.Clear(UiDrawing.SolidBackColor(box));

      int radius = box.LogicalToDeviceUnits(UiDrawing.CornerRadius);
      var textSize = TextRenderer.MeasureText(g, box.Text, box.Font, box.Size, flags);
      int top = box.Font.Height / 2;
      var frame = new Rectangle(0, top, box.Width - 1, box.Height - top - 1);
      UiDrawing.DrawRoundedRectangle(g, frame, radius, null, UiColors.Border);

      if (box.Text == "") return;
      var textRect = new Rectangle(new Point(box.LogicalToDeviceUnits(9), 0), textSize);
      using var backBrush = new SolidBrush(UiDrawing.SolidBackColor(box));
      g.FillRectangle(backBrush, Rectangle.Inflate(textRect, 3, 0));
      TextRenderer.DrawText(g, box.Text, box.Font, textRect, UiColors.TextSecondary, flags);
    }
  }
}
