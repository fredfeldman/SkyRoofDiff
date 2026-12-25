using MathNet.Numerics;
using VE3NEA;

namespace SkyRoof
{
  public class Context
  {
    // resources
    internal readonly PaletteManager PaletteManager = new PaletteManager();

    // data
    public Settings Settings = new();
    public SatnogsDb SatnogsDb = null!;
    public GroupSatellitePasses GroupPasses = null!;
    public HamSatellitePasses HamPasses = null!;
    public SdrSatellitePasses SdrPasses = null!;
    public AmsatStatusLoader AmsatStatusLoader = new();
    public LoggerInterface LoggerInterface = null!;
    public ReceptionMonitor ReceptionMonitor = null!;

    // main window
    public MainWindow MainWindow = null!;
    public SatelliteSelectorWidget SatelliteSelector = null!;
    public readonly FrequencyControl FrequencyControl = new();
    public RotatorWidget RotatorControl = null!;
    public SatellitePhotoWidget SatellitePhotoWidget = null!;

    // panels
    public GroupViewPanel? GroupViewPanel;
    public SatelliteDetailsPanel? SatelliteDetailsPanel;
    public PassesPanel? PassesPanel;
    public TimelinePanel? TimelinePanel;
    public SkyViewPanel? SkyViewPanel;
    public EarthViewPanel? EarthViewPanel;
    public TransmittersPanel? TransmittersPanel;
    public WaterfallPanel? WaterfallPanel;
    public QsoEntryPanel? QsoEntryPanel;
    public Ft4ConsolePanel? Ft4ConsolePanel;
    public RecorderPanel? RecorderPanel;
    public QsoSchedulerPanel? QsoSchedulerPanel;
    public TelemetryPanel? TelemetryPanel;
    public AutoSelectionPanel? AutoSelectionPanel;
    public ReceptionLogPanel? ReceptionLogPanel;

    // devices
    public SoapySdrDevice? Sdr;
    public Slicer? Slicer;
    public CatControl CatControl = new();

    // soundcards
    public readonly OutputSoundcard<float> SpeakerSoundcard = new();
    public readonly RadioAudioPlayer RadioAudio = new();
    public readonly OutputSoundcard<float> AudioVacSoundcard = new();
    public readonly OutputSoundcard<Complex32> IqVacSoundcard = new();
    public readonly Announcer Announcer = new();
    public readonly AutoSelector AutoSelector = new();
    public UdpStreamSender UdpStreamSender = new();
    public readonly KissServer KissServer = new();

    public void ClosePanels()
    {
      Ft4ConsolePanel?.Close();
      GroupViewPanel?.Close();
      SatelliteDetailsPanel?.Close();
      PassesPanel?.Close();
      TimelinePanel?.Close();
      SkyViewPanel?.Close();
      EarthViewPanel?.Close();
      TransmittersPanel?.Close();
      WaterfallPanel?.Close();
      QsoEntryPanel?.Close();
      RecorderPanel?.Close();
      QsoSchedulerPanel?.Close();
      TelemetryPanel?.Close();
      AutoSelectionPanel?.Close();
      ReceptionLogPanel?.Close();
    }
  }
}
