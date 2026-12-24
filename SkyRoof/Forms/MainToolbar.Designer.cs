namespace SkyRoof
{
  partial class MainToolbar
  {
    private System.ComponentModel.IContainer components = null;

    protected override void Dispose(bool disposing)
    {
      if (disposing && (components != null)) components.Dispose();
      base.Dispose(disposing);
    }

    #region Component Designer generated code

    private void InitializeComponent()
    {
      RotatorWidget = new RotatorWidget();
      panel7 = new Panel();
      GainWidget = new GainWidget();
      panel3 = new Panel();
      panel6 = new Panel();
      FrequencyWidget = new FrequencyWidget();
      panel1 = new Panel();
      SatellitePhotoWidget = new SatellitePhotoWidget();
      ClockPanel = new Panel();
      Clock = new VE3NEA.Clock.ClockWidget();
      panel2 = new Panel();
      panel5 = new Panel();
      SatellitePhotoSeparator = new Panel();
      SatelliteSelecionWidget = new SatelliteSelectorWidget();
      panel3.SuspendLayout();
      ClockPanel.SuspendLayout();
      SuspendLayout();
      // 
      // RotatorWidget
      // 
      RotatorWidget.BorderStyle = BorderStyle.FixedSingle;
      RotatorWidget.Dock = DockStyle.Left;
      RotatorWidget.Location = new Point(1342, 0);
      RotatorWidget.Name = "RotatorWidget";
      RotatorWidget.Size = new Size(210, 78);
      RotatorWidget.TabIndex = 8;
      // 
      // panel7
      // 
      panel7.Dock = DockStyle.Left;
      panel7.Location = new Point(1338, 0);
      panel7.Name = "panel7";
      panel7.Size = new Size(4, 78);
      panel7.TabIndex = 10;
      // 
      // GainWidget
      // 
      GainWidget.BorderStyle = BorderStyle.FixedSingle;
      GainWidget.Dock = DockStyle.Left;
      GainWidget.Location = new Point(1128, 0);
      GainWidget.Name = "GainWidget";
      GainWidget.Size = new Size(210, 78);
      GainWidget.TabIndex = 7;
      // 
      // panel3
      // 
      panel3.Controls.Add(panel6);
      panel3.Dock = DockStyle.Left;
      panel3.Location = new Point(1124, 0);
      panel3.Name = "panel3";
      panel3.Size = new Size(4, 78);
      panel3.TabIndex = 6;
      // 
      // panel6
      // 
      panel6.Dock = DockStyle.Left;
      panel6.Location = new Point(0, 0);
      panel6.Name = "panel6";
      panel6.Size = new Size(4, 78);
      panel6.TabIndex = 7;
      // 
      // FrequencyWidget
      // 
      FrequencyWidget.BorderStyle = BorderStyle.FixedSingle;
      FrequencyWidget.Dock = DockStyle.Left;
      FrequencyWidget.Location = new Point(442, 0);
      FrequencyWidget.Name = "FrequencyWidget";
      FrequencyWidget.Size = new Size(682, 78);
      FrequencyWidget.TabIndex = 3;
      // 
      // panel1
      // 
      panel1.Dock = DockStyle.Left;
      panel1.Location = new Point(438, 0);
      panel1.Name = "panel1";
      panel1.Size = new Size(4, 78);
      panel1.TabIndex = 4;
      // 
      // SatellitePhotoWidget
      // 
      SatellitePhotoWidget.BorderStyle = BorderStyle.FixedSingle;
      SatellitePhotoWidget.Dock = DockStyle.Left;
      SatellitePhotoWidget.Location = new Point(348, 0);
      SatellitePhotoWidget.Name = "SatellitePhotoWidget";
      SatellitePhotoWidget.Size = new Size(90, 78);
      SatellitePhotoWidget.TabIndex = 11;
      // 
      // ClockPanel
      // 
      ClockPanel.BorderStyle = BorderStyle.FixedSingle;
      ClockPanel.Controls.Add(Clock);
      ClockPanel.Dock = DockStyle.Right;
      ClockPanel.Location = new Point(1713, 0);
      ClockPanel.Name = "ClockPanel";
      ClockPanel.Padding = new Padding(3);
      ClockPanel.Size = new Size(117, 78);
      ClockPanel.TabIndex = 1;
      // 
      // Clock
      // 
      Clock.BackColor = Color.MidnightBlue;
      Clock.BorderStyle = BorderStyle.FixedSingle;
      Clock.Dock = DockStyle.Fill;
      Clock.Location = new Point(3, 3);
      Clock.Margin = new Padding(5);
      Clock.Name = "Clock";
      Clock.Size = new Size(109, 70);
      Clock.TabIndex = 1;
      Clock.UtcMode = true;
      // 
      // panel2
      // 
      panel2.Dock = DockStyle.Left;
      panel2.Location = new Point(0, 0);
      panel2.Name = "panel2";
      panel2.Size = new Size(4, 78);
      panel2.TabIndex = 5;
      // 
      // panel5
      // 
      panel5.Dock = DockStyle.Right;
      panel5.Location = new Point(1830, 0);
      panel5.Name = "panel5";
      panel5.Size = new Size(4, 78);
      panel5.TabIndex = 9;
      // 
      // SatellitePhotoSeparator
      // 
      SatellitePhotoSeparator.Dock = DockStyle.Left;
      SatellitePhotoSeparator.Location = new Point(344, 0);
      SatellitePhotoSeparator.Name = "SatellitePhotoSeparator";
      SatellitePhotoSeparator.Size = new Size(4, 78);
      SatellitePhotoSeparator.TabIndex = 12;
      // 
      // SatelliteSelecionWidget
      // 
      SatelliteSelecionWidget.BorderStyle = BorderStyle.FixedSingle;
      SatelliteSelecionWidget.Dock = DockStyle.Left;
      SatelliteSelecionWidget.Location = new Point(4, 0);
      SatelliteSelecionWidget.Name = "SatelliteSelecionWidget";
      SatelliteSelecionWidget.Size = new Size(340, 78);
      SatelliteSelecionWidget.TabIndex = 2;
      // 
      // MainToolbar
      // 
      Controls.Add(RotatorWidget);
      Controls.Add(panel7);
      Controls.Add(GainWidget);
      Controls.Add(panel3);
      Controls.Add(FrequencyWidget);
      Controls.Add(panel1);
      Controls.Add(SatellitePhotoWidget);
      Controls.Add(ClockPanel);
      Controls.Add(panel5);
      Controls.Add(SatellitePhotoSeparator);
      Controls.Add(SatelliteSelecionWidget);
      Controls.Add(panel2);
      AutoScaleDimensions = new SizeF(7F, 15F);
      AutoScaleMode = AutoScaleMode.Font;
      Name = "MainToolbar";
      Size = new Size(1834, 78);
      panel3.ResumeLayout(false);
      ClockPanel.ResumeLayout(false);
      ResumeLayout(false);
    }

    #endregion

    internal RotatorWidget RotatorWidget;
    internal Panel panel7;
    internal GainWidget GainWidget;
    internal Panel panel3;
    internal Panel panel6;
    public FrequencyWidget FrequencyWidget;
    internal Panel panel1;
    public SatellitePhotoWidget SatellitePhotoWidget;
    internal Panel ClockPanel;
    internal VE3NEA.Clock.ClockWidget Clock;
    internal Panel panel2;
    internal Panel panel5;
    internal Panel SatellitePhotoSeparator;
    public SatelliteSelectorWidget SatelliteSelecionWidget;
  }
}
