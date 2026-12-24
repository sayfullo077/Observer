using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Observer.Teacher
{
    class Tile : Control
    {
        public readonly Station St;
        Image img;
        bool selected;
        public bool Selected { get => selected; set { selected = value; Invalidate(); } }

        public Tile(Station st)
        {
            St = st;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Margin = new Padding(4);
            Cursor = Cursors.Hand;
        }

        public void SetImage(Image i)
        {
            var old = img; img = i; old?.Dispose(); Invalidate();
        }

        public void ClearImage() { SetImage(null); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(selected ? Color.FromArgb(0, 120, 215) : Color.FromArgb(45, 45, 48));
            var area = new Rectangle(3, 3, Width - 6, Height - 28);
            g.FillRectangle(Brushes.Black, area);
            if (img != null && St.Online)
            {
                float sc = Math.Min((float)area.Width / img.Width, (float)area.Height / img.Height);
                int w = (int)(img.Width * sc), h = (int)(img.Height * sc);
                g.InterpolationMode = InterpolationMode.Bilinear;
                g.DrawImage(img, area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
            }
            else
            {
                using (var f = new Font("Segoe UI", 10))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(St.Online ? "Yuklanmoqda..." : "O'chiq / aloqa yo'q" + (string.IsNullOrEmpty(St.LastError) ? "" : "\n\n" + St.LastError), f,
                        string.IsNullOrEmpty(St.LastError) || St.Online ? Brushes.Gray : Brushes.Orange, area, sf);
            }
            if (St.Locked && St.Online)
            {
                using (var f = new Font("Segoe UI", 9, FontStyle.Bold))
                using (var b = new SolidBrush(Color.FromArgb(200, 200, 30, 30)))
                {
                    g.FillRectangle(b, area.X, area.Y, 70, 20);
                    g.DrawString("QULFLANGAN", f, Brushes.White, area.X + 2, area.Y + 2);
                }
            }
            var dot = St.Online ? Color.LimeGreen : Color.Gray;
            using (var b = new SolidBrush(dot)) g.FillEllipse(b, 6, Height - 20, 12, 12);
            string label = St.Name + (string.IsNullOrEmpty(St.User) ? "" : "  ·  " + St.User);
            using (var f = new Font("Segoe UI", 9.5f, FontStyle.Bold))
                TextRenderer.DrawText(g, label, f, new Rectangle(22, Height - 24, Width - 24, 22), Color.White, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }

        protected override void Dispose(bool disposing) { if (disposing) img?.Dispose(); base.Dispose(disposing); }
    }
}
