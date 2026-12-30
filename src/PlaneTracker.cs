using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Windows;
using Point = System.Windows.Point;

namespace JumpLine
{
    internal sealed class JumpCue
    {
        internal int Radius;
        internal int CruiseKmh;
        internal bool IsOptimal;
        internal double TargetS;
        internal double LastEta = double.NaN;
        internal int NextMark = 3;
        internal double CorrectedAt, FromArrival, ToArrival = double.NaN;

        // Move the deadline continuously between measurements. A normal update
        // can slow the countdown, but cannot make time run backwards.
        internal double Arrival(double now)
        {
            double delta = ToArrival - FromArrival;
            double limit = Math.Max(0, now-CorrectedAt) * .6;
            return FromArrival + Math.Max(-limit, Math.Min(limit, delta));
        }
        internal void Adjust(double now, double arrival)
        {
            FromArrival = double.IsNaN(ToArrival) ? arrival : Arrival(now);
            CorrectedAt = now;
            ToArrival = arrival;
        }
        internal bool Reachable;
    }

    internal sealed class PlaneObservation
    {
        internal double S;
        internal double Score;
        internal string Source;
        internal Rectangle MinimapBox;
    }

    internal sealed class ToneBank : IDisposable
    {
        private readonly SoundPlayer tick, go;
        private readonly List<MemoryStream> streams = new List<MemoryStream>();
        internal ToneBank()
        {
            tick = Make(880, 68, 0.36);
            go = Make(1320, 175, 0.45);
        }
        private SoundPlayer Make(double freq, int ms, double gain)
        {
            const int rate = 22050;
            int samples = rate * ms / 1000;
            int dataBytes = samples * 2;
            var msStream = new MemoryStream(44 + dataBytes);
            using (var w = new BinaryWriter(msStream, System.Text.Encoding.ASCII, true))
            {
                w.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
                w.Write(36 + dataBytes);
                w.Write(System.Text.Encoding.ASCII.GetBytes("WAVE"));
                w.Write(System.Text.Encoding.ASCII.GetBytes("fmt "));
                w.Write(16);
                w.Write((short)1);
                w.Write((short)1);
                w.Write(rate);
                w.Write(rate * 2);
                w.Write((short)2);
                w.Write((short)16);
                w.Write(System.Text.Encoding.ASCII.GetBytes("data"));
                w.Write(dataBytes);
                int fade = Math.Max(1, Math.Min(samples / 4, rate * 6 / 1000));
                for (int i = 0; i < samples; i++)
                {
                    double env = 1.0;
                    if (i < fade) env = 0.5 * (1 - Math.Cos(Math.PI * i / fade));
                    else if (i >= samples - fade) env = 0.5 * (1 - Math.Cos(Math.PI * (samples - 1 - i) / fade));
                    double v = Math.Sin(2 * Math.PI * freq * i / rate) * gain * env;
                    w.Write((short)Math.Round(v * 32767));
                }
            }
            msStream.Position = 0;
            streams.Add(msStream);
            var player = new SoundPlayer(msStream);
            player.Load();
            return player;
        }
        internal void Play(bool arrival)
        {
            try
            {
                (arrival ? go : tick).Play();
            }
            catch { }
        }
        public void Dispose()
        {
            tick.Dispose(); go.Dispose();
            foreach (var s in streams) s.Dispose();
        }
    }

    // Tracks the transport plane along the known flight route (in map meters)
    // using observations from either the bottom-right minimap or the open big map.
    internal sealed class PlaneTracker
    {
        private struct Sample { internal double T, S; internal string Source; }
        private const double MinSpeed = 60.0, MaxSpeed = 240.0;
        private readonly object sync = new object();
        private readonly List<Sample> samples = new List<Sample>(29);
        private readonly List<double> slopes = new List<double>(378);
        private readonly List<double> intercepts = new List<double>(28);
        private readonly List<Sample> inliers = new List<Sample>(28);
        internal Func<double> Clock = () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        internal Action<int, int> OnBeep = null; // (radius, countdownSeconds: 3,2,1,0)
        internal bool SoundEnabled = true;

        internal RoomMap Map { get; private set; }
        internal Point OriginMeters { get; private set; }
        internal Vector Direction { get; private set; }
        internal bool HasRoute { get; private set; }
        internal JumpCue SingleCue { get; private set; }

        internal bool Locked { get; private set; }
        internal double RefTime { get; private set; }
        internal double RefS { get; private set; }
        internal double SpeedMps { get; private set; }
        internal double LastObservedTime { get; private set; }
        internal double LastObservedS { get; private set; }
        internal double FitRms { get; private set; }
        internal string SourceLabel { get; private set; }
        private Rectangle cachedMinimap;
        internal Rectangle CachedMinimap
        {
            get { lock (sync) return cachedMinimap; }
            set { lock (sync) cachedMinimap = value; }
        }

        // Screen recognition runs outside the lock. Never commit a delayed result
        // to a different route, target, or map after F5/F6.
        internal struct ScanContext
        {
            internal int Version;
            internal RoomMap Map;
            internal Point Origin;
            internal Vector Direction;
            internal Rectangle Box;
            internal double? Prior;
            internal bool CheckLobby;
        }
        private int version;
        private double armedAt = double.NaN;
        // A candidate fit is not permission to display a plane or play a cue.
        // Only a recent inlier of a confirmed trajectory extends the search.
        private double lastFit = double.NaN;
        private double confirmedAt = double.NaN;
        private double lobbyUntil = double.NegativeInfinity;
        private const double ArmLimit = 180, CoastLimit = 4, SearchLimit = 12;
        private readonly List<Sample> recovery = new List<Sample>();

        internal bool BeginScan(double now, out ScanContext context, bool minimap = true)
        {
            lock (sync)
            {
                context = new ScanContext();
                if (!NeedsTracking(now) || now < armedAt) return false;
                context.Version = version;
                context.CheckLobby = !Reliable(now);
                context.Map = Map;
                context.Origin = OriginMeters;
                context.Direction = Direction;
                context.Box = cachedMinimap;
                double prior;
                // The first observation from the other view should independently
                // confirm the position instead of inheriting the first view's bias.
                if ((seenMask & (minimap ? 1 : 2)) != 0 && TryPrior(now, out prior)) context.Prior = prior;
                return true;
            }
        }

        internal bool CommitScan(ScanContext context, double now, PlaneObservation obs)
        {
            lock (sync)
            {
                if (obs == null || context.Version != version || !NeedsTracking(now)) return false;
                if (now < lobbyUntil || !Observe(now, obs.S, obs.Source)) return false;
                if (!obs.MinimapBox.IsEmpty) cachedMinimap = obs.MinimapBox;
                return true;
            }
        }

        internal void LobbySeen(ScanContext context, double now)
        {
            lock (sync)
            {
                if (context.Version != version) return;
                version++;
                lobbyUntil = now + .35;
                ClearTrackLocked();
                lastFit = double.NaN;
                ResetCues();
            }
        }

        private void ResetCues()
        {
            if (SingleCue == null) return;
            SingleCue.LastEta = double.NaN;
            SingleCue.NextMark = 3;
        }

        private bool Reliable(double now)
        {
            return Locked && !double.IsNaN(confirmedAt) && recovery.Count == 0 &&
                now - lastFit <= CoastLimit && now >= lobbyUntil;
        }

        private int seenMask;
        private int rejectStreak;
        private double lastBeepTime = -10;
        private double lastArrival = double.NegativeInfinity;
        private ToneBank tones;

        internal PlaneTracker()
        {
            SourceLabel = "";
            LastObservedTime = double.NaN;
            LastObservedS = double.NaN;
        }

        internal bool HasTargets
        {
            get
            {
                lock (sync)
                {
                    if (!HasRoute) return false;
                    return SingleCue != null && SingleCue.Reachable;
                }
            }
        }

