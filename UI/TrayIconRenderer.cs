using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;
using TrayBattery.Native;

namespace TrayBattery.UI
{
    public static class TrayIconRenderer
    {
        public static Icon RenderCompactStatusIcon(
            int? percent,
            bool isCharging,
            bool isUsbConnected,
            bool isSleeping,
            int lowThreshold,
            bool isDarkTaskbar)
        {
            int size = Math.Max(32, SystemInformation.SmallIconSize.Width * 2);
            if (size > 64) size = 64;

            using (var bmp = new Bitmap(size, size))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);

                float s = size / 32f;

                Color glyphColor = isDarkTaskbar
                    ? Color.FromArgb(245, 245, 247)
                    : Color.FromArgb(28, 28, 31);

                Color barColor;
                if (!percent.HasValue || isSleeping)
                {
                    glyphColor = isDarkTaskbar ? Color.FromArgb(156, 163, 175) : Color.FromArgb(115, 120, 128);
                    barColor = glyphColor;
                }
                else if (!isCharging && percent.Value <= lowThreshold)
                {
                    barColor = Color.FromArgb(239, 68, 68);
                }
                else
                {
                    barColor = Color.FromArgb(34, 197, 94);
                }

                if (isCharging || isUsbConnected)
                {
                    // Clean two-prong plug icon matching Image 2
                    using (var brush = new SolidBrush(glyphColor))
                    using (var pen = new Pen(glyphColor, 2.2f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    {
                        // Two vertical prongs
                        g.DrawLine(pen, 12.2f * s, 3.8f * s, 12.2f * s, 9.2f * s);
                        g.DrawLine(pen, 19.8f * s, 3.8f * s, 19.8f * s, 9.2f * s);

                        // Plug body (rounded top shoulders, tapered bottom)
                        using (var path = new GraphicsPath())
                        {
                            path.AddArc(8.5f * s, 8.8f * s, 4f * s, 4f * s, 180, 90);
                            path.AddLine(10.5f * s, 8.8f * s, 21.5f * s, 8.8f * s);
                            path.AddArc(19.5f * s, 8.8f * s, 4f * s, 4f * s, 270, 90);
                            path.AddLine(23.5f * s, 10.8f * s, 23.5f * s, 15.2f * s);
                            path.AddArc(18.5f * s, 13.5f * s, 5f * s, 7f * s, 0, 90);
                            path.AddLine(18.0f * s, 20.5f * s, 18.0f * s, 23.2f * s);
                            path.AddLine(14.0f * s, 23.2f * s, 14.0f * s, 20.5f * s);
                            path.AddArc(8.5f * s, 13.5f * s, 5f * s, 7f * s, 90, 90);
                            path.CloseFigure();
                            g.FillPath(brush, path);
                        }
                    }
                }
                else
                {
                    // Clean horizontal battery glyph with fill level
                    using (var pen = new Pen(glyphColor, 2.0f * s))
                    using (var brush = new SolidBrush(glyphColor))
                    {
                        float bx = 5.5f * s;
                        float by = 7.5f * s;
                        float bw = 18.5f * s;
                        float bh = 12.0f * s;

                        UiDrawingHelper.DrawRoundedRect(g, pen, bx, by, bw, bh, 2.5f * s);
                        // Battery tip
                        UiDrawingHelper.FillRoundedRect(g, brush, bx + bw + 1.0f * s, by + 3.2f * s, 2.4f * s, bh - 6.4f * s, 1.0f * s);

                        if (percent.HasValue && percent.Value > 0)
                        {
                            float ratio = Math.Max(0.15f, Math.Min(1.0f, percent.Value / 100f));
                            float innerW = (bw - 5.0f * s) * ratio;
                            UiDrawingHelper.FillRoundedRect(g, brush, bx + 2.5f * s, by + 2.5f * s, innerW, bh - 5.0f * s, 1.0f * s);
                        }
                    }
                }

                // Sleek bottom status bar
                float barX = 4.5f * s;
                float barH = Math.Max(3.5f, 4.0f * s);
                float barY = size - barH - 2.2f * s;
                float barW = size - barX * 2f;
                using (var barBrush = new SolidBrush(barColor))
                {
                    UiDrawingHelper.FillRoundedRect(g, barBrush, barX, barY, barW, barH, barH / 2f);
                }

                return BitmapToIcon(bmp);
            }
        }

