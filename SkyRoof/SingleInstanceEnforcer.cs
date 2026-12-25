namespace VE3NEA
{
  internal class SingleInstanceEnforcer : IDisposable
  {
    Mutex Mutex; 

    public SingleInstanceEnforcer() 
    {
      string appName = Utils.GetAppName();
      Mutex = new Mutex(true, appName);

      if (!Mutex.WaitOne(TimeSpan.Zero, true))
      {
        MessageBox.Show($"{appName} is already running", Utils.GetProductName(), MessageBoxButton.OK, MessageBoxImage.Warning);
        Environment.Exit(1);
      }
    }

    public void Dispose()
    {
      Mutex.ReleaseMutex();
    }
  }
}
