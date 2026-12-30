using System;
using System.Collections.Generic;
using System.IO;
using Bitmap = System.Drawing.Bitmap;
using P = System.Windows.Point;

namespace JumpLine
{
    internal static class StabilityChecks
    {
        private static void Check(bool ok, string test)
        {
            if (!ok) throw new InvalidOperationException("Stability: " + test);
        }

        private static Flight NewFlight(string map, P start, P end, P target)
        {
            var f = new Flight { DynamicOptimal = true };
            f.Plane.SoundEnabled = false;
            f.Plane.Clock = () => 0;
            var view = new Placement { Map=Array.Find(RoomMap.All, m => m.Id == map), Side=1080 };
            f.Use(new ScanResult { Position=view, Start=start, End=end, DirectionKnown=true });
            f.Take(Hotkey.Landing, target);
            return f;
        }

        private static Flight Example()
        {
            return NewFlight("erangel", new P(135,540), new P(945,540), new P(810,580));
        }

        private static void Tracking()
        {
            var f = Example();
            var tr = f.Plane;
            PlaneTracker.ScanContext old;
            Check(tr.BeginScan(0,out old) && !tr.NeedsTracking(181), "unlocked timeout");
            tr.Clock = () => 182;
            f.Take(Hotkey.Landing,new P(800,580));
            Check(tr.NeedsTracking(182) && !tr.CommitScan(old,182,new PlaneObservation { S=99 }), "rearm and discard late frame");
            for (int i=0; i<=4; i++) tr.Observe(182+i*.25,2000+66*i*.25,"大地图");
            Check(tr.Locked && Math.Abs(tr.SpeedMps-66)<.1, "induce false lock");
            double prior;
            for (int i=5; i<=24; i++)
            {
                tr.Observe(182+i*.25,140*i*.25,"小地图");
                if (i==6) Check(!tr.TryPrior(183.5,out prior), "expand search after disagreement");
                if (i==7) Check(!tr.Step(183.75,true).Locked, "withhold suspect ETA");
            }
            Check(tr.Locked && Math.Abs(tr.SpeedMps-140)<.01 && Math.Abs(tr.LastObservedS-840)<.01, "recover trajectory");
            Check(!tr.Observe(188.25,3000,"小地图") && tr.Observe(188.5,910,"小地图"), "one outlier");
            for (int i=1; i<=12; i++) tr.Observe(188.5+i*.25,4000+i*5,"小地图");
            Check(Math.Abs(tr.SpeedMps-140)<.1, "do not lock on ground motion");
            Check(tr.Observe(191.75,1365,"小地图"), "return after ground motion");
            Check(tr.Step(193.25,false).Locked && !tr.TryPrior(193.25,out prior), "short coast and wide search");
            Check(!tr.Step(196,false).Locked && !tr.NeedsTracking(204), "stale cutoff");
            Console.WriteLine("False lock 66 -> 140 m/s, outlier, stale frame, timeout and rearm OK");
        }

        private static void ExpiryAndRecovery()
        {
            PlaneTracker.ScanContext ctx;
            var tr=Example().Plane;
            for(int i=0;i<=4;i++) tr.Observe(i*.25,i*35,"小地图");
            for(int i=5;i<=28;i++) tr.Observe(i*.25,i*35+(i%2==0 ? 115 : -115),"小地图");
            Check(!tr.Step(7,false).Locked && !tr.NeedsTracking(13.1),"old inliers cannot renew a stale fit");
            tr=Example().Plane;
            for(int i=0;i<=4;i++) tr.Observe(i*.25,i*35,"小地图");
            Check(tr.BeginScan(7,out ctx),"try recovery");
            tr.CommitScan(ctx,7,new PlaneObservation{S=980,Source="小地图"});
            Check(!tr.NeedsTracking(13.1) && !tr.NeedsTracking(120),"one hit cannot restart 180s timer");

            // A cold big-map fit takes longer than a minimap fit but must
            // still be able to confirm after a period of missed observations.
            tr=Example().Plane;
            for(int i=0;i<=4;i++) tr.Observe(i*.25,i*35,"小地图");
            for(int i=0;i<=8;i++) tr.Observe(7+i*.25,980+i*35,"大地图");
            Check(tr.Step(9,false).Locked,"big-map reacquisition after outage");
            tr=Example().Plane;
            for(int i=0;i<=8;i++) tr.Observe(i*.25,tr.SingleCue.TargetS+1500+35*i,"大地图");
            Check(tr.NeedsTracking(2.1),"first past-point fit must leave a verification window");
            for(int i=9;i<=16;i++) tr.Observe(i*.25,tr.SingleCue.TargetS+1500+35*i,"大地图");
            Check(!tr.NeedsTracking(4.1) && !tr.NeedsTracking(10),"confirmed end stays stopped");

            // A confirmed but wrong track has already sounded. A distant corrected
            // target must rearm, without replaying near-zero jitter.
            tr=Example().Plane;
            double target=tr.SingleCue.TargetS;
            var sounds=new List<int>();
            tr.OnBeep=(r,n)=>sounds.Add(n);
            for(int i=0;i<=4;i++) tr.Observe(i*.25,target-189+35*i,"小地图");
            tr.Step(1,true);
            tr.Step(1.4,true);
            Check(String.Join(",",sounds)=="0","inject a consumed arrival");
            sounds.Clear();
            for(int i=15;i<=102;i++)
            {
                if(i%5==0 || i%5==3) tr.Observe(i*.1,target-1400+i*14,"小地图");
                tr.Step(i*.1,true);
            }
            Check(String.Join(",",sounds)=="3,2,1,0","rearm after corrected trajectory");
            Console.WriteLine("Stale fit, search budget and rearmed audio OK");
        }

