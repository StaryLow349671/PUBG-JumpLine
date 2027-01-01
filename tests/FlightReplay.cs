using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using Bitmap = System.Drawing.Bitmap;
using JumpLine;

// Replays the recorded pixels against the production detectors. Route and cue
// centers come from the rendered full-map markers, independent of the ETA text.
internal static class FlightReplay
{
    static void Replay(string root,string id,string map,int height,Point a,Point b,Point cue,double expected,bool early=false)
    {
        // References are approximate video times, not keypresses. Full-map
        // wing trajectories cross the Taego/Miramar rings at ~19.5/9.22 s.
        // Erangel uses the enlarged map marker crossing (~22.05 s).
        var files=Directory.GetFiles(Path.Combine(root,id),"*.png");
        Array.Sort(files,StringComparer.Ordinal);
        var view=new Placement { Map=Array.Find(RoomMap.All,m=>m.Id==map), Side=height };
        if(id=="6624")
        {
            using(var bmp=new Bitmap(files[files.Length/2]))
                view=new MapScan(bmp,true).Locate(null);
        }
        if(view==null || view.Map.Id!=map) throw new Exception("Map mismatch "+id);
        Console.WriteLine("{0} side={1:F2} origin={2:F2},{3:F2}",id,view.Side,view.X,view.Y);
        var f=new Flight { DynamicOptimal=true };
        var tr=f.Plane;
        double now=0,arrival=double.NaN,peakRebound=0,previous=double.NaN;
        tr.Clock=()=>now;
        tr.SoundEnabled=false;
        f.Use(new ScanResult { Position=view, Start=a, End=b, DirectionKnown=true });
        double reference=Vector.Multiply(f.Coordinates(cue)-tr.OriginMeters,tr.Direction);
        if(early)
        {
            // Synthetic 800 m perpendicular target, real aircraft pixels and time.
            // Place the first 1025 m crossing at the independently measured video cue.
            f.EarlyJump=true;
            Vector axis=b-a; axis.Normalize();
            Point onRoute=a+axis*Vector.Multiply(cue-a,axis);
            Point target=onRoute+axis*(f.Scale*Math.Sqrt(1025*1025-800*800))
                +new Vector(-axis.Y,axis.X)*(800*f.Scale);
            f.Take(Hotkey.Landing,target);
            if(tr.SingleCue.Early==null || tr.SingleCue.Radius!=1025 || Math.Abs(tr.SingleCue.TargetS-reference)>.001)
                throw new Exception("Incorrect 1025 m crossing");
            id+="-early1025";
        }
        else
        {
            f.Take(Hotkey.Landing,cue);
            tr.SingleCue.TargetS=reference;
        }
        var marks=new List<int>();
        tr.OnBeep=(r,n)=>{marks.Add(n); if(n==0)arrival=now;};
        int k=0,hits=0;
        double min=1e6,max=0;
        for(int tick=0;tick<=Math.Ceiling((expected+1)*50);tick++)
        {
            now=tick/50.0;
            if(k<files.Length)
            {
                string file=files[k];
                double t=int.Parse(Path.GetFileName(file).Substring(0,5))/1000.0;
                if(t<=now)
                {
                    k++;
                    bool mini=file.EndsWith("mini.png");
                    PlaneTracker.ScanContext ctx;
                    using(var bmp=new Bitmap(file))
                    {
                        if(tr.BeginScan(t,out ctx,mini))
                        {
                            var obs=mini ? PlaneScan.ReadMinimap(bmp,height,ctx.Map,ctx.Origin,ctx.Direction,ctx.Box,ctx.Prior)
                                : PlaneScan.ReadBigMap(bmp,view,new Vector(),ctx.Origin,ctx.Direction,ctx.Prior);
                            if(!mini && PlaneScan.HasLobbyCountdown(bmp)) tr.LobbySeen(ctx,t);
                            else if(tr.CommitScan(ctx,t,obs)) hits++;
                            var p=tr.Step(t,false);
                            if (mini && obs!=null && t>expected+.30)
                                throw new Exception("Late player observation "+id+" "+t);
                            Console.WriteLine("{0:F3}  {1} S={2:F1} v={3:F1} eta={4:F2} prediction={5:F3}",t,mini?"mini":"big ",obs==null?double.NaN:obs.S,p.Locked?p.SpeedMps:0,p.SingleEta,t+p.SingleEta);
                        }
                    }
                }
            }
            var snap=tr.Step(now,true);
            if(!snap.Locked) {previous=double.NaN; continue;}
            if(!double.IsNaN(previous)) peakRebound=Math.Max(peakRebound,snap.SingleEta-previous);
            previous=snap.SingleEta;
            min=Math.Min(min,snap.SpeedMps); max=Math.Max(max,snap.SpeedMps);
        }
        string audio=String.Join(",",marks);
        Console.WriteLine("Flight {0}: hits={1} speed={2:F1}..{3:F1} maxRebound={4:F3} marks={5} arrival={6:F3} reference~{7:F2}",id,hits,min,max,peakRebound,audio,arrival,expected);
        // The Miramar clip only reacquires within the final second.
        if (hits<6 || min<132 || max>148 || peakRebound>.001 ||
            audio!=(id=="6624" ? "0" : "3,2,1,0") || double.IsNaN(arrival) || Math.Abs(arrival-expected)>.25)
            throw new Exception("Flight regression: "+id);
    }

    static void Main(string[] args)
    {
        Replay(args[0],"62332","taego",1076,new Point(563.5,909.7),new Point(820.9,184.5),new Point(676.8,588),19.5);
        Replay(args[0],"61758","erangel",1076,new Point(540.5,964.6),new Point(318.8,156.8),new Point(529,920.9),22.05);
        Replay(args[0],"61758-alt","erangel",1076,new Point(540.5,964.6),new Point(318.8,156.8),new Point(529,920.9),22.05);
        Replay(args[0],"6624","miramar",1032,new Point(940.7,452.9),new Point(134,490.4),new Point(547.7,470),9.22);
        Replay(args[0],"62332","taego",1076,new Point(563.5,909.7),new Point(820.9,184.5),new Point(676.8,588),19.5,true);
        Replay(args[0],"61758","erangel",1076,new Point(540.5,964.6),new Point(318.8,156.8),new Point(529,920.9),22.05,true);
    }
}
