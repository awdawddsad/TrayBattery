using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Windows.Forms;
using TrayBattery.Services;

namespace TrayBattery.UI
{
    public static class ModernListViewStyler
    {
        public static void Attach(ListView listView, Func<ThemePalette> getPalette)
        {
            if (listView == null || getPalette == null) return;

            listView.OwnerDraw = true;
            listView.BorderStyle = BorderStyle.FixedSingle;

            PropertyInfo dbProp = typeof(Control).GetProperty("DoubleBuffered", BindingFlags.NonPublic | BindingFlags.Instance);
            dbProp?.SetValue(listView, true, null);

            bool adjustingLastCol = false;
            Action stretchLastColumn = () =>
            {
                if (adjustingLastCol || listView.Columns.Count == 0 || listView.ClientSize.Width <= 0) return;
                adjustingLastCol = true;
                try
                {
                    int otherWidth = 0;
                    for (int i = 0; i < listView.Columns.Count - 1; i++)
                    {
                        otherWidth += listView.Columns[i].Width;
                    }
                    int target = Math.Max(80, listView.ClientSize.Width - otherWidth);
                    if (listView.Columns[listView.Columns.Count - 1].Width != target)
                    {
                        listView.Columns[listView.Columns.Count - 1].Width = target;
                    }
                }
                finally
                {
                    adjustingLastCol = false;
                }
            };

            listView.HandleCreated += (s, e) => stretchLastColumn();
            listView.Resize += (s, e) => stretchLastColumn();
            listView.ColumnWidthChanged += (s, e) =>
            {
                if (!adjustingLastCol && e.ColumnIndex < listView.Columns.Count - 1)
                {
                    stretchLastColumn();
                }
            };

            listView.DrawColumnHeader += (s, e) =>
            {
                ThemePalette p = getPalette();
                Color headerBg = p.IsDarkApp ? Color.FromArgb(38, 41, 48) : Color.FromArgb(236, 239, 244);
                using (var bg = new SolidBrush(headerBg))
                using (var border = new Pen(p.BorderColor, 1))
                {
                    e.Graphics.FillRectangle(bg, e.Bounds);
                    e.Graphics.DrawLine(border, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                    if (e.ColumnIndex < listView.Columns.Count - 1)
                    {
                        e.Graphics.DrawLine(border, e.Bounds.Right - 1, e.Bounds.Top + 4, e.Bounds.Right - 1, e.Bounds.Bottom - 4);
                    }
                }

                Rectangle textBounds = new Rectangle(e.Bounds.X + 8, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 12), e.Bounds.Height);
                TextRenderer.DrawText(
                    e.Graphics,
                    e.Header.Text,
                    listView.Font,
                    textBounds,
                    p.SecondaryText,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            };

            listView.DrawItem += (s, e) =>
            {
                // Do not fill row rectangle here; DrawSubItem paints each column cleanly in Details view
                e.DrawDefault = false;
            };

            listView.DrawSubItem += (s, e) =>
            {
                ThemePalette p = getPalette();
                Color cellBg = e.Item.Selected ? p.CardHoverBackground : listView.BackColor;
                using (var bg = new SolidBrush(cellBg))
                {
                    e.Graphics.FillRectangle(bg, e.Bounds);
                }

                Color textColor = e.Item.Selected ? p.PrimaryText : (e.ColumnIndex == 0 ? p.PrimaryText : p.SecondaryText);
                Rectangle textBounds = new Rectangle(e.Bounds.X + 8, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 12), e.Bounds.Height);
                TextRenderer.DrawText(
                    e.Graphics,
                    e.SubItem.Text,
                    listView.Font,
                    textBounds,
                    textColor,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            };
        }
    }

    public sealed class ModernMenuRenderer : ToolStripProfessionalRenderer
    {
        private readonly ThemePalette _palette;

        public ModernMenuRenderer(ThemePalette palette)
            : base(new ModernColorTable(palette))
        {
            _palette = palette;
            RoundedEdges = true;
        }

        public static void ApplyTo(ContextMenuStrip menu, ThemePalette palette, bool showImageMargin = false)
        {
            if (menu == null || palette == null) return;
            menu.Renderer = new ModernMenuRenderer(palette);
            menu.BackColor = palette.WindowBackground;
            menu.ForeColor = palette.PrimaryText;
            menu.ShowImageMargin = showImageMargin;
            menu.Padding = new Padding(4);
            foreach (ToolStripItem item in menu.Items)
            {
                item.ForeColor = palette.PrimaryText;
            }
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var bg = new SolidBrush(_palette.WindowBackground))
            {
                g.FillRectangle(bg, e.AffectedBounds);
            }
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using (var pen = new Pen(_palette.BorderColor, 1))
            {
                Rectangle r = e.AffectedBounds;
                e.Graphics.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - 1);
            }
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled)
            {
                return;
            }

            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle rect = new Rectangle(4, 1, e.Item.Width - 8, e.Item.Height - 2);
            using (var brush = new SolidBrush(_palette.CardHoverBackground))
            using (var path = UiDrawingHelper.CreateRoundedRectPath(rect.X, rect.Y, rect.Width, rect.Height, 5))
            {
                g.FillPath(brush, path);
            }
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? _palette.PrimaryText : _palette.MutedText;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = e.ImageRectangle;
            float cx = r.X + r.Width / 2f;
            float cy = r.Y + r.Height / 2f;
            using (var pen = new Pen(_palette.AccentColor, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawLine(pen, cx - 4f, cy, cx - 1f, cy + 3.2f);
                g.DrawLine(pen, cx - 1f, cy + 3.2f, cx + 4.5f, cy - 3.2f);
            }
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using (var pen = new Pen(_palette.BorderColor, 1))
            {
                e.Graphics.DrawLine(pen, 8, y, e.Item.Width - 8, y);
            }
        }

        private sealed class ModernColorTable : ProfessionalColorTable
        {
            private readonly ThemePalette _palette;

            public ModernColorTable(ThemePalette palette)
            {
                _palette = palette;
            }

            public override Color ToolStripDropDownBackground => _palette.WindowBackground;
            public override Color MenuBorder => _palette.BorderColor;
            public override Color MenuItemBorder => Color.Transparent;
            public override Color MenuItemSelected => _palette.CardHoverBackground;
            public override Color ImageMarginGradientBegin => _palette.WindowBackground;
            public override Color ImageMarginGradientMiddle => _palette.WindowBackground;
            public override Color ImageMarginGradientEnd => _palette.WindowBackground;
            public override Color SeparatorDark => _palette.BorderColor;
            public override Color SeparatorLight => _palette.BorderColor;
        }
    }
}
