using System;
using System.IO;
using System.Linq;
using System.Windows.Threading;
using System.Windows;
using System.Globalization;
using R=System.Drawing.Rectangle;
namespace JumpLine {
internal static class ReplayTest {
  static void Check(bool ok,string what) {if(!ok) throw new Exception(what);}
  static double Number(string x){return double.Parse(x,CultureInfo.InvariantCulture);}
  [STAThread] static int Main() {
    try { Run(); return 0; }
    catch(Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
  }
  static void Run() {
    foreach(double[] window in new[]{new[]{6.8,14.75},new[]{18.0,22.86}}) {
      var data=File.ReadLines("play60.log").Select(s=>s.Split(' ')).Where(t=>Number(t[0])>=window[0] && Number(t[0])<=window[1]).ToArray();
      var watch=new MapWatch { Foreground=()=>IntPtr.Zero };
      var loop=new DispatcherFrame();
      var map=RoomMap.All[0];
      var initial=new Placement{Map=map,Side=1076};
      var m=new Flight();
      m.Use(new ScanResult {Position=initial,Offset=new Vector(420,0),Start=new Point(1311,118),End=new Point(840,960),DirectionKnown=true});
      m.Take(7,new Point(1000,803));
      double min=m.Answer.MinMeters;
      double u=initial.Side/8000;
      var a=new Point(970,765);
      m.Take(3,a); m.Take(3,a+new Vector(300*u,0)); m.Take(3,a+new Vector(300*u,400*u));
      int i=0,max=0,miss=0,returns=0,rooms=0;
      bool open=false;
      watch.PanelSample=()=>open;
      watch.Sample=delegate(R bounds,Placement previous){
        if(i==data.Length){open=false;return null;}
        var fields=data[i++];
        open=fields[8]=="open";
        if(fields[1]=="miss")return null;
        Check(fields[1]=="erangel","wrong map");
        return new Placement{Map=map,Side=Number(fields[4]),X=Number(fields[5]),Y=Number(fields[6])};
      };
      watch.Changed=delegate(Placement p){
        if(p==null){m.Reacquiring=true;miss++;return;}
        if(m.Reacquiring)returns++;
        Check(m.Follow(p),"follow");
        Check(m.MeasureCount==3 && Math.Abs(m.DirectMeters-500)<.001 && Math.Abs(m.PathMeters-700)<.001,"ruler");
        Check((m.MeasurePoint(2)-new Point(420+p.X+p.Side*(550.0/1076+.0375),p.Y+p.Side*(765.0/1076+.05))).Length<.001,"ruler projection");
        Check(m.Answer!=null && Math.Abs(m.Answer.MinMeters-min)<.001,"physical distance");
        Check((m.Target.Value-(p.Pin(new Point(580.0/1076,803.0/1076))+new Vector(420,0))).Length<.001,"position");
        if(p.Side>17000){max++;rooms=Math.Max(rooms,RoomMode.InView(p,1916,1076).Count);}
      };
      watch.Ended=delegate{loop.Continue=false;};
      watch.Start(new R(0,0,1916,1076),initial);
      Dispatcher.PushFrame(loop);
      Check(i==data.Length && returns>0 && max>0 && rooms>0 && m.Target.HasValue && m.A.HasValue && m.B.HasValue,"missing results or premature shutdown at "+i+"/"+data.Length);
      if(window[0]<10)Check((m.Target.Value-new Point(1000,803)).Length<.001,"return to whole map");
      Console.WriteLine("OK "+window[0]+"-"+window[1]+"s, samples="+i+" recoveries="+returns+" maximum zoom updates="+max+" pins at maximum="+rooms+" preserved route/target and 500/700 m. Ended after blank frames.");
    }
  }
}}
