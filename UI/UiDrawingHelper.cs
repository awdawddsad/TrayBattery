using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using TrayBattery.Native;

namespace TrayBattery.UI
{
    internal static class UiDrawingHelper
    {
        private static Icon _appIcon;
        private static bool _appIconLoaded;

        public static void ApplyAppIcon(Form form)
        {
            if (form == null) return;
            if (!_appIconLoaded)
            {
                _appIconLoaded = true;
                try
                {
                    _appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                }
                catch
                {
                    _appIcon = null;
                }
            }
            if (_appIcon != null)
            {
                form.Icon = _appIcon;
            }
        }
        public static GraphicsPath CreateRoundedRectPath(float x, float y, float w, float h, float radius)
        {
            var path = new GraphicsPath();
            if (w <= 0 || h <= 0) return path;

            float r = Math.Min(radius, Math.Min(w, h) / 2f);
            float d = r * 2f;
            if (d <= 0.1f)
            {
                path.AddRectangle(new RectangleF(x, y, w, h));
                return path;
            }

            path.AddArc(x, y, d, d, 180, 90);
            path.AddArc(x + w - d, y, d, d, 270, 90);
            path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            path.AddArc(x, y + h - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void FillRoundedRect(Graphics g, Brush brush, float x, float y, float w, float h, float radius)
        {
            if (w <= 0 || h <= 0) return;
            using (var path = CreateRoundedRectPath(x, y, w, h, radius))
            {
                g.FillPath(brush, path);
            }
        }

        public static void DrawRoundedRect(Graphics g, Pen pen, float x, float y, float w, float h, float radius)
        {
            if (w <= 0 || h <= 0) return;
            using (var path = CreateRoundedRectPath(x, y, w, h, radius))
            {
                g.DrawPath(pen, path);
            }
        }

        public static void ApplyDwmDarkAndCorners(IntPtr handle, bool isDark, bool roundedCorners)
        {
            if (handle == IntPtr.Zero) return;
            try
            {
                int dark = isDark ? 1 : 0;
                Win32Native.DwmSetWindowAttribute(handle, Win32Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
                if (roundedCorners)
                {
                    int corner = Win32Native.DWMWCP_ROUND;
                    Win32Native.DwmSetWindowAttribute(handle, Win32Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));
                }
            }
            catch
            {
                // Older Windows builds ignore DWM attributes cleanly
            }
        }

        public static float GetDpiScale(Control control)
        {
            if (control == null) return 1f;
            try
            {
                int dpi = control.DeviceDpi;
                if (dpi > 0)
                {
                    return Math.Max(1f, dpi / 96f);
                }
            }
            catch
            {
            }
            return 1f;
        }

        public static int ScalePx(int px, float scale)
        {
            return (int)Math.Round(px * scale);
        }

        public static void EnableDpiScaling(Form form)
        {
            if (form == null) return;
            form.AutoScaleDimensions = new SizeF(96f, 96f);
            form.AutoScaleMode = AutoScaleMode.Dpi;
        }

        public static void ScaleListViewColumns(ListView listView, float scale)
        {
            if (listView == null || Math.Abs(scale - 1f) < 0.01f) return;
            foreach (ColumnHeader col in listView.Columns)
            {
                col.Width = ScalePx(col.Width, scale);
            }
        }

        public static string FormatRelativeTime(DateTime timestamp)
        {
            TimeSpan diff = DateTime.Now - timestamp;
            if (diff.TotalMinutes < 1) return "剛剛";
            if (diff.TotalMinutes < 60) return ((int)diff.TotalMinutes) + " 分鐘前";
            if (diff.TotalHours < 24) return ((int)diff.TotalHours) + " 小時前";
            return timestamp.ToString("MM/dd HH:mm");
        }
    }
}
