using System.Text;
using SharpGL.VertexBuffers;
using SharpGL;
using SharpGL.Shaders;
using VE3NEA;
using System.Drawing.Imaging;

namespace SkyRoof
{
  // The map of the Earth in the azimuthal projection, with the satellite and the coverage area of a pass on it.
  // The caller sets the fields and calls InvalidateVisual
  public class EarthControl : OpenglView
  {
    private ShaderProgram ShaderProgram;
    private VertexBufferArray VertexBufferArray = null!;
    private uint[] TextureIds = new uint[1];
    private int VertexCount;
    private SpriteRenderer SpriteRenderer;
    private Sprite SatelliteSprite, HomeSprite, NorthSprite, SouthSprite;
    private PolylineRenderer PolylineRenderer;

    public GeoPoint Home, Center, SatGeoPoint;
    public double SatFootprint = Math.PI;
    public double DimmingRadius = Math.PI;
    public double Azimuth;
    public double Zoom = 1;
    public float Brightness = Theme.EarthMapBrightness; // the fragment shader scales the map by this
    public bool SatelliteVisible, PolygonVisible;
    public List<GeoPoint>? CoveragePolygon;
    private readonly Color PolygonColor = Color.FromArgb(230, 0, 110, 255);

    private Size PixelSize => new(PixelWidth, PixelHeight);

    protected override void OnRenderSizeChanged(System.Windows.SizeChangedInfo sizeInfo)
    {
      base.OnRenderSizeChanged(sizeInfo);
      ValidateZoom();
    }

    protected override void OnMouseWheel(System.Windows.Input.MouseWheelEventArgs e)
    {
      Zoom *= 1 + e.Delta / 1200f;
      ValidateZoom();
      InvalidateVisual();
      e.Handled = true;
    }

    private void ValidateZoom()
    {
      var diam = Math.Min(PixelWidth, PixelHeight);
      if (diam > 0) Zoom = Math.Max(1f, Math.Min(25000 / diam, Zoom));
    }

    public void ZoomToFootprint()
    {
      Zoom = 0.9 * Math.PI / SatFootprint;
      InvalidateVisual();
    }

    // set the zoom so that every polygon vertex fits within the rectangular panel.
    // the projection scales linearly with Zoom, so we project at Zoom = 1 and fit the
    // x and y extents independently against the [-1, 1] clip space.
    public void ZoomToFitPolygon()
    {
      if (CoveragePolygon == null || CoveragePolygon.Count == 0) return;

      var size = PixelSize;
      if (size.Width == 0 || size.Height == 0) return;
      double diam = Math.Min(size.Width, size.Height);

      double maxX = 0, maxY = 0;
      foreach (var g in CoveragePolygon)
      {
        var path = g - Center;
        double ro = path.DistanceRad / Math.PI;
        double phi = Geo.HalfPi - path.AzimuthRad;
        double x = Math.Abs(ro * Math.Cos(phi) * diam / size.Width);
        double y = Math.Abs(ro * Math.Sin(phi) * diam / size.Height);
        if (x > maxX) maxX = x;
        if (y > maxY) maxY = y;
      }

      double maxXY = Math.Max(maxX, maxY);
      if (maxXY > 1e-6) Zoom = 0.9 / maxXY;
      InvalidateVisual();
    }




    //----------------------------------------------------------------------------------------------
    //                                 init opengl objects
    //----------------------------------------------------------------------------------------------
    public EarthControl()
    {
      CheckError(false);

      SpriteRenderer = new(gl);
      CheckError(false);
      PolylineRenderer = new(gl);
      CheckError(false);
      SatelliteSprite = new Sprite(gl, Properties.Resources.satellite);
      HomeSprite = new Sprite(gl, Properties.Resources.ant);
      NorthSprite = new Sprite(gl, Properties.Resources.N);
      SouthSprite = new Sprite(gl, Properties.Resources.S);

      gl.Disable(OpenGL.GL_DEPTH_TEST);
      CheckError();

      LoadShaders();
      CreateVba();
      LoadTexture();

      gl.Uniform1(ShaderProgram!.GetUniformLocation(gl, "worldMapTexture"), 0);
      CheckError();
    }