        private static void Lobby(string root)
        {
            var tr=Example().Plane;
            PlaneTracker.ScanContext ctx;
            string folder=Path.Combine(Directory.GetParent(root).Parent.FullName,"frames");
            int count=0;
            foreach(string name in new[]{"fullB","zoomB","zoomC","karakin-full","karakin-1","karakin-2","karakin-3","karakin-4"})
            using(var bmp=new Bitmap(Path.Combine(folder,name+".png")))
            {
                Check(PlaneScan.HasLobbyCountdown(bmp),"countdown on "+name);
                var rect=PlaneScan.LobbyArea(bmp.Width,bmp.Height);
                using(var patch=bmp.Clone(rect,System.Drawing.Imaging.PixelFormat.Format32bppRgb))
                    Check(PlaneScan.HasLobbyCountdown(patch,true),"cropped countdown "+name);
                Check(tr.BeginScan(count,out ctx),"lobby scanning");
                tr.LobbySeen(ctx,count);
                Check(!tr.CommitScan(ctx,count,new PlaneObservation {S=count*140,Source="大地图"}),"drop in-flight work");
                Check(!tr.Step(count,true).Locked,"no preflight marker");
                count++;
            }
            for(int i=0;i<=20;i++)
            {
                double t=10+i*.25;
                tr.Observe(t,300+(i%4)*7,"大地图");
                Check(!tr.Step(t,true).Locked,"stationary icon with jitter");
            }
            for(int i=0;i<=8;i++) tr.Observe(20+i*.25,100+35*i,"大地图");
            Check(tr.Step(22,false).Locked,"actual forward big-map motion after lobby");
            Check(tr.BeginScan(22.1,out ctx),"new round");
            tr.LobbySeen(ctx,22.1);
            Check(!tr.Step(22.1,true).Locked,"lobby clears previous round");
            Console.WriteLine("Countdown HUD: {0} images and crops, stationary marker, launch and round reset OK",count);
        }

        private static void Cues()
        {
            foreach (string mode in new[]{"normal","paint","stall","focus","jitter"})
            {
                var tr=Example().Plane;
                var sounds=new List<int>();
                tr.OnBeep=(r,n)=>sounds.Add(n);
                double start=tr.SingleCue.TargetS-294;
                for (int i=0;i<=4;i++) tr.Observe(i*.25,start+i*35,"小地图");
                tr.Step(1,true);
                if (mode!="stall")
                {
                    tr.Step(1.15,true);
                    tr.Step(2.00,true); // before the shared 80 ms visual/audio edge
                }
                if (mode=="paint") tr.Step(2.105,false);
                if (mode=="focus") tr.SkipPastCues(2.105);
                tr.Step(2.13,true);
                tr.Step(2.22,true);
                if (mode=="jitter")
                {
                    tr.SingleCue.TargetS+=50;
                    tr.Step(2.3,true);
                    tr.Step(2.6,true);
                }
                Check(String.Join(",",sounds)==(mode=="stall" ? "0" : mode=="focus" ? "1" : "1,0"),mode+" audio");
            }
            Console.WriteLine("Countdown audio: normal, paint, skipped tick, alt-tab, rebound OK");
        }

