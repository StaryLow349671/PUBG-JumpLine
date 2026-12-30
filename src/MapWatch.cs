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
    // One follow loop per active mode. At most one capture can be ahead of the
    // reader, and only the current generation may publish a placement.
    internal sealed partial class MapWatch
    {
        internal const int MovingHz=120, QuietHz=60;
        private const int MotionHoldMs=350;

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
        // CopyFromScreen can block for most of a display refresh. Start the
        // next copy while locating the current frame, with separate surfaces.
        // A slow reader never builds up a queue of stale images.
        private sealed class CapturePair : IDisposable
        {
            private readonly Bitmap[] buffers=new Bitmap[2];
            private readonly FramePacer pace=new FramePacer();
            private readonly Stopwatch clock=Stopwatch.StartNew();
            private readonly Func<bool> active;
            private readonly int x,y;
            private int index;
            private double previousStart=-1000;
            private Task<Bitmap> pending;
            private double captured;
            internal double FrameTime { get; private set; }

            internal CapturePair(int x,int y,int side,Func<bool> active)
            {
                this.x=x; this.y=y; this.active=active;
                try
                {
                    for(int i=0;i<buffers.Length;i++)
                        buffers[i]=new Bitmap(side,side,System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                }
                catch { Dispose(); throw; }
            }
            private Bitmap Capture(int hz)
            {
                pace.Wait(1000.0/hz-(clock.Elapsed.TotalMilliseconds-previousStart));
                if(!active()) return null;
                previousStart=clock.Elapsed.TotalMilliseconds;
                Bitmap buffer=buffers[index];
                index=1-index;
                try
                {
                    using(Graphics g=Graphics.FromImage(buffer))
                        g.CopyFromScreen(x,y,0,0,buffer.Size,System.Drawing.CopyPixelOperation.SourceCopy);
                    captured=Stopwatch.GetTimestamp()/(double)Stopwatch.Frequency;
                    return buffer;
                }
                catch(ExternalException) { return null; }
            }
            internal Bitmap Next(int hz)
            {
                Bitmap current=pending==null ? Capture(hz) : pending.GetAwaiter().GetResult();
                if(!active()) return null;
                FrameTime=captured;
                pending=Task.Run(()=>Capture(hz));
                return current;
            }
            public void Dispose()
            {
                try { if(pending!=null) pending.GetAwaiter().GetResult(); }
                finally
                {
                    foreach(Bitmap b in buffers) if(b!=null) b.Dispose();
                    pace.Dispose();
                }
            }
        }

        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        internal Func<IntPtr> Foreground=GetForegroundWindow;
        private readonly Dispatcher dispatcher=Dispatcher.CurrentDispatcher;
        private volatile int generation;
        internal Func<Rectangle,Placement,Placement> Sample { get; set; }
        internal Func<bool> PanelSample { get; set; }
        internal Action<Bitmap,Placement,double,Func<bool>> FrameReady;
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
            if(ticket!=generation || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) return;
            try
            {
                dispatcher.Invoke(DispatcherPriority.Render,new Action(delegate
                {
                    if(ticket!=generation || dispatcher.HasShutdownStarted) return;
                    if(finish) { Stop(); if(Ended!=null) Ended(); }
                    else if(Changed!=null) Changed(found);
                }));
            }
            catch(OperationCanceledException) { }
            catch(InvalidOperationException) { }
        }

        private void Loop(Rectangle area,Placement last,IntPtr focus,int ticket,Func<Rectangle,Placement,Placement> sample)
        {
            try
            {
                int side=Math.Min(area.Width,area.Height);
                int x=area.X+(area.Width-side)/2, y=area.Y+(area.Height-side)/2;
                Func<bool> active=()=>ticket==generation && Foreground()==focus;
                using(var pace=sample!=null ? new FramePacer() : null)
                using(var frames=sample==null ? new CapturePair(x,y,side,active) : null)
                {
                    MapScan reader=null;
                    Stopwatch clock=Stopwatch.StartNew();
                    long missingSince=-1,fastUntil=MotionHoldMs,nextPlaneMs=0;
                    bool first=true, waiting=false;
                    while(active())
                    {
                        double start=clock.Elapsed.TotalMilliseconds;
                        int hz=start<fastUntil ? MovingHz : QuietHz;
                        Placement found=null;
                        Bitmap currentFrame=null;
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
                                Bitmap buffer=frames.Next(hz);
                                currentFrame=buffer;
                                if(!active()) break;
                                if(buffer!=null)
                                {
                                    if(reader==null) reader=new MapScan(buffer,true);
                                    else reader.ReadPixels(buffer);
                                    found=reader.Locate(last);
                                    mapOpen=found==null && reader.MapPanelVisible();
                                }
                            }
                        }
                        catch(System.ComponentModel.Win32Exception) { found=null; }
                        catch(ExternalException) { found=null; }
                        if(ticket!=generation || Foreground()!=focus) break;
                        if(found!=null && currentFrame!=null && FrameReady!=null && clock.ElapsedMilliseconds>=nextPlaneMs)
                        {
                            nextPlaneMs=clock.ElapsedMilliseconds+220;
                            try { FrameReady(currentFrame,found,frames.FrameTime,active); }
                            catch(Exception error) { Trace.WriteLine(error.Message); }
                        }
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
                            if(changed)
                            {
                                fastUntil=clock.ElapsedMilliseconds+MotionHoldMs;
                                Deliver(ticket,found,false);
                            }
                            last=found; missingSince=-1; first=false; waiting=false;
                        }
                        if(pace!=null) pace.Wait(1000.0/hz-(clock.Elapsed.TotalMilliseconds-start));
                    }
                }
            }
            catch(Exception ex) { Trace.WriteLine(ex.Message); }
            finally
            {
                PlaneScan.ReleaseBuffers();
                if(ticket==generation && !dispatcher.HasShutdownStarted)
                {
                    try { Deliver(ticket,null,true); }
                    catch(OperationCanceledException) { }
                }
            }
        }
    }
}