    private void LoadShaders()
    {
      ShaderProgram = new ShaderProgram();
      CheckError();

      ShaderProgram.Create(gl,
        Encoding.ASCII.GetString(Properties.Resources.EarthVertexShader),
        Encoding.ASCII.GetString(Properties.Resources.EarthFragmentShader),
        null);
      CheckError();

      ShaderProgram.AssertValid(gl);
      CheckError();

      ShaderProgram.Bind(gl);
      CheckError();
    }


    private const int PHI_STEPS = 192;
    private const int RO_STEPS = 96;
    private const float TwoPi = (float)(2 * Math.PI);

    private void CreateVba()
    {
      CheckError(false);

      VertexBufferArray = new VertexBufferArray();
      CheckError();
      VertexBufferArray.Create(gl);
      CheckError();
      VertexBufferArray.Bind(gl);
      CheckError();

      // generate a grid of polar coordinates
      VertexCount = RO_STEPS * (PHI_STEPS + 1) * 2;
      var data = new float[VertexCount * 2];
      int idx = 0;

      for (int ro = 0; ro < RO_STEPS; ro++)
        for (int phi = 0; phi <= PHI_STEPS; phi++)
        {
          data[idx++] = ro / (float)RO_STEPS;
          data[idx++] = phi * TwoPi / PHI_STEPS;
          data[idx++] = (ro + 1) / (float)RO_STEPS;
          data[idx++] = phi * TwoPi / PHI_STEPS;
        }

      var dataBuffer = new VertexBuffer();
      CheckError();
      dataBuffer.Create(gl);
      CheckError();
      dataBuffer.Bind(gl);
      CheckError();
      dataBuffer.SetData(gl, 0, data, false, 2);
      CheckError();

      VertexBufferArray.Unbind(gl);
      CheckError();
    }

    private void LoadTexture()
    {
      CheckError(false);

      gl.GenTextures(1, TextureIds);
      CheckError();

      gl.BindTexture(OpenGL.GL_TEXTURE_2D, TextureIds[0]);
      CheckError(false); // produces false positives

      gl.TexParameter(OpenGL.GL_TEXTURE_2D, OpenGL.GL_TEXTURE_MIN_FILTER, OpenGL.GL_LINEAR);    // shrink
      gl.TexParameter(OpenGL.GL_TEXTURE_2D, OpenGL.GL_TEXTURE_MAG_FILTER, OpenGL.GL_LINEAR);    // stretch
      gl.TexParameter(OpenGL.GL_TEXTURE_2D, OpenGL.GL_TEXTURE_WRAP_T, OpenGL.GL_CLAMP_TO_EDGE); // lat
      gl.TexParameter(OpenGL.GL_TEXTURE_2D, OpenGL.GL_TEXTURE_WRAP_S, OpenGL.GL_REPEAT);        // lon


      //using (Bitmap bitmap = new Bitmap(@"C:\Users\Alex\Desktop\sat\maps\worldMapTexture.bmp"))
      //using (Bitmap bitmap = new Bitmap(Properties.Resources.NaturalEarth))
      //using (Bitmap bitmap = new Bitmap(Properties.Resources.dxcc))
      using (Bitmap bitmap = Utils.BitmapFromBytes(Properties.Resources.dxcc))
      {
        BitmapData data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height),
          ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);

        gl.TexImage2D(OpenGL.GL_TEXTURE_2D, 0, OpenGL.GL_RGB, bitmap.Width, bitmap.Height, 0,
          OpenGL.GL_BGR, OpenGL.GL_UNSIGNED_BYTE, data.Scan0);

