using System;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
class Verify {
  [STAThread]
  static int Main(string[] args)
  {
    var assembly = Assembly.LoadFrom(args[0]);
    if(assembly.EntryPoint == null) throw new Exception("No entry");
    var opts = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;
    assembly.GetType("JumpLine.Program").GetMethod("Prepare",opts).Invoke(null,null);
    var app = new Application { ShutdownMode=ShutdownMode.OnMainWindowClose };
    var type = assembly.GetType("JumpLine.MainPanel");
    var panel = Activator.CreateInstance(type,true);
    var home = (Window) type.GetField("Home",opts).GetValue(panel);
    if(home.FindName("TrialOpen")!=null || home.FindName("TrialPage")!=null ||
       assembly.GetType("JumpLine.Trial")!=null) throw new Exception("Obsolete timer present");
    Console.WriteLine("Dynamic jump enabled="+((System.Windows.Controls.CheckBox)home.FindName("DynamicOpt")).IsChecked);
    Console.WriteLine("Scan/target/wake: "+((System.Windows.Controls.TextBlock)home.FindName("Key6")).Text+"/"+
        ((System.Windows.Controls.TextBlock)home.FindName("Key7")).Text+"/"+
        ((System.Windows.Controls.TextBlock)home.FindName("Key9")).Text);
    home.ShowActivated = false;
    home.ShowInTaskbar = false;
    home.WindowStartupLocation = WindowStartupLocation.Manual;
    home.Left=-12000; home.Top=-12000;
    bool ok=false;
    home.ContentRendered += delegate {
      var start = home.FindName("Start") as System.Windows.Controls.Button;
      ok = home.IsLoaded && start!=null && start.IsVisible && start.ActualWidth>120 && home.ActualHeight>250 && app.MainWindow==home;
      Console.WriteLine("Release window loaded "+ok+" "+home.ActualWidth+"x"+home.ActualHeight);
      home.Dispatcher.BeginInvoke((Action)delegate { home.Close(); },DispatcherPriority.ApplicationIdle);
    };
    var timer=new DispatcherTimer {Interval=TimeSpan.FromSeconds(5)};
    timer.Tick+=delegate {timer.Stop();home.Close();};
    timer.Start();
    app.Run(home);
    return ok ? 0 : 1;
  }
}