        private static void Transition()
        {
            var tr=Example().Plane;
            double target=tr.SingleCue.TargetS;
            var sounds=new List<int>();
            double now=0, soundedAt=double.NaN;
            tr.OnBeep=(r,n)=>{ sounds.Add(n); if(n==0) soundedAt=now; };
            double prev=double.PositiveInfinity;
            for(int i=0;i<=450;i++)
            {
                now=i*.02;
                if(i%12==0)
                {
                    double error=now<2.5 ? -20*now : (i%24==0 ? 8 : -8);
                    tr.Observe(now,target-1120+140*now+error,now<2.5?"大地图":"小地图");
                }
                var snap=tr.Step(now,true);
                if(!snap.Locked) continue;
                Check(Math.Abs(snap.SpeedMps-140)<6,"short noisy slope or view handoff");
                Check(snap.SingleEta<=prev+.0001,"countdown ran backwards");
                prev=snap.SingleEta;
                if(now==soundedAt)
                    Check(PlaneTracker.FormatEta(snap.SingleEta)=="跳!","arrival matches visual edge");
            }
            Check(String.Join(",",sounds)=="3,2,1,0" && Math.Abs(soundedAt-8)<.2,"handoff marks and timing");
            tr=Example().Plane;
            for(int i=0;i<=48;i++)
            {
                double t=i*.25;
                tr.Observe(t,140*Math.Min(t,4)+110*Math.Max(0,t-4),"小地图");
            }
            Check(tr.Step(12,false).Locked && Math.Abs(tr.SpeedMps-110)<3,"sustained slowdown must override prior");
            tr=Example().Plane;
            for(int i=0;i<40;i++) tr.Observe(i*.25,700,"小地图");
            Check(!tr.Step(10,true).Locked,"prior cannot invent a plane");
            Console.WriteLine("Handoff, clock continuity, sustained slowdown and static preflight OK");
        }

        private static void Replay(string root, bool taego, int start, int seed)
        {
            var f=taego ? NewFlight("taego",new P(114.5,662),new P(719,161),new P(334.9,558.1)) :
                NewFlight("rondo",new P(630.5,90),new P(195.5,972),new P(374.8,322.4));
            var tr=f.Plane;
            double expected=taego ? 33.125 : 20.5;
            double offset=taego ? 25.375 : 7.375;
            string folder=Path.Combine(root,taego ? "taego-43644" : "rondo-44533");
            if (seed>=0) tr.Observe(7.25,seed,"大地图");
            if (seed<=-2)
            {
                double wrongSpeed=seed==-2 ? 66 : 140;
                double position=seed==-2 ? 1800 : seed==-3 ? 1600 : seed==-4 ? 1710 : 2990;
                for (int j=0;j<=4;j++) tr.Observe(6.25+j*.25,position+wrongSpeed*j*.25,"大地图");
                Check(tr.Locked && Math.Abs(tr.SpeedMps-wrongSpeed)<.1,"inject false fit");
            }
            double predicted=double.NaN, speed=0, arrival=double.NaN, now=0;
            int arrivals=0, hits=0;
            var audio=new List<int>();
            tr.OnBeep=(r,n)=> { audio.Add(n); if(n==0) { arrivals++; arrival=now; } };
            // 40 Hz common timebase. Keep sampling the 100ms UI timer even
            // between 250ms observations and when the detector misses a frame.
            for(int tick=0;tick<=540;tick++)
            {
                now=offset+tick/40.0;
                if (tick%10==0 && tick/10>=start && tick/10<=52)
                {
                    int i=tick/10;
                    PlaneTracker.ScanContext ctx;
                    if(tr.BeginScan(now,out ctx))
                    using(var bmp=new Bitmap(Path.Combine(folder,"f"+i.ToString("00")+".png")))
                    {
                        var obs=PlaneScan.ReadMinimap(bmp,1080,ctx.Map,ctx.Origin,ctx.Direction,ctx.Box,ctx.Prior);
                        if(tr.CommitScan(ctx,now,obs)) hits++;
                    }
                    if (seed<=-2 && i==5)
                        Check(tr.Step(now,false).Locked && Math.Abs(tr.SpeedMps-140)<10,"relock within 1s");
                }
                if (tick%4!=1) continue;
                var frame=tr.Step(now,tr.NeedsTracking(now));
                if (!frame.Locked) continue;
                predicted=now+frame.SingleEta;
                speed=frame.SpeedMps;
                Check(Math.Abs(predicted-expected)<2.0 && !(frame.SingleEta<0 && now<expected-.25),
                    folder+" transient ETA at "+now+" predicted "+predicted+" seed="+seed);
            }
            Check(String.Join(",",audio)=="3,2,1,0",folder+" seed="+seed+" audio="+String.Join(",",audio));
            Check(hits>=6 && Math.Abs(predicted-expected)<=.25 && speed>=125 && speed<=150 &&
                arrivals==1 && Math.Abs(arrival-expected)<=.35,
                folder+" start="+start+" seed="+seed+" prediction="+predicted+" sound="+arrival+" hits="+hits);
            Console.WriteLine("{0} start={1} seed={2} hits={3} v={4:F1} prediction={5:F2} arrival event={6:F3}",
                tr.Map.Id,start,seed,hits,speed,predicted,arrival);
        }