        bitmap.UnlockBits(data);
      }
      CheckError();
    }




    //----------------------------------------------------------------------------------------------
    //                                        draw
    //----------------------------------------------------------------------------------------------
    protected override void DrawScene()
    {
      CheckError(false);

      ShaderProgram.Bind(gl);
      CheckError();

      gl.ActiveTexture(OpenGL.GL_TEXTURE0);
      CheckError();
      gl.BindTexture(OpenGL.GL_TEXTURE_2D, TextureIds[0]);
      CheckError();

      VertexBufferArray.Bind(gl);
      CheckError();

      ShaderProgram.SetUniform1(gl, "in_homeLat", (float)Center.LatitudeRad);
      CheckError();
      ShaderProgram.SetUniform1(gl, "in_homeLon", (float)Center.LongitudeRad);
      CheckError();
      ShaderProgram.SetUniform1(gl, "in_footprint", (float)DimmingRadius);
      CheckError();
      ShaderProgram.SetUniform1(gl, "in_aspect", PixelWidth / (float)PixelHeight);
      CheckError();
      ShaderProgram.SetUniform1(gl, "in_zoom", (float)Zoom);
      CheckError();
      ShaderProgram.SetUniform1(gl, "in_brightness", Brightness);
      CheckError();

      gl.ClearColor(Theme.EarthSpace.R / 255f, Theme.EarthSpace.G / 255f, Theme.EarthSpace.B / 255f, 1);
      CheckError();
      gl.Clear(OpenGL.GL_COLOR_BUFFER_BIT);
      CheckError();
      gl.DrawArrays(OpenGL.GL_TRIANGLE_STRIP, 0, VertexCount);
      CheckError();

      VertexBufferArray.Unbind(gl);
      CheckError();
      ShaderProgram.Unbind(gl);
      CheckError();

      SetSpriteAttributes();
      SpriteRenderer.DrawSprites([SatelliteSprite, HomeSprite, NorthSprite, SouthSprite]);
      CheckError();

      DrawCoveragePolygon();
    }

    private void DrawCoveragePolygon()
    {
      if (!PolygonVisible || CoveragePolygon == null || CoveragePolygon.Count < 2) return;

      // skip if any vertex is too close to the antipode, where the projection becomes singular
      foreach (var g in CoveragePolygon)
        if ((g - Center).DistanceRad > 0.9 * Math.PI) return;

      var points = new PointF[CoveragePolygon.Count];
      for (int i = 0; i < CoveragePolygon.Count; i++)
        points[i] = ComputeLocation(CoveragePolygon[i]);

      PolylineRenderer.DrawPolyline(points, PolygonColor, 3f);
      CheckError();
    }

    private void SetSpriteAttributes()
    {
      // control size, pixels
      var size = PixelSize;
      // diameter of the inscribed circle, pixels
      var diam = Math.Min(size.Width, size.Height);

      // scale sprites to look nice at all control sizes
      var scale = 0.6f + diam * 0.0007f;
      SatelliteSprite.Enabled = SatelliteVisible;
      SatelliteSprite.Scale = scale;
      HomeSprite.Scale = scale;
      NorthSprite.Scale = 0.4f * scale;
      SouthSprite.Scale = 0.4f * scale;

      // satellite points in the direction of the next position
      SatelliteSprite.Angle = (float)(-Azimuth + Math.PI / 4);

      // satellite location (at the center in real-time mode, elsewhere in pass mode)
      SatelliteSprite.Location = ComputeLocation(SatGeoPoint);

      // home location in the azimuthal projection
      HomeSprite.Location = ComputeLocation(Home);

      // N and S at the poles
      NorthSprite.Location = ComputeLocation(GeoPoint.NorthPole);
      SouthSprite.Location = ComputeLocation(GeoPoint.SouthPole);
    }

    private PointF ComputeLocation(GeoPoint point)
    {
      var path = point - Center;
      var ro = path.DistanceRad / Math.PI * Zoom;
      var phi = Geo.HalfPi - path.AzimuthRad;
      var size = PixelSize;
      var diam = Math.Min(size.Width, size.Height);

      return new PointF(
        (float)(ro * Math.Cos(phi) * diam / size.Width),
        (float)(ro * Math.Sin(phi) * diam / size.Height));
    }



    //----------------------------------------------------------------------------------------------
    //                                   error handling
    //----------------------------------------------------------------------------------------------
    private void CheckError(bool log = true)
    {
      ExceptionLogger.CheckOpenglError(gl, log);
    }
  }
}