        public static Icon RenderBatteryIcon(
            int? percent,
            bool isCharging,
            bool isSleeping,
            int lowThreshold,
            bool isDarkTaskbar)
        {
            int size = Math.Max(32, SystemInformation.SmallIconSize.Width * 2);
            if (size > 64) size = 64;

            using (var bmp = new Bitmap(size, size))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);

                Color normalText = isDarkTaskbar
                    ? Color.FromArgb(248, 250, 252)
                    : Color.FromArgb(24, 24, 27);

                Color accentBar;
                Color textColor;

                if (!percent.HasValue)
                {
                    textColor = isDarkTaskbar ? Color.FromArgb(180, 188, 198) : Color.FromArgb(100, 108, 118);
                    accentBar = textColor;
                }
                else if (isSleeping)
                {
                    textColor = isDarkTaskbar ? Color.FromArgb(156, 163, 175) : Color.FromArgb(120, 128, 138);
                    accentBar = textColor;
                }
                else if (isCharging)
                {
                    textColor = isDarkTaskbar ? Color.FromArgb(52, 211, 153) : Color.FromArgb(16, 137, 62);
                    accentBar = textColor;
                }
                else if (percent.Value <= lowThreshold)
                {
                    textColor = isDarkTaskbar ? Color.FromArgb(248, 113, 113) : Color.FromArgb(209, 52, 56);
                    accentBar = textColor;
                }
                else
                {
                    textColor = normalText;
                    accentBar = isDarkTaskbar ? Color.FromArgb(76, 194, 255) : Color.FromArgb(0, 103, 192);
                }

                string label = percent.HasValue ? Math.Max(0, Math.Min(100, percent.Value)).ToString() : "--";
                float fontScale = size / 32f;
                float fontSize = label.Length >= 3 ? 12.2f * fontScale : 16.0f * fontScale;

                using (var font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var textBrush = new SolidBrush(textColor))
                using (var format = new StringFormat
                {
                    Alignment = StringAlignment.Center,
                    LineAlignment = StringAlignment.Center,
                    FormatFlags = StringFormatFlags.NoWrap
                })
                {
                    var textRect = new RectangleF(0, 1f * fontScale, size, size - 7f * fontScale);
                    g.DrawString(label, font, textBrush, textRect, format);
                }

                // Bottom battery level bar
                float barMargin = 3f * fontScale;
                float barHeight = Math.Max(3f, 3.5f * fontScale);
                float barY = size - barHeight - 2f * fontScale;
                float barWidth = size - barMargin * 2f;

                Color trackColor = isDarkTaskbar
                    ? Color.FromArgb(80, 255, 255, 255)
                    : Color.FromArgb(55, 0, 0, 0);

                using (var trackBrush = new SolidBrush(trackColor))
                {
                    UiDrawingHelper.FillRoundedRect(g, trackBrush, barMargin, barY, barWidth, barHeight, barHeight / 2f);
                }

                float fillRatio = percent.HasValue ? Math.Max(0.08f, Math.Min(1.0f, percent.Value / 100f)) : 0f;
                if (fillRatio > 0f)
                {
                    using (var fillBrush = new SolidBrush(accentBar))
                    {
                        UiDrawingHelper.FillRoundedRect(g, fillBrush, barMargin, barY, barWidth * fillRatio, barHeight, barHeight / 2f);
                    }
                }

                // Subtle charging bolt dot on top-right when charging
                if (isCharging)
                {
                    float dotSize = 5f * fontScale;
                    using (var dotBrush = new SolidBrush(accentBar))
                    {
                        g.FillEllipse(dotBrush, size - dotSize - 1.5f * fontScale, 1.5f * fontScale, dotSize, dotSize);
                    }
                }

                return BitmapToIcon(bmp);
            }
        }

        private static Icon BitmapToIcon(Bitmap bmp)
        {
            IntPtr hIcon = bmp.GetHicon();
            try
            {
                using (Icon temp = Icon.FromHandle(hIcon))
                {
                    return (Icon)temp.Clone();
                }
            }
            finally
            {
                Win32Native.DestroyIcon(hIcon);
            }
        }
    }
}
