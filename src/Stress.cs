using System;
using System.IO;
namespace JumpLine
{
    internal sealed partial class MapScan
    {
        private MapScan(byte[] pixels,int n)
        {
            width=height=size=n; left=top=0; grey=pixels;
        }
        internal static void Main(string[] args)
        {
            int cases=0,ok=0,miss=0,falseMatch=0;
            foreach(var m in RoomMap.All)
            {
                if(m.Rooms.Count==0) continue; // Separate screenshot tests for Sanhok and Karakin.
                string file=Path.Combine(args[0],"ref-"+m.Id+".raw");
                var src=File.ReadAllBytes(file);
                int n=(int)Math.Sqrt(src.Length);
                Placement last=null;
                foreach(double zoom in new[]{1.0,1.2,1.6,2.102,2.8,3.0,4,5.32,8.0,10.0,12.0,14.0,16.0,8.0,1.0})
                {
                    int side=1080;
                    double world=side*zoom,span=world/m.Cells;
                    int x0=(int)(-.4271*(world-side)),y0=(int)(-.5967*(world-side));
                    byte[] image=new byte[side*side];
                    for(int y=0;y<side;y++)
                    {
                        int j=(int)((y-y0+.5)*n/world)*n;
                        double vy=(y-y0+.5)/span;
                        bool black=Math.Abs(vy-Math.Round(vy))*span<1.0;
                        bool white=Math.Abs(10*vy-Math.Round(10*vy))*span<5.1;
                        for(int x=0;x<side;x++)
                        {
                            int value=src[j+(int)((x-x0+.5)*n/world)];
                            double vx=(x-x0+.5)/span;
                            if(black || Math.Abs(vx-Math.Round(vx))*span<1.0) value=value*6/10;
                            else if(span>=220 && (white || Math.Abs(10*vx-Math.Round(10*vx))*span<5.1)) value=value+((255-value)*13/100);
                            image[x+side*y]=(byte)value;
                        }
                    }
                    var scan=new MapScan(image,side);
                    Placement p=scan.Locate(last);
                    if(p==null)
                    {
                        foreach(int sign in new[]{1,-1})
                        {
                            var u=scan.Profile(true); var v=scan.Profile(false); var z=scan.Pitch(u,v,sign);
                            Console.WriteLine(" failed sign={0} best={1:F2} hits={2} score={3:F2} cntX={4} cntY={5}",sign,z.Slope,z.Hits,z.Score,scan.Ridges(u,sign).Count,scan.Ridges(v,sign).Count);
                        }
                    }
                    string result;
                    cases++;
                    if(p==null) { miss++; result="lost"; }
                    else
                    {
                        double error=Math.Max(Math.Abs(p.X+p.Side*.5-x0-.5*world),Math.Abs(p.Y+p.Side*.5-y0-.5*world));
                        if(p.Map.Id!=m.Id || Math.Abs(world-p.Side)>world*.012 || error>30)
                        {
                            falseMatch++;
                            result="MISMATCH "+p.Map.Id;
                        }
                        else { ok++; result="ok"; }
                        last=p;
                    }
                    Console.WriteLine("{0} {1}x expected {2:F1} px measured {3:F1} score={4:F2} {5}",m.Id,zoom,span,scan.output.Kilometre,p==null ? 0 : p.Score,result);
                }
            }
            Console.WriteLine("total={0} match={1} hidden={2} wrong={3}",cases,ok,miss,falseMatch);
            if(ok!=cases) Environment.ExitCode=1;
        }
    }
}
