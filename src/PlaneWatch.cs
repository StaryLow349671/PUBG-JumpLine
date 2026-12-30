using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;
using Size = System.Windows.Size;
using Rectangle = System.Drawing.Rectangle;

namespace JumpLine
{
    // Lightweight 4 Hz background watcher for the bottom-right minimap when the big map is closed.
    internal sealed class MinimapWatch : IDisposable
    {
        private volatile int generation;
        private readonly PlaneTracker tracker;
        internal bool Running { get; private set; }
        internal MinimapWatch(PlaneTracker plane) { tracker = plane; }

        internal void Start(Rectangle monitor, IntPtr focus)
        {
            if (Running) return;
            if (monitor.Width < 480 || monitor.Height < 480) return;
            Running = true;
            int ticket = ++generation;
            Task.Run(() =>
            {
                try { Loop(monitor, ticket, focus); }
                finally { PlaneScan.ReleaseBuffers(); }
            });
        }

        internal void Stop()
        {
            generation++;
            Running = false;
        }

        private void Loop(Rectangle monitor, int ticket, IntPtr focus)
        {
            int side = Math.Min(Math.Min(monitor.Width, monitor.Height), (int)(monitor.Height * 0.48));
            if (side < 200) { Running = false; return; }
            int x = monitor.Right - side, y = monitor.Bottom - side;
            Rectangle hud = PlaneScan.LobbyArea(monitor.Width, monitor.Height);
            using (var patch = new Bitmap(hud.Width, hud.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
            using (var buffer = new Bitmap(side, side, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
            {
                while (ticket == generation)
                {
                    double tStart = tracker.Clock();
                    PlaneTracker.ScanContext context;
                    if (Native.GetForegroundWindow()!=focus || !tracker.BeginScan(tStart, out context))
                    {
                        Thread.Sleep(250);
                        continue;
                    }
                    try
                    {
                        using (Graphics g = Graphics.FromImage(buffer))
                            g.CopyFromScreen(x, y, 0, 0, buffer.Size, CopyPixelOperation.SourceCopy);
                        double tObs = tracker.Clock();
                        var obs = PlaneScan.ReadMinimap(buffer, monitor.Height, context.Map, context.Origin,
                            context.Direction, context.Box, context.Prior);
                        if (obs != null && ticket == generation && Native.GetForegroundWindow() == focus)
                        {
                            // Only check the small central HUD patch when a candidate
                            // could start a new lock. Never capture the full desktop.
                            bool waiting = false;
                            if (context.CheckLobby)
                            {
                                using (Graphics g = Graphics.FromImage(patch))
                                    g.CopyFromScreen(monitor.X+hud.X, monitor.Y+hud.Y, 0, 0, patch.Size, CopyPixelOperation.SourceCopy);
                                waiting = PlaneScan.HasLobbyCountdown(patch,true);
                            }
                            if (ticket == generation && Native.GetForegroundWindow() == focus)
                            {
                                if (waiting) tracker.LobbySeen(context,tObs);
                                else tracker.CommitScan(context,tObs,obs);
                            }
                        }
                    }
                    catch (ExternalException) { }
                    catch (Exception ex) { Trace.WriteLine(ex.Message); }

                    int spentMs = (int)((tracker.Clock() - tStart) * 1000);
                    int sleepMs = Math.Max(40, 250 - spentMs);
                    for (int elapsed = 0; elapsed < sleepMs && ticket == generation; elapsed += 40)
                        Thread.Sleep(Math.Min(40, sleepMs - elapsed));
                }
            }
        }

        public void Dispose() { Stop(); }
    }

    // Compact, click-through countdown pill shown when the big map is closed.
    internal sealed class CountdownView : FrameworkElement
    {
        internal PlaneTracker.Snapshot Data;
        private string CruiseHint
        {
            get { return Data != null && Data.SingleOptimal && Data.SingleCruiseKmh > 0
                ? Result.CruiseHint(Data.SingleCruiseKmh) : ""; }
        }
        private static readonly Brush Bg = Ink.Color("#EA0E1A26"), Border = Ink.Color("#88698AA6"),
            Hot = Ink.Color("#FFE76B"), Passed = Ink.Color("#73899C"), Sub = Ink.Color("#B8CADB");

        internal Size DesiredBarSize()
        {
            bool twoLines = !string.IsNullOrEmpty(CruiseHint);
            double w = Data != null && Data.SingleOptimal ? 296 : 268;
            return new Size(w, twoLines ? 54 : 34);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 60 || h < 20 || Data == null) return;
            dc.DrawRoundedRectangle(Bg, new Pen(Border, 1), new Rect(0.5, 0.5, w - 1, h - 1), 8, 8);

            double x = 12, y = 7;
            if (!Data.Locked)
            {
                string singleName = Data.SingleOptimal ? "推荐 " + Data.SingleRadius + "m" : Data.SingleRadius + "m 跳点";
                string waitText = "✈ 等待飞机 · " + singleName + " 待倒计时";
                Ink.Print(dc, waitText, x, y, Ink.Blue, 13, true);
            }
            else
            {
                string spd = "✈ " + Math.Round(Data.SpeedMps).ToString("0") + " m/s";
                FormattedText tSpd = Ink.Text(spd, Ink.Blue, 13, true);
                dc.DrawText(tSpd, new Point(x, y));
                double cx = x + tSpd.Width + 14;
                if (Data.HasSingle)
                {
                    string lbl = Data.SingleOptimal ? "推荐 " + Data.SingleRadius + "m" : Data.SingleRadius + "m 跳点";
                    DrawSegment(dc, cx, y, lbl, Data.SingleEta, Ink.Mint);
                }
            }

            string hint = CruiseHint;
            if (!string.IsNullOrEmpty(hint))
            {
                FormattedText sub = Ink.Text(hint, Sub, 11.5, false);
                if (sub.Width > w - 24) sub = Ink.Text(hint, Sub, 11.5 * (w - 24) / sub.Width, false);
                dc.DrawText(sub, new Point(x, 30));
            }
        }

        private static void DrawSegment(DrawingContext dc, double x, double y, string label, double eta, Brush baseColor)
        {
            string val = PlaneTracker.FormatEta(eta);
            Brush c = eta <= -0.15 ? Passed : (eta <= 3.05 ? Hot : baseColor);
            string text = label + "  " + val;
            FormattedText ft = Ink.Text(text, c, 13.5, true);
            dc.DrawText(ft, new Point(x, y - 0.5));
        }
    }

    internal sealed class CountdownBar : Window
    {
        internal readonly CountdownView View = new CountdownView();
        private Rectangle monitor;
        private int corner;
        private bool closed;

        internal CountdownBar()
        {
            Title = "JumpLine Countdown";
            ShowInTaskbar = false;
            ShowActivated = false;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            Focusable = false;
            IsHitTestVisible = false;
            Content = View;
            Width = 1; Height = 1;
            WindowStartupLocation = WindowStartupLocation.Manual;
            SourceInitialized += delegate
            {
                IntPtr h = new WindowInteropHelper(this).Handle;
                int style = Native.GetWindowLong(h, Native.StyleIndex);
                Native.SetWindowLong(h, Native.StyleIndex, style | Native.Through | Native.NoActivate | Native.Tool);
            };
            Closed += delegate { closed = true; };
        }

        internal void UpdateBar(Rectangle area, int hudCorner, PlaneTracker.Snapshot snap)
        {
            if (closed || area.Width < 200 || area.Height < 200) return;
            monitor = area;
            corner = hudCorner;
            View.Data = snap;

            Size logical = View.DesiredBarSize();
            if (!IsVisible) Show();
            var dpi = VisualTreeHelper.GetDpi(this);
            int pxW = (int)Math.Ceiling(logical.Width * dpi.DpiScaleX);
            int pxH = (int)Math.Ceiling(logical.Height * dpi.DpiScaleY);
            int pad = (int)Math.Round(18 * dpi.DpiScaleX);

            // Never overlap the bottom-right minimap (even when corner==2).
            int x = monitor.X + pad;
            int y = monitor.Y + pad;
            if (corner == 1)
            {
                x = monitor.Right - pxW - pad;
                y = monitor.Y + (int)Math.Round(68 * dpi.DpiScaleY); // below alive counter
            }
            else if (corner == 2)
            {
                x = monitor.X + (monitor.Width - pxW) / 2;
                y = monitor.Y + pad;
            }
            else if (corner == 3)
            {
                x = monitor.X + pad;
                y = monitor.Bottom - pxH - (int)Math.Round(150 * dpi.DpiScaleY); // above squad health
            }
            IntPtr h = new WindowInteropHelper(this).Handle;
            Native.SetWindowPos(h, new IntPtr(-1), x, y, pxW, pxH, 0x0010);
            View.InvalidateVisual();
        }

        internal void Conceal()
        {
            if (!closed && IsVisible) Hide();
        }
    }
}
