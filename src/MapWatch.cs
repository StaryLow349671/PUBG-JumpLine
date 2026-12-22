using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Bitmap=System.Drawing.Bitmap;
using Rectangle=System.Drawing.Rectangle;
using Graphics=System.Drawing.Graphics;

namespace JumpLine
{
    // One acquisition loop per active mode. No queued frames: the next capture starts only
    // once the preceding observation has been consumed on the WPF dispatcher.
    internal sealed class MapWatch
    {
        // A per-loop timer avoids rounding every short sleep to a full scheduler tick.
        // It does not change the timer resolution of the rest of Windows.
        private sealed class FramePacer : IDisposable
        {
            [DllImport("kernel32.dll",EntryPoint="CreateWaitableTimerExW")]
            static extern IntPtr NewTimer(IntPtr attr,IntPtr name,uint flags,uint access);
            [DllImport("kernel32.dll")] static extern bool SetWaitableTimer(IntPtr h,ref long due,int period,IntPtr cb,IntPtr ctx,bool resume);
            [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h,uint timeout);
            [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
            readonly IntPtr timer=NewTimer(IntPtr.Zero,IntPtr.Zero,2,0x100002);
            internal void Wait(double ms)
            {
                if(ms<.15) return;
                long due=-(long)(ms*10000);
                if(timer!=IntPtr.Zero && SetWaitableTimer(timer,ref due,0,IntPtr.Zero,IntPtr.Zero,false))
                    WaitForSingleObject(timer,30);
                else if(ms>=1) Thread.Sleep((int)ms);
            }
            public void Dispose() { if(timer!=IntPtr.Zero) CloseHandle(timer); }
        }
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        internal Func<IntPtr> Foreground=GetForegroundWindow;
        private readonly Dispatcher dispatcher=Dispatcher.CurrentDispatcher;
        private volatile int generation;
        internal Func<Rectangle,Placement,Placement> Sample { get; set; }
        internal Func<bool> PanelSample { get; set; }
        internal Action<Placement> Changed;
        internal Action Ended;
        internal bool Running { get; private set; }

        internal void Start(Rectangle bounds,Placement seed)
        {
            Stop();
            Running=true;
            int ticket=generation;
            IntPtr foreground=Foreground();
            var sample=Sample;
            Task.Run(()=>Loop(bounds,seed,foreground,ticket,sample));
        }
        internal void Stop() { generation++; Running=false; }
        private void Deliver(int ticket,Placement found,bool finish)
        {
            if(ticket!=generation || dispatcher.HasShutdownStarted) return;
            dispatcher.Invoke(DispatcherPriority.Render,new Action(delegate
            {
                if(ticket!=generation) return;
                if(finish) { Stop(); if(Ended!=null) Ended(); }
                else if(Changed!=null) Changed(found);
            }));
        }

        private void Loop(Rectangle area,Placement last,IntPtr focus,int ticket,Func<Rectangle,Placement,Placement> sample)
        {
            try
            {
                int side=Math.Min(area.Width,area.Height);
                int x=area.X+(area.Width-side)/2, y=area.Y+(area.Height-side)/2;
                using(var pace=new FramePacer())
                using(Bitmap buffer=sample==null ? new Bitmap(side,side,System.Drawing.Imaging.PixelFormat.Format32bppRgb) : null)
                {
                    MapScan reader=null;
                    Stopwatch clock=Stopwatch.StartNew();
                    long missingSince=-1;
                    bool first=true, waiting=false;
                    while(ticket==generation && Foreground()==focus)
                    {
                        double start=clock.Elapsed.TotalMilliseconds;
                        Placement found=null;
                        bool mapOpen=false;
                        try
                        {
                            if(sample!=null)
                            {
                                found=sample(area,last);
                                mapOpen=found==null && PanelSample!=null && PanelSample();
                            }
                            else
                            {
                                using(Graphics g=Graphics.FromImage(buffer))
                                    g.CopyFromScreen(x,y,0,0,buffer.Size,System.Drawing.CopyPixelOperation.SourceCopy);
                                if(ticket!=generation) return;
                                if(reader==null) reader=new MapScan(buffer,true);
                                else reader.ReadPixels(buffer);
                                found=reader.Locate(last);
                                mapOpen=found==null && reader.MapPanelVisible();
                            }
                        }
                        catch(System.ComponentModel.Win32Exception) { found=null; }
                        catch(ExternalException) { found=null; }
                        if(ticket!=generation || Foreground()!=focus) break;
                        if(found==null)
                        {
                            if(!waiting) { waiting=true; Deliver(ticket,null,false); }
                            // An unreadable terrain patch is not a closed map. Keep the last
                            // good placement and require the UI to disappear as well.
                            if(mapOpen) missingSince=-1;
                            else if(missingSince<0) missingSince=clock.ElapsedMilliseconds;
                            else if(clock.ElapsedMilliseconds-missingSince>=360) break;
                        }
                        else
                        {
                            bool changed=first || waiting || last==null || Math.Abs(last.X-found.X)>.08 ||
                                Math.Abs(last.Y-found.Y)>.08 || Math.Abs(last.Side-found.Side)>.08;
                            if(changed) Deliver(ticket,found,false);
                            last=found; missingSince=-1; first=false; waiting=false;
                        }
                        double wait=(1000.0/60)-(clock.Elapsed.TotalMilliseconds-start);
                        pace.Wait(wait);
                    }
                }
            }
            catch(Exception ex) { Trace.WriteLine(ex.Message); }
            finally
            {
                if(ticket==generation && !dispatcher.HasShutdownStarted)
                {
                    try { Deliver(ticket,null,true); }
                    catch(OperationCanceledException) { }
                }
            }
        }
    }
}