        internal bool NeedsTracking(double now)
        {
            lock (sync)
            {
                if (!HasTargets || double.IsNaN(armedAt)) return false;
                if (double.IsNaN(lastFit)) return now - armedAt < ArmLimit;
                if (now - lastFit > SearchLimit) return false;
                // End only on an observed passage. A guess that is already past
                // the target must leave time for an independent position check.
                if (!Locked || recovery.Count > 0 || double.IsNaN(confirmedAt) ||
                    lastFit - confirmedAt < 2) return true;
                double etaAtFit = (SingleCue.TargetS - PredictLocked(lastFit)) / SpeedMps;
                return etaAtFit > 0 || etaAtFit - (now - lastFit) > -6.0;
            }
        }

        internal void Reset()
        {
            lock (sync)
            {
                version++;
                armedAt = lastFit = double.NaN;
                lobbyUntil = double.NegativeInfinity;
                Map = null;
                HasRoute = false;
                SingleCue = null;
                ClearTrackLocked();
            }
        }

        private void ClearTrackLocked()
        {
            samples.Clear();
            if (SingleCue != null) SingleCue.ToArrival = double.NaN;
            recovery.Clear();
            cachedMinimap = Rectangle.Empty;
            Locked = false;
            confirmedAt = double.NaN;
            RefTime = RefS = SpeedMps = FitRms = 0;
            LastObservedTime = LastObservedS = double.NaN;
            SourceLabel = "";
            seenMask = 0;
            rejectStreak = 0;
            lastBeepTime = -10;
        }

        private static bool SameAxis(RoomMap m1, Point a1, Vector u1, RoomMap m2, Point a2, Vector u2)
        {
            if (m1 == null || m2 == null || m1 != m2) return false;
            if (Vector.Multiply(u1, u2) < 0.996) return false;
            double perp = Math.Abs(Vector.CrossProduct(a2 - a1, u1));
            return perp <= 80.0;
        }

        internal void Sync(Flight f)
        {
            lock (sync)
            {
                version++;
                if (f == null || f.View == null || f.Pending || !f.A.HasValue || !f.B.HasValue)
                {
                    if (f == null || f.View == null || !f.A.HasValue || !f.B.HasValue)
                    {
                        HasRoute = false;
                        SingleCue = null;
                        if (f == null || !f.Reacquiring) ClearTrackLocked();
                    }
                    return;
                }
                Point am = f.Coordinates(f.A.Value);
                Point bm = f.Coordinates(f.B.Value);
                Vector u = bm - am;
                if (u.Length < 1.0) return;
                u.Normalize();

                bool keepTrack = HasRoute && SameAxis(Map, OriginMeters, Direction, f.View.Map, am, u);
                double now = Clock();
                if (keepTrack && ((double.IsNaN(lastFit) && now - armedAt >= ArmLimit) ||
                    now - lastFit > CoastLimit || (samples.Count > 0 && now - LastObservedTime > CoastLimit))) keepTrack = false;
                recovery.Clear();
                if (!keepTrack)
                {
                    SingleCue = null;
                    lastFit = double.NaN;
                    Map = f.View.Map;
                    OriginMeters = am;
                    Direction = u;
                    HasRoute = true;
                    ClearTrackLocked();
                }
                else
                {
                    // Re-express existing S values if origin shifted along the same axis.
                    double shift = Vector.Multiply(am - OriginMeters, u);
                    if (Math.Abs(shift) > 1e-6)
                    {
                        for (int i = 0; i < samples.Count; i++)
                        {
                            var s = samples[i];
                            s.S -= shift;
                            samples[i] = s;
                        }
                        if (Locked) RefS -= shift;
                        if (!double.IsNaN(LastObservedS)) LastObservedS -= shift;
                    }
                    OriginMeters = am;
                    Direction = u;
                }

                if (!f.Target.HasValue || f.Reacquiring)
                {
                    if (!f.Target.HasValue) { SingleCue = null; }
                    return;
                }

                armedAt = now;
                Result ans = f.Answer;
                SingleCue = ans != null ? MakeCue(f, ans, SingleCue) : null;
            }
        }

        private JumpCue MakeCue(Flight f, Result r, JumpCue prev)
        {
            if (r == null || !r.ReachesCircle) return new JumpCue { Radius = r == null ? 0 : r.Radius, Reachable = false };
            Point jm = f.Coordinates(r.Jump);
            double s = Vector.Multiply(jm - OriginMeters, Direction);
            bool same = prev != null && prev.Reachable && prev.Radius == r.Radius && Math.Abs(prev.TargetS - s) < 15.0;
            return new JumpCue
            {
                Radius = r.Radius,
                CruiseKmh = r.CruiseKmh,
                IsOptimal = r.IsOptimal,
                TargetS = s,
                Reachable = true,
                LastEta = same ? prev.LastEta : double.NaN,
                NextMark = same ? prev.NextMark : 3,
                CorrectedAt = same ? prev.CorrectedAt : 0,
                FromArrival = same ? prev.FromArrival : 0,
                ToArrival = same ? prev.ToArrival : double.NaN
            };
        }

        // Keep a separate hypothesis. A single bad match, a stationary marker
        // or motion on the ground must never replace a good flight.
        private bool Recover(double time, double position, string source)
        {
            if (recovery.Count > 0)
            {
                Sample last = recovery[recovery.Count - 1];
                double dt = time - last.T;
                if (dt <= 0.04) return false;
                double ds = position - last.S;
                if (dt > 1.5 || ds < MinSpeed * dt - 35 || ds > MaxSpeed * dt + 35)
                    recovery.Clear();
            }
            recovery.Add(new Sample { T = time, S = position, Source = source });
            if (recovery.Count > 8) recovery.RemoveAt(0);
            Sample first = recovery[0];
            double span = time - first.T;
            if (recovery.Count < 4 || span < 1.0) return false;
            double speed = (position - first.S) / span;
            if (speed < MinSpeed || speed > MaxSpeed) { recovery.RemoveAt(0); return false; }
            for (int i = 1; i < recovery.Count - 1; i++)
            {
                Sample sample = recovery[i];
                if (Math.Abs(sample.S - first.S - (sample.T - first.T) * speed) > 35)
                { recovery.RemoveAt(0); return false; }
            }

            // Apply the same robust fit and inlier gates as a cold lock.
            var candidate = new PlaneTracker();
            candidate.samples.AddRange(recovery);
            candidate.Map = Map;
            candidate.RefitLocked();
            if (!candidate.Reliable(time)) return false;
            ClearTrackLocked();
            samples.AddRange(candidate.samples);
            foreach (Sample sample in samples) seenMask |= sample.Source == "小地图" ? 1 : 2;
            LastObservedTime = time;
            LastObservedS = position;
            RefitLocked();
            return true;
        }

        internal bool Observe(double timeSeconds, double sMeters, string source)
        {
            lock (sync)
            {
                if (!HasRoute || double.IsNaN(timeSeconds) || double.IsInfinity(timeSeconds) ||
                    double.IsNaN(sMeters) || double.IsInfinity(sMeters)) return false;
                if (samples.Count > 0 && timeSeconds <= samples[samples.Count - 1].T + 0.04) return false;
                if (recovery.Count > 0 && timeSeconds < recovery[recovery.Count - 1].T) return false;

                if (Locked)
                {
                    double pred = PredictLocked(timeSeconds);
                    double dt = timeSeconds - LastObservedTime;
                    double instV = (sMeters - LastObservedS) / dt;
                    if (Math.Abs(sMeters - pred) > 160.0 ||
                        (dt >= 0.45 && dt <= 3.0 && (instV < MinSpeed * 0.72 || instV > MaxSpeed * 1.25)))
                        return Recover(timeSeconds, sMeters, source);
                    recovery.Clear();
                    if (dt > CoastLimit || (!double.IsNaN(confirmedAt) && timeSeconds - lastFit > CoastLimit))
                        ClearTrackLocked();
                }
                else if (samples.Count > 0)
                {
                    double dtPrev = timeSeconds - samples[samples.Count - 1].T;
                    double dsPrev = sMeters - samples[samples.Count - 1].S;
                    if (dtPrev>=CoastLimit || (samples.Count==1 && (dsPrev < -60 || dsPrev > MaxSpeed*dtPrev+60)))
                    {
                        // Also cover the 250 ms map-to-minimap handoff.
                        ClearTrackLocked();
                    }
                    else if (dtPrev > 0.3 && dtPrev < 4.0)
                    {
                        double v = dsPrev / dtPrev;
                        if (v < MinSpeed * 0.5 || v > MaxSpeed * 1.5)
                        {
                            // Keep only the fresh sample if the previous one was a lone cold glitch.
                            if (samples.Count == 1) ClearTrackLocked();
                            else
                            {
                                rejectStreak++;
                                if (rejectStreak >= 3) ClearTrackLocked();
                                else return false;
                            }
                        }
                    }
                }

                rejectStreak = 0;
                samples.Add(new Sample { T = timeSeconds, S = sMeters, Source = source });
                LastObservedTime = timeSeconds;
                LastObservedS = sMeters;
                if (source == "小地图") seenMask |= 1;
                else if (source == "大地图") seenMask |= 2;

                // Keep sliding window of recent 12s and at most 28 observations.
                while (samples.Count > 28 || (samples.Count > 6 && timeSeconds - samples[0].T > 12.0))
                    samples.RemoveAt(0);

                RefitLocked();
                return true;
            }
        }

