using System;
using System.Diagnostics;
using System.Reflection;
using System.Windows;
using Bitmap = System.Drawing.Bitmap;

// Run each release in its own process. Do not call its UI entry point.
class ScanPerf
{
    static void Main(string[] args)
    {
        var assembly=Assembly.LoadFrom(args[0]);
        var flags=BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
        var type=assembly.GetType("JumpLine.RoomMap");
        var maps=(Array)type.GetProperty("All",flags).GetValue(null,null);
        object map=null;
        foreach(object m in maps)
            if((string)type.GetField("Id",flags).GetValue(m)=="rondo") map=m;
        var scan=assembly.GetType("JumpLine.PlaneScan").GetMethod("ReadMinimap",flags);
        var dir=new Vector(-435,882);
        dir.Normalize();
        using(var bmp=new Bitmap(args[1]))
        {
            object[] input={bmp,1080,map,new Point(630.5/.135,90/.135),dir,System.Drawing.Rectangle.Empty,null};
            var first=scan.Invoke(null,input);
            if(first==null) throw new Exception("Missing benchmark detection");
            input[5]=first.GetType().GetField("MinimapBox",flags).GetValue(first);
            input[6]=first.GetType().GetField("S",flags).GetValue(first);
            for(int i=0;i<8;i++) scan.Invoke(null,input);
            const int count=100;
            var clock=new Stopwatch();
            long before=GC.GetAllocatedBytesForCurrentThread();
            clock.Start();
            for(int i=0;i<count;i++)
                if(scan.Invoke(null,input)==null) throw new Exception("Lost benchmark detection");
            clock.Stop();
            long bytes=(GC.GetAllocatedBytesForCurrentThread()-before)/count;
            var scanType=scan.DeclaringType;
            var release=scanType.GetMethod("ReleaseBuffers",flags);
            if(release!=null)
            {
                // Check the same worker across repeated watch lifetimes. Collect
                // only in this isolated test, never from the running overlay.
                release.Invoke(null,null);
                long baseline=GC.GetTotalMemory(true);
                for(int pass=0;pass<12;pass++)
                {
                    for(int i=0;i<40;i++)
                        if(scan.Invoke(null,input)==null) throw new Exception("Repeated scan lost plane");
                    release.Invoke(null,null);
                    foreach(var field in scanType.GetFields(flags))
                        if(field.IsDefined(typeof(ThreadStaticAttribute),false) && field.GetValue(null)!=null)
                            throw new Exception("Retained scan buffer "+field.Name);
                }
                long retained=GC.GetTotalMemory(true)-baseline;
                Console.WriteLine("12 x 40 scans, thread buffers released, managed heap change {0} bytes",retained);
                if(retained>512*1024 || bytes>1024) throw new Exception("Cached scan allocation regression");
            }
            Console.WriteLine("ScanPerf {0} {1}x{2} 100 cached scans: {3} bytes/scan, {4:F3} ms/scan",
                args[0],bmp.Width,bmp.Height,bytes,clock.Elapsed.TotalMilliseconds/count);
        }
    }
}
