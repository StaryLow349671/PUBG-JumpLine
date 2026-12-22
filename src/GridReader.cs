using System;
using System.Collections.Generic;

namespace JumpLine
{
    internal sealed partial class MapScan
    {
        struct Peak { internal double X, Strength; }
        sealed class Fit
        {
            internal double Slope, Score, OriginX, OriginY;
            internal int Hits;
        }

        List<Peak> Ridges(double[] p,int sign)
        {
            var peaks=new List<Peak>();
            int pad=Clamp((int)Math.Round(size/450.0),2,6)+1;
            double gate=sign>0 ? 3.3 : 5;
            for (int i=pad;i<size-pad;++i)
            {
                double a=p[i]*sign;
                if (a<gate || p[i-1]*sign>a || p[i+1]*sign>=a) continue;
                // Exclude bright/dark lobes either side of the true stroke.
                bool peak=true;
                for (int j=i-pad;j<=i+pad;j++) if (Math.Abs(p[j])>a) { peak=false; break; }
                if (!peak) continue;
                double mass=a, walk=0;
                for (int j=1;j<pad;j++)
                {
                    double l=Math.Max(0,p[i-j]*sign-a*.32),r=Math.Max(0,p[i+j]*sign-a*.32);
                    mass+=l+r; walk+=(r-l)*j;
                }
                peaks.Add(new Peak { X=i+walk/mass, Strength=Math.Min(18,a) });
            }
            peaks.Sort((a,b)=>b.Strength.CompareTo(a.Strength));
            if (peaks.Count>36) peaks.RemoveRange(36,peaks.Count-36);
            return peaks;
        }

        Fit AtPitch(List<Peak> peaks,double period,double eps)
        {
            Fit best=new Fit();
            for (int seed=0;seed<Math.Min(10,peaks.Count);seed++)
            {
                double origin=peaks[seed].X;
                double n=0, k=0, x=0, kk=0, kx=0, strength=0;
                foreach (Peak line in peaks)
                {
                    double step=Math.Round((line.X-origin)/period);
                    if (Math.Abs(line.X-origin-period*step)>eps) continue;
                    n++; k+=step; kk+=step*step; x+=line.X; kx+=step*line.X;
                    strength+=line.Strength;
                }
                if (n<2 || n*kk-k*k<=0) continue;
                double delta=(n*kx-k*x)/(n*kk-k*k);
                double hits=Math.Max(2,Math.Floor(size*.94/period));
                double cover=Math.Min(1,n/hits);
                double score=strength * cover;
                if (cover<.60 || score<=best.Score) continue;
                best=new Fit{ Score=score,Hits=(int)n,Slope=delta,OriginX=x/n+(Math.Round(k/n)-k/n)*delta };
            }
            return best;
        }

        Fit Pitch(double[] px,double[] py,int sign)
        {
            var a=Ridges(px,sign); var b=Ridges(py,sign);
            Fit best=new Fit();
            if (a.Count<2 || b.Count<2) return best;
            double min=sign==1 ? size/10.5 : Math.Max(9,size/100.0);
            double max=sign==1 ? size*.48 : size*.34;
            double eps=Math.Max(1.45,size*.0015);
            HashSet<int> candidates=new HashSet<int>();
            foreach(var list in new[]{a,b})
            for(int i=0;i<Math.Min(16,list.Count);i++)
            for(int j=0;j<i;j++)
            {
                double gap=Math.Abs(list[i].X-list[j].X);
                if (gap<min) continue;
                for (int d=1;d<=4 && d*min<=gap;d++)
                    if (gap/d<=max) candidates.Add((int)Math.Round(16*gap/d));
            }
            foreach (int q in candidates)
            {
                double s=q/16.0;
                Fit u=AtPitch(a,s,eps),v=AtPitch(b,s,eps);
                int hits=u.Hits+v.Hits;
                if (u.Hits<2 || v.Hits<2 || hits<(sign>0 ? 5 : s>size*.22 ? 6 : 8)) continue;
                if (Math.Abs(u.Slope-v.Slope)>Math.Max(1.3,s*.009)) continue;
                double score=Math.Sqrt(u.Score*v.Score)*2;
                if (score<=best.Score || score/hits<(sign>0 ? 4.0 : 6.2)) continue;
                best=new Fit { Slope=(u.Slope*u.Hits+v.Slope*v.Hits)/hits,Hits=hits,Score=score,OriginX=u.OriginX,OriginY=v.OriginX };
            }
            return best;
        }

        private Fit lattice;
        private double[] verticalProfile,horizontalProfile;
        // At high zoom a white 100 m line can be very faint over land. A second
        // pass may nominate a pitch, but only a terrain match can accept it.
        private Fit FaintGrid()
        {
            double[] x=new double[size],y=new double[size];
            for(int i=0;i<size;i++)
            {
                x[i]=verticalProfile[i]*2.65;
                y[i]=horizontalProfile[i]*2.65;
            }
            return Pitch(x,y,-1);
        }
        // On a 3 km map at maximum zoom there may be just one vertical and
        // two horizontal minor lines, or vice versa. Use the common pitch.
        private IEnumerable<Fit> SparseGrid()
        {
            List<Peak> a=Ridges(verticalProfile,-1), b=Ridges(horizontalProfile,-1);
            for(int k=0;k<2;k++)
            {
                var along=k==0 ? a : b;
                var across=k==0 ? b : a;
                for(int i=0;i<Math.Min(4,along.Count);i++)
                for(int j=0;j<i;j++)
                {
                    double pitch=Math.Abs(along[i].X-along[j].X);
                    if(pitch<size*.32 || pitch>size*.55 || along[i].Strength<7) continue;
                    for(int h=0;h<Math.Min(3,across.Count) && across[h].Strength>=7;h++)
                        yield return new Fit { Slope=pitch,OriginX=k==0?along[j].X:across[h].X,
                            OriginY=k==0?across[h].X:along[j].X };
                }
            }
        }
        void Grid()
        {
            lattice=null; output.Kilometre=0; output.FromWhite=false;
            double[] x=Profile(true),y=Profile(false);
            verticalProfile=x; horizontalProfile=y;
            Fit black=Pitch(x,y,1),white=Pitch(x,y,-1);
            bool gridAgrees= Math.Abs(black.Slope-10*white.Slope)<3 || Math.Abs(black.Slope-5*white.Slope)<2;
            if (black.Hits>0 && (white.Score<black.Score*2 || gridAgrees))
            { output.Kilometre=black.Slope; lattice=black; }
            else if (white.Hits>0)
            {
                lattice=white;
                // Old screenshots can have bright main strokes exactly at eighths of the map.
                bool eighths=red.Count>size*.18 && Math.Abs(white.Slope-size/8.0)<.8 && white.Hits==14;
                output.Kilometre=white.Slope*(eighths ? 1 : 10);
                output.FromWhite=!eighths;
            }
            if (output.Kilometre>0 && Math.Abs(Math.Round(output.Kilometre)-output.Kilometre)<.12)
                output.Kilometre=Math.Round(output.Kilometre);
        }
    }
}