        // Only the 8 km maps have been calibrated. The prior is never used to
        // validate motion: the raw observations must pass all lock gates first.
        private void UpdatePrediction(double now)
        {
            const double nominal = 140.0;
            int end = inliers.Count-1, first = end;
            while (first > 0 && now-inliers[first-1].T <= 3.75 &&
                inliers[first].T-inliers[first-1].T <= .65 &&
                inliers[first-1].Source == inliers[end].Source) first--;
            double span = now-inliers[first].T;
            double speed = double.IsNaN(confirmedAt) ? nominal : SpeedMps;
            // Require sustained motion within one view before changing speed.
            // A positional step when the map closes is not acceleration.
            if (span >= 3.0 && end-first >= 8)
            {
                int mid = (first+end)/2;
                double early = (inliers[mid].S-inliers[first].S)/(inliers[mid].T-inliers[first].T);
                double late = (inliers[end].S-inliers[mid].S)/(now-inliers[mid].T);
                double measured = (inliers[end].S-inliers[first].S)/span;
                if (Math.Abs(early-late) <= 18 && measured >= MinSpeed && measured <= MaxSpeed)
                {
                    double weight = Math.Abs(measured-nominal) <= 8 ? .10 : .30;
                    speed += (measured-speed)*weight;
                }
            }
            // Re-anchor at the median projected position. Reuse the fit scratch
            // space and avoid letting one stale or off-plane frame move the cue.
            intercepts.Clear();
            for (int i=end; i>=0 && now-inliers[i].T <= 3.75; i--)
                intercepts.Add(inliers[i].S+speed*(now-inliers[i].T));
            intercepts.Sort();
            int k=intercepts.Count/2;
            RefS=(intercepts[k]+intercepts[(intercepts.Count-1)/2])*.5;
            RefTime=now;
            SpeedMps=speed;
        }

        private void RefitLocked()
        {
            int n = samples.Count;
            if (n < 3) return;
            double span = samples[n - 1].T - samples[0].T;
            if (span < 1.0) return;

            // Pairwise Theil-Sen median velocity resists isolated outliers.
            slopes.Clear();
            for (int i = 0; i < n; i++)
            for (int j = i + 1; j < n; j++)
            {
                double dt = samples[j].T - samples[i].T;
                if (dt < 0.35) continue;
                slopes.Add((samples[j].S - samples[i].S) / dt);
            }
            if (slopes.Count == 0) return;
            slopes.Sort();
            double medV = slopes[slopes.Count / 2];
            if (medV < MinSpeed || medV > MaxSpeed) return;

            double t0 = samples[0].T;
            intercepts.Clear();
            for (int i = 0; i < n; i++) intercepts.Add(samples[i].S - medV * (samples[i].T - t0));
            intercepts.Sort();
            double medB = intercepts[n / 2];

            // Ordinary least squares on inliers within 55 m of the robust line.
            double st = 0, ss = 0, stt = 0, sts = 0;
            int cnt = 0;
            double minT = double.MaxValue, maxT = double.MinValue;
            inliers.Clear();
            for (int i = 0; i < n; i++)
            {
                double dt = samples[i].T - t0;
                double res = Math.Abs(samples[i].S - (medB + medV * dt));
                if (res > 55.0) continue;
                inliers.Add(samples[i]);
                st += dt; ss += samples[i].S; stt += dt * dt; sts += dt * samples[i].S;
                cnt++;
                if (dt < minT) minT = dt;
                if (dt > maxT) maxT = dt;
            }
            // An older subset can still fit perfectly while all new frames are bad.
            if (cnt < 3 || maxT - minT < 1.0 || inliers[cnt-1].T != samples[n-1].T) return;
            double denom = cnt * stt - st * st;
            if (denom < 1e-6) return;
            double v = (cnt * sts - st * ss) / denom;
            double b = (ss - v * st) / cnt;
            if (v < MinSpeed || v > MaxSpeed) return;

            double sq = 0;
            for (int i = 0; i < inliers.Count; i++)
            {
                double err = inliers[i].S - (b + v * (inliers[i].T - t0));
                sq += err * err;
            }
            double rms = Math.Sqrt(sq / inliers.Count);
            if (rms > 40.0) return;
            int mini = 0;
            int forward = 0;
            for (int i = 0; i < cnt; i++)
            {
                if (inliers[i].Source == "小地图") mini++;
                if (i > 0 && inliers[i].S > inliers[i-1].S + 4) forward++;
            }
            // The minimap detector already requires the centered aircraft and wake.
            // On the big map, reject moving labels, zoom jitter and the static route icon.
            bool confirmed = mini >= 2 || (cnt >= 6 && maxT - minT >= 1.5 &&
                forward * 4 >= (cnt - 1) * 3 && rms <= 22 &&
                (Map != null && Map.Cells < 8 || (v >= 90 && v <= 200)));

            if (!confirmed && !double.IsNaN(confirmedAt)) return;
            Locked = true;
            if (confirmed && Map != null && Map.Cells == 8)
                UpdatePrediction(inliers[cnt-1].T);
            else
            {
                RefTime = t0 + st / cnt;
                RefS = ss / cnt;
                SpeedMps = v;
            }
            FitRms = rms;
            if (confirmed)
            {
                lastFit = inliers[cnt-1].T;
                if (SingleCue != null && SingleCue.Reachable)
                    SingleCue.Adjust(lastFit,lastFit+(SingleCue.TargetS-PredictLocked(lastFit))/SpeedMps);
                if (double.IsNaN(confirmedAt))
                {
                    confirmedAt = lastFit;
                    // A replacement trajectory can put a previously consumed cue
                    // well ahead. Keep the debounce for small timing corrections.
                    JumpCue cue = SingleCue;
                    if (cue != null && cue.Reachable)
                    {
                        double eta = (cue.TargetS - PredictLocked(lastFit)) / SpeedMps;
                        if (eta > 1.0 || (eta > 0 && cue.NextMark < 0 && lastFit - lastArrival > 1.0))
                        {
                            cue.NextMark = 3;
                            cue.LastEta = double.NaN;
                        }
                    }
                }
            }
            SourceLabel = seenMask == 3 ? "双源" : seenMask == 1 ? "小地图" : seenMask == 2 ? "大地图" : "";
        }

        private double PredictLocked(double now)
        {
            return RefS + SpeedMps * (now - RefTime);
        }

        internal bool TryPredict(double now, out double sMeters, out double speedMps, out Point mapMeters)
        {
            lock (sync)
            {
                if (!Reliable(now) || !HasRoute)
                {
                    sMeters = speedMps = 0;
                    mapMeters = new Point();
                    return false;
                }
                sMeters = PredictLocked(now);
                speedMps = SpeedMps;
                mapMeters = OriginMeters + Direction * sMeters;
                return true;
            }
        }

        internal bool TryPrior(double now, out double sMeters)
        {
            lock (sync)
            {
                // A narrow prior can make the wrong patch of terrain match itself.
                // Independently check atypical fits and any disputed lock.
                if (Reliable(now) && SpeedMps >= 90 && SpeedMps <= 200 && now - lastFit < 1.25)
                { sMeters = PredictLocked(now); return true; }
                // Before a velocity fit, search the whole route. A single false hit
                // must not constrain every subsequent frame to the wrong terrain.
                sMeters = 0;
                return false;
            }
        }