        private static void ShutdownAndLock()
        {
            string name = @"Local\JumpLineTest_" + Guid.NewGuid().ToString("N");
            using (var first = new SingleInstanceLock(name, 50))
            {
                Check(first.Acquired, "initial lock acquired");
                bool secondBlocked = false;
                var probeThread = new System.Threading.Thread(() =>
                {
                    using (var second = new SingleInstanceLock(name, 40))
                        secondBlocked = !second.Acquired;
                });
                probeThread.Start();
                probeThread.Join();
                Check(secondBlocked, "active instance blocks duplicate");

                // Delayed release within wait window succeeds without false error.
                bool handoffOk = false;
                var waiter = new System.Threading.Thread(() =>
                {
                    using (var next = new SingleInstanceLock(name, 800))
                        handoffOk = next.Acquired;
                });
                waiter.Start();
                System.Threading.Thread.Sleep(90);
                first.Dispose();
                waiter.Join();
                Check(handoffOk, "handoff during close window");
            }

            // Abandoned mutex from a dead thread/process must be reclaimed cleanly.
            var abandoner = new System.Threading.Thread(() =>
            {
                var raw = new System.Threading.Mutex(true, name);
                GC.KeepAlive(raw);
            });
            abandoner.Start();
            abandoner.Join();
            using (var recovered = new SingleInstanceLock(name, 100))
                Check(recovered.Acquired, "abandoned mutex reclaimed");

            // Closing Home must release hotkeys BEFORE releasing the mutex, and post-close Conceal/Present must not throw.
            var panel = new MainPanel(null, true);
            IntPtr hwnd = new System.Windows.Interop.WindowInteropHelper(panel.Home).EnsureHandle();
            var safeMap = KeyMap.Preset(false);
            foreach (int id in Hotkey.All) safeMap.Assign(id, new Chord((uint)(0x41 + id), 7));
            panel.Keys.Bindings = safeMap;
            Check(panel.Keys.Claim() == null, "claim test hotkeys");
            var appLock = new SingleInstanceLock(name, 50);
            Check(appLock.Acquired, "panel lock");
            bool hotkeysFreeBeforeMutex = false, mutexFreeInClosing = false;
            panel.Home.Closing += delegate
            {
                appLock.Dispose();
                Chord sample = safeMap[Hotkey.Scan];
                if (Native.RegisterHotKey(hwnd, 221, 0x4000u | sample.Mods, sample.KeyCode))
                {
                    hotkeysFreeBeforeMutex = true;
                    Native.UnregisterHotKey(hwnd, 221);
                }
                var checkThread = new System.Threading.Thread(() =>
                {
                    using (var reopen = new SingleInstanceLock(name, 0))
                        mutexFreeInClosing = reopen.Acquired;
                });
                checkThread.Start();
                checkThread.Join();
            };
            panel.Home.Close();
            Check(hotkeysFreeBeforeMutex && mutexFreeInClosing, "close releases hotkeys then mutex immediately");
            panel.Layer.Conceal();
            panel.Layer.Present();
            panel.Bar.Conceal();
            panel.Rooms.Close();
            panel.ShutdownPanel();
            Chord wake = safeMap[Hotkey.Toggle];
            Check(Native.RegisterHotKey(IntPtr.Zero, 222, 0x4000u | wake.Mods, wake.KeyCode), "wake hotkey stays released after close");
            Native.UnregisterHotKey(IntPtr.Zero, 222);
            Console.WriteLine("Close lifecycle, immediate mutex release, abandoned recovery and hotkey teardown OK");
        }

        internal static void Run(string root)
        {
            ShutdownAndLock();
            Tracking();
            ExpiryAndRecovery();
            Lobby(root);
            Cues();
            Transition();
            Replay(root,true,1,-1);
            Replay(root,false,1,-2);
            Replay(root,false,1,-3);
            Replay(root,false,1,-4);
            Replay(root,false,1,-5);
            for(int start=1;start<=24;start++) Replay(root,false,start,-1);
            foreach(int seed in new[]{1800,2200,2600,3000,3500,4000,5000,6000}) Replay(root,false,1,seed);
        }
    }
}
