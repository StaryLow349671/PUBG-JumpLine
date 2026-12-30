using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Bitmap = System.Drawing.Bitmap;
using Rectangle = System.Drawing.Rectangle;

namespace JumpLine
{
    internal sealed partial class Overlay
    {
        [DllImport("dwmapi.dll")] private static extern int DwmFlush();
        internal Func<Rectangle,ScanResult> Capture = ReadScreen;
        internal Window KeyWindow;
        internal Button ScanButton;
        private bool capturing, posted, closed;
        private Rect lastButton=Rect.Empty;
        private static ScanResult ReadScreen(Rectangle area)
        {
            // Wait for the compositor to remove both tool windows before copying one frame.
            DwmFlush();
            using (Bitmap frame=new Bitmap(area.Width,area.Height,System.Drawing.Imaging.PixelFormat.Format32bppRgb))
            {
                using (var g=System.Drawing.Graphics.FromImage(frame))
                    g.CopyFromScreen(area.Location,System.Drawing.Point.Empty,area.Size,System.Drawing.CopyPixelOperation.SourceCopy);
                return MapScan.Read(frame);
            }
        }
        internal void Recognize(Rectangle area,bool directionOnly=false)
        {
            if (closed || capturing) return;
            capturing=true;
            try
            {
                Conceal();
                SetMonitor(area);
                ScanResult result=Capture(area);
                if(directionOnly) Canvas.Model.ConfirmDirection(result);
                else Canvas.Model.Rescan(result);
            }
            catch (Exception)
            {
                if(Canvas.Model.View==null) Canvas.Model.Reset();
                Canvas.Model.Error="读取失败，请切换到无边框窗口";
            }
            finally
            {
                capturing=false;
                if (!closed) Present();
            }
        }
        internal void Conceal()
        {
            Watch.Stop();
            if(Canvas.Model.View!=null) Canvas.Model.Reacquiring=true;
            KeyWindow.Hide();
            Hide();
        }
        private void PrepareButton()
        {
            // Only this small window accepts clicks. Its visible face is painted in the HUD,
            // which also makes the offline previews use the exact same layout.
            var region=new FrameworkElementFactory(typeof(Border));
            region.SetValue(Border.BackgroundProperty,Ink.Color("#04000000"));
            region.SetValue(Border.CornerRadiusProperty,new CornerRadius(5));
            ScanButton=new Button { Content="识别地图", Focusable=false, Cursor=Cursors.Hand,
                Template=new ControlTemplate(typeof(Button)) { VisualTree=region } };
            KeyWindow=new Window { Title="航线尺 · 识别地图", WindowStyle=WindowStyle.None,
                ResizeMode=ResizeMode.NoResize, AllowsTransparency=true, ShowActivated=false,
                ShowInTaskbar=false, Topmost=true, WindowStartupLocation=WindowStartupLocation.Manual,
                Width=1,Height=1, Content=ScanButton, Background=System.Windows.Media.Brushes.Transparent, Focusable=false };
            KeyWindow.SourceInitialized+=delegate
            {
                IntPtr handle=new WindowInteropHelper(KeyWindow).Handle;
                int ex=Native.GetWindowLong(handle,Native.StyleIndex);
                Native.SetWindowLong(handle,Native.StyleIndex,(ex|Native.Tool|Native.NoActivate)&~Native.Through);
                HwndSource.FromHwnd(handle).AddHook(NoActivation);
            };
            ScanButton.Click+=delegate { if(IsVisible) Recognize(Area); };
            ScanButton.MouseEnter+=delegate { Canvas.Hover=true; Canvas.InvalidateVisual(); };
            ScanButton.MouseLeave+=delegate { Canvas.Hover=false; Canvas.InvalidateVisual(); };
            Canvas.ArrangeButton=QueuePlacement;
            Closed+=delegate { closed=true; Watch.Stop(); KeyWindow.Close(); };
        }
        private IntPtr NoActivation(IntPtr h,int message,IntPtr wp,IntPtr lp,ref bool handled)
        {
            if (message==0x0021) { handled=true; return new IntPtr(3); }
            return IntPtr.Zero;
        }
        private void QueuePlacement()
        {
            if (posted || closed) return;
            posted=true;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(delegate
            {
                posted=false;
                if (closed || !IsVisible || capturing || !Canvas.IsLoaded || Canvas.ButtonBox.IsEmpty) return;
                Point a=Canvas.PointToScreen(Canvas.ButtonBox.TopLeft);
                Point b=Canvas.PointToScreen(Canvas.ButtonBox.BottomRight);
                Rect box=new Rect(a,b);
                if(KeyWindow.IsVisible && lastButton==box) return;
                lastButton=box;
                if (!KeyWindow.IsVisible) KeyWindow.Show();
                Native.SetWindowPos(new WindowInteropHelper(KeyWindow).Handle,new IntPtr(-1),
                    (int)Math.Round(a.X),(int)Math.Round(a.Y),(int)Math.Round(b.X-a.X),(int)Math.Round(b.Y-a.Y),0x0010);
            }));
        }
    }
}