        internal sealed class Snapshot
        {
            internal bool HasRoute, HasTargets, Locked;
            internal double SpeedMps, PlaneS;
            internal Point PlaneMapMeters;
            internal string Source;
            internal bool HasSingle, SingleOptimal;
            internal int SingleRadius, SingleCruiseKmh;
            internal double SingleEta;
        }

        private double Remaining(double now)
        {
            if (double.IsNaN(SingleCue.ToArrival) || now < SingleCue.CorrectedAt)
                return (SingleCue.TargetS-PredictLocked(now))/SpeedMps;
            return SingleCue.Arrival(now)-now;
        }

        // Deliberately discard events missed while another app was in front.
        internal void SkipPastCues(double now)
        {
            lock (sync)
            {
                if (SingleCue != null && SingleCue.Reachable)
                {
                    SingleCue.LastEta = Reliable(now) ? Remaining(now) : double.NaN;
                    if (SingleCue.LastEta <= ArrivalLead) SingleCue.NextMark = -1;
                }
            }
        }

        internal Snapshot Step(double now, bool triggerAudio)
        {
            int mark = -1;
            Snapshot snap;
            lock (sync)
            {
                snap = new Snapshot
                {
                    HasRoute = HasRoute,
                    HasTargets = HasTargets,
                    Locked = Reliable(now),
                    SpeedMps = SpeedMps,
                    Source = SourceLabel,
                    SingleEta = double.NaN
                };
                if (snap.Locked && HasRoute)
                {
                    snap.PlaneS = PredictLocked(now);
                    snap.PlaneMapMeters = OriginMeters + Direction * snap.PlaneS;
                }
                if (snap.HasTargets)
                {
                    snap.HasSingle = true;
                    snap.SingleRadius = SingleCue.Radius;
                    snap.SingleOptimal = SingleCue.IsOptimal;
                    snap.SingleCruiseKmh = SingleCue.CruiseKmh;
                    if (snap.Locked)
                    {
                        snap.SingleEta = Remaining(now);
                        // Painting and previews must never consume audio edges.
                        if (triggerAudio) mark = TakeMarkLocked(SingleCue, snap.SingleEta, now);
                    }
                }
            }
            if (mark >= 0)
            {
                if (OnBeep != null) OnBeep(snap.SingleRadius, mark);
                else if (SoundEnabled)
                {
                    PrepareAudio();
                    if (tones != null) tones.Play(mark == 0);
                }
            }
            return snap;
        }

        // Match the visual edge and allow for dispatch/playback latency.
        internal const double ArrivalLead = .08;
        private int TakeMarkLocked(JumpCue cue, double eta, double now)
        {
            double prev = cue.LastEta;
            cue.LastEta = eta;
            if (eta < -1.0 || prev < eta) return -1;
            // If the first reliable frame just missed a tick, still sound it.
            // Never announce an already passed target on first acquisition.
            if (double.IsNaN(prev))
            {
                if (eta <= 0) return -1;
                prev = eta + .25;
            }
            // Most recent crossing wins. Arrival takes priority over a late 1s tick.
            for (int mark = 0; mark <= cue.NextMark; mark++)
            {
                double edge = mark == 0 ? ArrivalLead : mark;
                if (prev <= edge || eta > edge) continue;
                cue.NextMark = mark - 1;
                if (mark != 0 && now - lastBeepTime < 0.25) return -1;
                if (mark == 0) lastArrival = now;
                lastBeepTime = now;
                return mark;
            }
            return -1;
        }

        internal static string FormatEta(double eta)
        {
            if (double.IsNaN(eta)) return "--";
            if (eta <= -0.15) return "已过";
            if (eta <= ArrivalLead) return "跳!";
            return eta < 10 ? eta.ToString("0.0") + "s" : Math.Ceiling(eta).ToString("0") + "s";
        }

        internal void PrepareAudio()
        {
            if (tones == null && SoundEnabled && OnBeep == null)
                try { tones = new ToneBank(); }
                catch (Exception ex) { Trace.WriteLine(ex.Message); }
        }

        internal void Dispose()
        {
            if (tones != null) { tones.Dispose(); tones = null; }
        }
    }

    // Visual detectors for plane position on both the bottom-right minimap and the open big map.
    internal static class PlaneScan
    {
        private static bool IsRed(int r, int g, int b)
        {
            return r >= 102 && r - g >= 58 && r - b >= 51 && g <= 116 && b < 128 && Math.Abs(g - b) < 57;
        }
        private static bool IsBrightWhite(int r, int g, int b, int minV, int maxDiff)
        {
            int v = (r * 2 + g * 5 + b) >> 3;
            return v >= minV && Math.Abs(r - g) < maxDiff && Math.Abs(b - g) < maxDiff;
        }

        // Hot buffers are owned by the scanning thread. No bitmap or frame
        // reference escapes the scan, including during a watcher handoff.
        [ThreadStatic] private static byte[] pixels, grayscale;
        [ThreadStatic] private static int[] integral, probeX, probeY, gradientX, gradientY;
        internal static void ReleaseBuffers()
        {
            pixels = grayscale = lobbyPixels = null;
            integral = probeX = probeY = gradientX = gradientY = null;
        }

        private static T[] Reserve<T>(ref T[] buffer, int length)
        {
            if (buffer == null || buffer.Length < length) buffer = new T[length];
            return buffer;
        }

        // Read BGR32 pixels of a bitmap once into a byte buffer.
        internal static byte[] ReadBgr(Bitmap bmp, out int stride)
        {
            int w = bmp.Width, h = bmp.Height;
            stride = w * 4;
            byte[] buf = Reserve(ref pixels, stride * h);
            BitmapData data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            try
            {
                if (data.Stride == stride) Marshal.Copy(data.Scan0, buf, 0, stride * h);
                else for (int y = 0; y < h; y++)
                    Marshal.Copy(IntPtr.Add(data.Scan0, data.Stride * y), buf, y * stride, stride);
            }
            finally { bmp.UnlockBits(data); }
            return buf;
        }

        // Fixed HUD geometry, independent of world-map zoom. Require the centered
        // separator AND text above AND large numerals below, not just a white line.
        internal static Rectangle LobbyArea(int w, int h)
        {
            double scale = h / 1080.0;
            int half = (int)Math.Round(100 * scale);
            return new Rectangle(w / 2 - half, (int)Math.Round(h * .55833) - (int)Math.Round(38 * scale),
                half * 2, (int)Math.Round(112 * scale));
        }

        [ThreadStatic] private static byte[] lobbyPixels;
        internal static bool HasLobbyCountdown(Bitmap bmp, bool cropped = false)
        {
            Rectangle area = cropped ? new Rectangle(0, 0, bmp.Width, bmp.Height) : LobbyArea(bmp.Width, bmp.Height);
            int w = area.Width, h = area.Height;
            if (w < 70 || area.Left < 0 || area.Bottom > bmp.Height) return false;
            byte[] buf = Reserve(ref lobbyPixels, w * h * 4);
            BitmapData data = bmp.LockBits(area, ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            try
            {
                for (int y = 0; y < h; y++)
                    Marshal.Copy(IntPtr.Add(data.Scan0, data.Stride * y), buf, y*w*4, w*4);
            }
            finally { bmp.UnlockBits(data); }

            int line = 0, text = 0, digits = 0;
            for (int y = 0; y < h; y++)
            {
                int count = 0;
                for (int x = 0; x < w; x++)
                {
                    int i = (y*w+x)*4;
                    if (!IsBrightWhite(buf[i+2], buf[i+1], buf[i], 174, 42)) continue;
                    count++;
                    if (y > h*.43 && x > w*.33 && x < w*.67) digits++;
                }
                if (y < h*.27) text += count;
                if (y >= h*.29 && y <= h*.40) line = Math.Max(line,count);
            }
            return line >= w*.35 && text >= w*h*.016 && digits >= w*h*.012;
        }

        // Detect plane on an open big map along the already-known screen route A -> B.
        internal static PlaneObservation ReadBigMap(Bitmap bmp, Placement view, Vector offset,
            Point originMeters, Vector dirMeters, double? priorS)
        {
            if (bmp == null || view == null || view.Map == null || view.Side <= 0) return null;
            int w = bmp.Width, h = bmp.Height, stride;
            byte[] bgra = ReadBgr(bmp, out stride);
            double mapMeters = view.Map.Cells * 1000.0;
            double pxPerMeter = view.Side / mapMeters;
            if (pxPerMeter <= 0) return null;

            // Convert originMeters -> screen pixels inside bmp.
            Point originPx = new Point(
                view.X + view.Side * (originMeters.X / mapMeters) + offset.X,
                view.Y + view.Side * (originMeters.Y / mapMeters) + offset.Y);
            Vector u = dirMeters;
            Vector n = new Vector(-u.Y, u.X);

            // Clip route line against bitmap bounds [24..w-24] x [24..h-24].
            double tMin = -2.0 * (w + h), tMax = 2.0 * (w + h);
            if (!ClipAxis(originPx.X, u.X, 24, w - 24, ref tMin, ref tMax)) return null;
            if (!ClipAxis(originPx.Y, u.Y, 24, h - 24, ref tMin, ref tMax)) return null;
            if (tMax - tMin < 60) return null;

            if (priorS.HasValue)
            {
                double pt = priorS.Value * pxPerMeter;
                double win = Math.Max(220, 450 * pxPerMeter);
                double lo = Math.Max(tMin, pt - win), hi = Math.Min(tMax, pt + win);
                if (hi - lo >= 40) { tMin = lo; tMax = hi; }
            }

            double unit = Math.Min(w, h) / 1080.0;
            int daMax = Math.Max(6, (int)Math.Round(10 * unit));
            int dpMin = Math.Max(6, (int)Math.Round(8 * unit));
            int dpMax = Math.Max(16, (int)Math.Round(28 * unit));
            int step = Math.Max(1, (int)Math.Round(2 * unit));
            int lookStart = Math.Max(16, (int)Math.Round(20 * unit));
            int lookEnd = Math.Max(80, (int)Math.Round(135 * unit));

            double bestScore = 0;
            double bestT = 0;
            int bestWl = 0, bestWr = 0;

            for (double t = tMin; t <= tMax; t += Math.Max(1, step))
            {
                double cx = originPx.X + u.X * t;
                double cy = originPx.Y + u.Y * t;
                int wl = 0, wr = 0;
                for (int da = -daMax; da <= daMax; da += step)
                for (int dp = dpMin; dp <= dpMax; dp += step)
                {
                    int xl = (int)Math.Round(cx + u.X * da + n.X * dp);
                    int yl = (int)Math.Round(cy + u.Y * da + n.Y * dp);
                    if (xl >= 0 && xl < w && yl >= 0 && yl < h)
                    {
                        int idx = yl * stride + xl * 4;
                        if (IsBrightWhite(bgra[idx + 2], bgra[idx + 1], bgra[idx], 195, 42)) wl++;
                    }
                    int xr = (int)Math.Round(cx + u.X * da - n.X * dp);
                    int yr = (int)Math.Round(cy + u.Y * da - n.Y * dp);
                    if (xr >= 0 && xr < w && yr >= 0 && yr < h)
                    {
                        int idx = yr * stride + xr * 4;
                        if (IsBrightWhite(bgra[idx + 2], bgra[idx + 1], bgra[idx], 195, 42)) wr++;
                    }
                }
                if (wl < 3 || wr < 3 || wl + wr < 12) continue;

                // Check red ahead and white solid (no red) behind along the route, skipping center +/-1px if overlaid.
                int aheadR = 0, behindR = 0, behindW = 0;
                for (int d = lookStart; d <= lookEnd; d += Math.Max(2, step))
                {
                    for (int side = -4; side <= 4; side++)
                    {
                        int xa = (int)Math.Round(cx + u.X * d + n.X * side);
                        int ya = (int)Math.Round(cy + u.Y * d + n.Y * side);
                        if (xa >= 0 && xa < w && ya >= 0 && ya < h)
                        {
                            int idx = ya * stride + xa * 4;
                            if (IsRed(bgra[idx + 2], bgra[idx + 1], bgra[idx])) { aheadR++; break; }
                        }
                    }
                    for (int side = -4; side <= 4; side++)
                    {
                        int xb = (int)Math.Round(cx - u.X * d + n.X * side);
                        int yb = (int)Math.Round(cy - u.Y * d + n.Y * side);
                        if (xb >= 0 && xb < w && yb >= 0 && yb < h)
                        {
                            int idx = yb * stride + xb * 4;
                            if (IsRed(bgra[idx + 2], bgra[idx + 1], bgra[idx])) { behindR++; break; }
                            if (IsBrightWhite(bgra[idx + 2], bgra[idx + 1], bgra[idx], 165, 42)) { behindW++; break; }
                        }
                    }
                }
                if (behindR > 3 || aheadR < 3 || aheadR <= behindR * 2 || behindW < 6) continue;

                double sc = Math.Min(wl, wr) * 2.5 + (wl + wr) * 0.4 + Math.Min(aheadR, 20) * 1.2 + Math.Min(behindW, 30) * 0.4 - behindR * 8.0;
                if (sc > bestScore)
                {
                    bestScore = sc;
                    bestT = t;
                    bestWl = wl;
                    bestWr = wr;
                }
            }

            if (bestScore < 28 || Math.Min(bestWl, bestWr) < 3) return null;
            // A broad search window can score equally well anywhere over a
            // wing. Refine along the axis using only symmetric outer wings.
            int strongest=0;
            double peak=bestT;
            for (int da=-daMax; da<=daMax; da++)
            {
                double px=originPx.X+u.X*(bestT+da), py=originPx.Y+u.Y*(bestT+da);
                int left=0, right=0;
                for(int dp=dpMax/2; dp<=dpMax; dp++)
                for(int sign=-1; sign<=1; sign+=2)
                {
                    int x=(int)Math.Round(px+sign*n.X*dp), y=(int)Math.Round(py+sign*n.Y*dp);
                    if(x<0 || x>=w || y<0 || y>=h) continue;
                    int k=y*stride+x*4;
                    if(IsBrightWhite(bgra[k+2],bgra[k+1],bgra[k],210,36))
                    {
                        if(sign<0) left++; else right++;
                    }
                }
                int pair=Math.Min(left,right);
                if(pair>strongest || (pair==strongest && Math.Abs(da)<Math.Abs(peak-bestT)))
                { strongest=pair; peak=bestT+da; }
            }
            if(strongest>=dpMax/5) bestT=peak;
            return new PlaneObservation
            {
                S = bestT / pxPerMeter,
                Score = bestScore,
                Source = "大地图"
            };
        }

        private static bool ClipAxis(double o, double d, double lo, double hi, ref double tMin, ref double tMax)
        {
            if (Math.Abs(d) < 1e-8) return o >= lo && o <= hi;
            double a = (lo - o) / d, b = (hi - o) / d;
            if (a > b) { double tmp = a; a = b; b = tmp; }
            if (a > tMin) tMin = a;
            if (b < tMax) tMax = b;
            return tMax >= tMin;
        }

        // Detect plane on the bottom-right minimap (either a full-screen frame or a bottom-right ROI crop).
        // roiOffset is the top-left of bmp inside the full monitor area; fullHeight is the monitor height.
        internal static PlaneObservation ReadMinimap(Bitmap bmp, int fullHeight, RoomMap map,
            Point originMeters, Vector dirMeters, Rectangle cachedBox, double? priorS)
        {
            if (bmp == null || map == null || fullHeight < 480) return null;
            int w = bmp.Width, h = bmp.Height, stride;
            byte[] bgra = ReadBgr(bmp, out stride);
            byte[] grey = Reserve(ref grayscale, w * h);
            for (int y = 0; y < h; y++)
            {
                int row = y * stride, gRow = y * w;
                for (int x = 0; x < w; x++)
                {
                    int i = row + x * 4;
                    grey[gRow + x] = (byte)((bgra[i + 2] * 2 + bgra[i + 1] * 5 + bgra[i]) >> 3);
                }
            }

            // At the edge of the world the enlarged HUD stops scrolling, so the
            // plane can be displaced from the square center. Take an 8-cell
            // patch about the marker instead of matching arbitrary grid lines.
            bool markerFound=false;
            Rectangle box = map.Cells == 8 ? ExpandedAircraftPatch(bgra,stride,w,h,fullHeight,dirMeters,out markerFound) : Rectangle.Empty;
            // A player marker without wings means we have left the aircraft.
            // Do not let the border search recenter on a departing plane.
            if (markerFound && box.IsEmpty) return null;
            bool aircraftPatch = !box.IsEmpty;
            if (!aircraftPatch && !cachedBox.IsEmpty && cachedBox.X >= 0 && cachedBox.Y >= 0 &&
                cachedBox.Right <= w && cachedBox.Y + (int)(cachedBox.Height * 0.72) <= h)
            {
                if (VerifyBoxBorder(grey, w, h, cachedBox, fullHeight))
                    box = cachedBox;
            }
            if (box.IsEmpty)
                box = FindMinimapBox(bgra, stride, grey, w, h, fullHeight, dirMeters);
            if (box.IsEmpty) return null;

            // Verify player is still on the plane centered on the minimap.
            int aheadR, behindR, behindW, wl, wr;
            if (!aircraftPatch)
            {
                CheckOnPlane(bgra, stride, w, h, box, dirMeters, out aheadR, out behindR, out behindW, out wl, out wr);
                if (aheadR < 16 || behindR > 4 || behindW < 40 || Math.Min(wl, wr) < 3 || wl + wr < 12)
                    return null;
            }

            // Taego 43644: expanded in-flight map spans 14 grid cells (459 px at 1080p).
            bool enlarged = map.Cells == 8 && box.Width > fullHeight * 0.34;
            double spanMeters = enlarged ? 1400.0 : map.Cells <= 2 ? 400.0 : 800.0;
            int mx = box.X + 1, my = box.Y + 1;
            int mw = Math.Min(box.Width - 2, w - mx);
            int mh = Math.Min(box.Height - 2, h - my);
            if (mw < 120 || mh < 120) return null;

            double mapMeters = map.Cells * 1000.0;
            // Effective square side of the whole map at minimap zoom.
            double fullMapSidePx = box.Width * (mapMeters / spanMeters);
            // Integral image of the minimap patch (top 72% safe from bottom overlays).
            int usableH = Math.Min(mh, (int)(box.Width * 0.76));
            int pitch = mw + 1;
            int[] sums = Reserve(ref integral, pitch * (usableH + 1));
            Array.Clear(sums, 0, pitch);
            for (int y = 0; y < usableH; y++)
            {
                int src = (my + y) * w + mx;
                int dst = y * pitch + 1;
                sums[dst + pitch - 1] = 0;
                int rowSum = 0;
                for (int x = 0; x < mw; x++, dst++)
                {
                    rowSum += grey[src + x];
                    sums[dst + pitch] = sums[dst] + rowSum;
                }
            }

            double bestScore;
            double bestS = MatchMinimapAlongRoute(sums, mw, usableH, box.Width, fullMapSidePx,
                map, originMeters, dirMeters, priorS, out bestScore);

            // If primary span did not lock strongly, check grid-estimated / alternative spans (600, 400, 1000).
            if (bestScore < 0.70)
            {
                double est = EstimateSpanMeters(grey, w, h, box, map.Cells);
                double[] alts = enlarged ? new[] { est, 800.0, 1000.0, 1200.0 } : map.Cells <= 2 ? new[] { est, 600.0, 800.0 } : new[] { est, 600.0, 1000.0, 400.0 };
                foreach (double alt in alts)
                {
                    if (Math.Abs(alt - spanMeters) < 40) continue;
                    double altSide = box.Width * (mapMeters / alt);
                    double sc;
                    double s = MatchMinimapAlongRoute(sums, mw, usableH, box.Width, altSide,
                        map, originMeters, dirMeters, priorS, out sc);
                    if (sc > bestScore + 0.05) { bestScore = sc; bestS = s; }
                }
            }

            double threshold = priorS.HasValue ? 0.56 : 0.65;
            if (bestScore < threshold) return null;

            return new PlaneObservation
            {
                S = bestS,
                Score = bestScore,
                Source = "小地图",
                MinimapBox = aircraftPatch ? Rectangle.Empty : box
            };
        }

        private static Rectangle ExpandedAircraftPatch(byte[] pixels, int stride, int w, int h, int height, Vector axis, out bool markerFound)
        {
            markerFound=false;
            int cx = w - (int)Math.Round(height * .242);
            int cy = h - (int)Math.Round(height * .239);
            int side = (int)Math.Round(height * .243);
            if (cx < side/2 || cx+side/16>=w || cy < side/2 || cy + side/3 >= h) return Rectangle.Empty;
            int hits = 0, sx = 0, sy = 0;
            for (int y=cy-side/3; y<=cy+side/3; y++)
            for (int x=cx-side/16; x<=cx+side/16; x++)
            {
                int i=y*stride+x*4;
                if (pixels[i+2]<190 || pixels[i+1]<175 || pixels[i]>110) continue;
                hits++; sx+=x; sy+=y;
            }
            if (hits<side*side*.001 || hits>side*side*.008) return Rectangle.Empty;
            var box=new Rectangle(sx/hits-side/2,sy/hits-side/2,side,side);
            if (box.X<0 || box.Y<0 || box.Right>w || box.Bottom>h) return Rectangle.Empty;
            markerFound=true;
            int ahead,red,white,left,right;
            CheckOnPlane(pixels,stride,w,h,box,axis,out ahead,out red,out white,out left,out right);
            if (ahead<16 || red>4 || Math.Min(left,right)<12) return Rectangle.Empty;
            // Before crossing the route start there is no long white wake yet.
            // Require both wings and the bright round start marker on the axis.
            if (white<40)
            {
                int disk=0;
                for(int along=-side/5; along<=side/5; along+=2)
                {
                    int x=sx/hits+(int)Math.Round(along*axis.X);
                    int y=sy/hits+(int)Math.Round(along*axis.Y);
                    int dp=side/30;
                    int off=((int)Math.Round(axis.X*dp))*stride-((int)Math.Round(axis.Y*dp))*4;
                    int k=y*stride+x*4;
                    if (pixels[k+off]>205 && pixels[k+off+1]>205 && pixels[k+off+2]>205 &&
                        pixels[k-off]>205 && pixels[k-off+1]>205 && pixels[k-off+2]>205) disk++;
                }
                if (disk<side/35) return Rectangle.Empty;
            }
            return box;
        }

        private static int RidgeAt(byte[] grey, int w, int x, int y, int d, bool vertical)
        {
            int c = grey[y * w + x];
            int a = vertical ? grey[y * w + x - d] - c : grey[(y - d) * w + x] - c;
            int b = vertical ? grey[y * w + x + d] - c : grey[(y + d) * w + x] - c;
            if (a <= 0 || b <= 0) return 0;
            return Math.Min(36, Math.Min(a, b));
        }

        private static bool VerifyBoxBorder(byte[] grey, int w, int h, Rectangle box, int fullHeight)
        {
            int d = Math.Max(2, (int)Math.Round(fullHeight / 500.0));
            int xl = box.X, xr = box.Right, yt = box.Y;
            if (xl < d || xr >= w - d || yt < d) return false;
            int sy = Math.Min(h - yt - d, (int)(box.Height * 0.68));
            if (sy < 60) return false;

            double topR = 0, leftR = 0, rightR = 0;
            double topM = 0, leftM = 0, rightM = 0;
            int cntH = 0, cntV = 0;
            for (int x = xl + 4; x <= xr - 4; x += 2)
            {
                topR += RidgeAt(grey, w, x, yt, d, false);
                topM += grey[yt * w + x];
                cntH++;
            }
            for (int y = yt + 4; y < yt + sy; y += 2)
            {
                leftR += RidgeAt(grey, w, xl, y, d, true);
                rightR += RidgeAt(grey, w, xr, y, d, true);
                leftM += grey[y * w + xl];
                rightM += grey[y * w + xr];
                cntV++;
            }
            if (cntH < 20 || cntV < 20) return false;
            double t = topR / cntH, l = leftR / cntV, r = rightR / cntV;
            int strong = (t >= 1.6 ? 1 : 0) + (l >= 1.6 ? 1 : 0) + (r >= 1.2 ? 1 : 0);
            return strong >= 2 && t >= 0.9 && l >= 0.8 && r >= 0.45 &&
                   topM / cntH < 90 && leftM / cntV < 90 && rightM / cntV < 90;
        }

        private static Rectangle FindMinimapBox(byte[] bgra, int stride, byte[] grey, int w, int h,
            int fullHeight, Vector u)
        {
            int rs = Math.Min(Math.Min(w, h), (int)(fullHeight * 0.48));
            int rx0 = w - rs, ry0 = h - rs;
            int d = Math.Max(2, (int)Math.Round(fullHeight / 500.0));
            int minS = (int)(fullHeight * 0.20), maxS = (int)(fullHeight * 0.44);

            double[] colS = new double[rs];
            double[] rowS = new double[rs];
            for (int y = d; y < rs - d; y++)
            {
                int gy = ry0 + y;
                double rSum = 0;
                for (int x = d; x < rs - d; x++)
                {
                    int gx = rx0 + x;
                    int vr = RidgeAt(grey, w, gx, gy, d, true);
                    int hr = RidgeAt(grey, w, gx, gy, d, false);
                    colS[x] += vr;
                    rSum += hr;
                }
                rowS[y] = rSum / Math.Max(1, rs - 2 * d);
            }
            for (int x = d; x < rs - d; x++) colS[x] /= Math.Max(1, rs - 2 * d);

            var rPeaks = TopPeaks(colS, Math.Max(minS, rs - (int)(fullHeight * 0.18)), rs - d - 2, 12);
            var lPeaks = TopPeaks(colS, d + 1, rs - minS, 16);
            var tPeaks = TopPeaks(rowS, d + 1, rs - minS + 15, 16);

            double bestScore = 0;
            Rectangle best = Rectangle.Empty;
            foreach (int xr in rPeaks)
            foreach (int xl in lPeaks)
            {
                int s = xr - xl;
                if (s < minS || s > maxS) continue;
                // Interior grid lines of the expanded map can mimic a border.
                double ratio=s/(double)fullHeight;
                if(ratio>.28 && ratio<.39) continue;
                // Reject interior grid lines posing as the right edge of a smaller map.
                if (w - (rx0 + xr) > fullHeight * 0.12) continue;
                foreach (int yt in tPeaks)
                {
                    if (yt + (int)(s * 0.72) > rs) continue;
                    var cand = new Rectangle(rx0 + xl, ry0 + yt, s, s);
                    if (!VerifyBoxBorder(grey, w, h, cand, fullHeight)) continue;
                    int ra, rb, wb, wl, wr;
                    CheckOnPlane(bgra, stride, w, h, cand, u, out ra, out rb, out wb, out wl, out wr);
                    if (ra < 16 || rb > 4 || wb < 40) continue;
                    // Prefer standard ~0.23*H and enlarged ~0.39*H minimap sizes, and strong wing + route match.
                    double sc = Math.Min(ra, 80) * 0.45 + Math.Min(wb, 120) * 0.25 + Math.Min(wl, wr) * 2.0 + (wl + wr) * 0.2;
                    if (sc > bestScore) { bestScore = sc; best = cand; }
                }
            }
            return best;
        }

        private static List<int> TopPeaks(double[] arr, int lo, int hi, int limit)
        {
            var list = new List<Tuple<double, int>>();
            lo = Math.Max(1, lo); hi = Math.Min(arr.Length - 2, hi);
            for (int i = lo; i <= hi; i++)
                if (arr[i] >= arr[i - 1] && arr[i] >= arr[i + 1] && arr[i] > 0.5)
                    list.Add(Tuple.Create(arr[i], i));
            list.Sort((a, b) => b.Item1.CompareTo(a.Item1));
            var outIdx = new List<int>(limit);
            foreach (var item in list)
            {
                bool near = false;
                for (int k = 0; k < outIdx.Count; k++) if (Math.Abs(outIdx[k] - item.Item2) <= 4) { near = true; break; }
                if (!near) { outIdx.Add(item.Item2); if (outIdx.Count >= limit) break; }
            }
            return outIdx;
        }

        private static void CheckOnPlane(byte[] bgra, int stride, int w, int h, Rectangle box, Vector u,
            out int aheadR, out int behindR, out int behindW, out int wl, out int wr)
        {
            aheadR = behindR = behindW = wl = wr = 0;
            double cx = box.X + box.Width * 0.5;
            double cy = box.Y + box.Height * 0.5;
            Vector n = new Vector(-u.Y, u.X);
            int dStart = Math.Max(12, (int)(box.Width * 0.07));
            int dEnd = Math.Max(30, (int)(box.Width * 0.44));
            for (int dist = dStart; dist <= dEnd; dist += 2)
            for (int off = -1; off <= 1; off++)
            {
                int xa = (int)Math.Round(cx + u.X * dist + n.X * off);
                int ya = (int)Math.Round(cy + u.Y * dist + n.Y * off);
                if (xa >= 0 && xa < w && ya >= 0 && ya < h)
                {
                    int idx = ya * stride + xa * 4;
                    if (IsRed(bgra[idx + 2], bgra[idx + 1], bgra[idx])) aheadR++;
                }
                int xb = (int)Math.Round(cx - u.X * dist + n.X * off);
                int yb = (int)Math.Round(cy - u.Y * dist + n.Y * off);
                if (xb >= 0 && xb < w && yb >= 0 && yb < h)
                {
                    int idx = yb * stride + xb * 4;
                    if (IsRed(bgra[idx + 2], bgra[idx + 1], bgra[idx])) behindR++;
                    else if (IsBrightWhite(bgra[idx + 2], bgra[idx + 1], bgra[idx], 160, 38)) behindW++;
                }
            }
            double scale = box.Width / 248.0;
            // The aircraft symbol keeps its screen size on the enlarged view.
            // Once its wings leave the marker, player motion is not a plane fix.
            int daLim = Math.Max(4, (int)Math.Round(5 * Math.Min(scale, 1.1)));
            int dpMin = Math.Max(7, (int)Math.Round(12 * Math.Min(scale, 1.1)));
            int dpMax = Math.Max(14, (int)Math.Round(21 * scale));
            for (int da = -daLim; da <= daLim; da++)
            for (int dp = dpMin; dp <= dpMax; dp++)
            {
                int x1 = (int)Math.Round(cx + u.X * da + n.X * dp);
                int y1 = (int)Math.Round(cy + u.Y * da + n.Y * dp);
                if (x1 >= 0 && x1 < w && y1 >= 0 && y1 < h)
                {
                    int idx = y1 * stride + x1 * 4;
                    if (IsBrightWhite(bgra[idx + 2], bgra[idx + 1], bgra[idx], 185, 42)) wl++;
                }
                int x2 = (int)Math.Round(cx + u.X * da - n.X * dp);
                int y2 = (int)Math.Round(cy + u.Y * da - n.Y * dp);
                if (x2 >= 0 && x2 < w && y2 >= 0 && y2 < h)
                {
                    int idx = y2 * stride + x2 * 4;
                    if (IsBrightWhite(bgra[idx + 2], bgra[idx + 1], bgra[idx], 185, 42)) wr++;
                }
            }
        }

        private static double EstimateSpanMeters(byte[] grey, int w, int h, Rectangle box, int mapCells)
        {
            // Measure horizontal white 100 m grid line periodicity inside top 65% of minimap.
            int mx = box.X + 2, my = box.Y + 2;
            int mw = Math.Min(box.Width - 4, w - mx - 2);
            int rows = Math.Min((int)(box.Height * 0.65), h - my - 2);
            if (mw < 120 || rows < 60) return mapCells <= 2 ? 400.0 : 800.0;

            double[] prof = new double[mw];
            for (int x = 2; x < mw - 2; x++)
            {
                double sum = 0;
                for (int y = 0; y < rows; y += 2)
                {
                    int idx = (my + y) * w + mx + x;
                    int c = grey[idx];
                    int a = c - grey[idx - 2], b = c - grey[idx + 2];
                    if (a > 0 && b > 0) sum += Math.Min(24, Math.Min(a, b));
                }
                prof[x] = sum / (rows / 2.0);
            }

            // Score candidate grid periods corresponding to 400m, 600m, 800m, 1000m across box.Width.
            double[] spans = { 800.0, 600.0, 400.0, 1000.0 };
            double bestSpan = mapCells <= 2 ? 400.0 : 800.0;
            double bestComb = 1.6;
            foreach (double sp in spans)
            {
                double pitch = box.Width / (sp / 100.0);
                if (pitch < 16 || pitch > mw * 0.45) continue;
                int steps = Math.Max(8, (int)Math.Ceiling(pitch));
                double peakComb = 0;
                for (int ph = 0; ph < steps; ph++)
                {
                    double phase = ph * pitch / steps;
                    double acc = 0; int cnt = 0;
                    for (double x = phase; x < mw - 2; x += pitch)
                    {
                        int ix = (int)Math.Round(x);
                        if (ix < 2 || ix >= mw - 2) continue;
                        acc += Math.Max(prof[ix], Math.Max(prof[ix - 1], prof[ix + 1]));
                        cnt++;
                    }
                    if (cnt >= 3)
                    {
                        double avg = acc / cnt;
                        if (avg > peakComb) peakComb = avg;
                    }
                }
                if (peakComb > bestComb) { bestComb = peakComb; bestSpan = sp; }
            }
            return bestSpan;
        }

        private static double MatchMinimapAlongRoute(int[] sums, int mw, int usableH,
            int boxSide, double fullMapSidePx, RoomMap map, Point originMeters, Vector dirMeters,
            double? priorS, out double bestScore)
        {
            bestScore = 0;
            double bestS = 0;
            int N = Terrain.N;
            double unit = N / fullMapSidePx;
            double mapMeters = map.Cells * 1000.0;

            int pitch = mw + 1;
            int d = Math.Max(2, (int)Math.Round(fullMapSidePx / 144.0));
            int r = Math.Max(1, (int)Math.Round(fullMapSidePx / 260.0));
            int margin = r + d + 2;
            if (mw <= margin * 2 + 8 || usableH <= margin * 2 + 8) return 0;

            double halfBox = boxSide * 0.5;
            Vector nVec = new Vector(-dirMeters.Y, dirMeters.X);

            const int density = 21;
            int[] ox = Reserve(ref probeX, density * density);
            int[] oy = Reserve(ref probeY, density * density);
            int[] dx = Reserve(ref gradientX, density * density);
            int[] dy = Reserve(ref gradientY, density * density);
            int count = 0, energy = 0;

            for (int j = 0; j < density; j++)
            for (int i = 0; i < density; i++)
            {
                int x = margin + (mw - 2 * margin) * i / (density - 1);
                int y = margin + (usableH - 2 * margin) * j / (density - 1);
                double relX = x + 1 - halfBox, relY = y + 1 - halfBox;
                // Exclude center plane icon and narrow strip along the drawn route line.
                if (relX * relX + relY * relY < boxSide * boxSide * 0.019) continue;
                if (Math.Abs(relX * nVec.X + relY * nVec.Y) < 6.0) continue;

                int uVal = BoxSum(sums, pitch, x + d, y, r) - BoxSum(sums, pitch, x - d, y, r);
                int vVal = BoxSum(sums, pitch, x, y + d, r) - BoxSum(sums, pitch, x, y - d, r);
                double m = 7.9 / (Math.Sqrt((double)uVal * uVal + (double)vVal * vVal) + 7 * (2 * r + 1) * (2 * r + 1));
                int du = (int)(m * uVal), dv = (int)(m * vVal);
                if (du * du + dv * dv < 3) continue;

                ox[count] = (int)Math.Round(relX * unit);
                oy[count] = (int)Math.Round(relY * unit);
                dx[count] = du; dy[count] = dv;
                energy += du * du + dv * dv;
                count++;
            }
            if (count < 32 || energy < 100) return 0;

            // Determine valid range of s along the route within map [0, mapMeters]^2.
            double sMin = -2 * mapMeters, sMax = 2 * mapMeters;
            double padMeters = (boxSide * 0.5 / fullMapSidePx) * mapMeters * 0.35;
            if (!ClipAxis(originMeters.X, dirMeters.X, padMeters, mapMeters - padMeters, ref sMin, ref sMax)) return 0;
            if (!ClipAxis(originMeters.Y, dirMeters.Y, padMeters, mapMeters - padMeters, ref sMin, ref sMax)) return 0;
            if (priorS.HasValue)
            {
                double lo = Math.Max(sMin, priorS.Value - 360.0);
                double hi = Math.Min(sMax, priorS.Value + 360.0);
                if (hi - lo >= 40.0) { sMin = lo; sMax = hi; }
            }

            byte[] desc = map.Descriptors;
            double stepM = priorS.HasValue ? 12.0 : 18.0;
            for (double s = sMin; s <= sMax; s += stepM)
            {
                Point p = originMeters + dirMeters * s;
                double cx = p.X / mapMeters * N;
                double cy = p.Y / mapMeters * N;
                // Allow +/-1 descriptor cell lateral slack for tiny F5 route line offset.
                for (int lat = -1; lat <= 1; lat++)
                {
                    int gx0 = (int)Math.Round(cx + nVec.X * lat);
                    int gy0 = (int)Math.Round(cy + nVec.Y * lat);
                    double sc = EvalProbe(desc, N, gx0, gy0, ox, oy, dx, dy, count, energy);
                    if (sc > bestScore) { bestScore = sc; bestS = s; }
                }
            }

            // Local fine sweep +/- 30 m around bestS; average tied plateau points to remove grid quantization bias.
            if (bestScore > 0.45)
            {
                double centerS = bestS;
                double sumS = 0; int tieCount = 0;
                for (double s = Math.Max(sMin, centerS - 30.0); s <= Math.Min(sMax, centerS + 30.0); s += 4.0)
                {
                    Point p = originMeters + dirMeters * s;
                    double cx = p.X / mapMeters * N;
                    double cy = p.Y / mapMeters * N;
                    double localBest = 0;
                    for (int lat = -1; lat <= 1; lat++)
                    {
                        int gx0 = (int)Math.Round(cx + nVec.X * lat);
                        int gy0 = (int)Math.Round(cy + nVec.Y * lat);
                        double sc = EvalProbe(desc, N, gx0, gy0, ox, oy, dx, dy, count, energy);
                        if (sc > localBest) localBest = sc;
                    }
                    if (localBest > bestScore + 1e-6)
                    {
                        bestScore = localBest;
                        sumS = s; tieCount = 1;
                    }
                    else if (Math.Abs(localBest - bestScore) <= 1e-6)
                    {
                        sumS += s; tieCount++;
                    }
                }
                if (tieCount > 0) bestS = sumS / tieCount;
            }
            return bestS;
        }

        private static int BoxSum(int[] sums, int pitch, int x, int y, int r)
        {
            int a = (y - r) * pitch + x - r, w = 2 * r + 1, off = w * pitch;
            return sums[a] + sums[a + w + off] - sums[a + w] - sums[a + off];
        }

        private static double EvalProbe(byte[] data, int N, int cx, int cy,
            int[] ox, int[] oy, int[] dx, int[] dy, int count, int energy)
        {
            int q = 0, cross = 0, used = 0;
            for (int i = 0; i < count; i++)
            {
                int gx = cx + ox[i], gy = cy + oy[i];
                if (gx < 0 || gx >= N || gy < 0 || gy >= N) continue;
                int val = data[gy * N + gx];
                int a = (val >> 4) - 7, b = (val & 15) - 7;
                q += a * a + b * b;
                cross += a * dx[i] + b * dy[i];
                used++;
            }
            return used < 28 || q < 150 ? 0 : cross / Math.Sqrt((double)q * energy);
        }
    }
}

