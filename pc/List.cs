using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Sokol.Pc
{
    /// <summary>What a column can show. The order here is the usual one; every person can change it.</summary>
    sealed class Column
    {
        public string Code, Title, Sort;
        public int Width;
        public bool Usual = true, Right, BigFirst;
        public Func<Found, string> Text;
    }

    /// <summary>
    /// The list. It is the ordinary list of Windows (choosing, keyboard, screen reader, dragging of columns), but rows and titles are drawn here.
    /// It does not flicker while somebody types.
    /// </summary>
    sealed class CalmList : ListView
    {
        [StructLayout(LayoutKind.Sequential)] struct Head { public IntPtr Window, Id; public int Code; }
        [StructLayout(LayoutKind.Sequential)] struct Draw { public Head Head; public int Stage; public IntPtr Hdc; public int L, T, R, B; public IntPtr Item; public int State; public IntPtr Param; }
        [StructLayout(LayoutKind.Sequential)] struct Place { public IntPtr Rect, Window; }
        [DllImport("user32")] static extern IntPtr SendMessageW(IntPtr window, int message, IntPtr w, IntPtr l);
        [DllImport("user32")] static extern int GetWindowLongW(IntPtr window, int what);
        [DllImport("user32")] static extern bool GetClientRect(IntPtr window, int[] box);

        /// <summary>A right click on the titles of the columns (or the menu key for them), with the place on the screen.</summary>
        public event Action<Point> TitleMenu;

        /// <summary>A person has given this column another width. The ordinary event also comes when the program or Windows does it.</summary>
        public event Action<int> Pulled;

        /// <summary>The mouse holds the edge of a column now. Nobody else may change the widths meanwhile.</summary>
        public bool Pulling { get; private set; }

        /// <summary>Gives the file in a row.</summary>
        public Func<int, Found> FileAt;
        public Column Sorted;                                  // the arrow is at its title
        public bool Down;

        public static int RowHeight { get { return Ui.Px(26); } }
        static int TitleHeight { get { return Ui.Px(31); } }
        static int Badge { get { return Ui.Px(44); } }         // the room for the sign in front of the name

        public CalmList() { DoubleBuffered = true; }

        /// <summary>The row of titles belongs to Windows; only its height is asked for here.</summary>
        sealed class Titles : NativeWindow
        {
            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);
                if (m.Msg != 0x1205) return;                   // where do the titles lie?
                var p = (Place)Marshal.PtrToStructure(m.LParam, typeof(Place));
                Marshal.WriteInt32(p.Rect, 4, TitleHeight);    // the rows begin here
                Marshal.WriteInt32(p.Window, 2 * IntPtr.Size + 12, TitleHeight);
            }
        }
        readonly Titles titles = new Titles();

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (Native.Show != -1) titles.AssignHandle(SendMessageW(Handle, 0x101F, IntPtr.Zero, IntPtr.Zero));
        }

        protected override void OnHandleDestroyed(EventArgs e) { titles.ReleaseHandle(); base.OnHandleDestroyed(e); }

        protected override void WndProc(ref Message m)
        {
            // Windows passes this on from the row of titles, whose window is then named in the message.
            if (m.Msg == 0x7B && m.WParam != IntPtr.Zero && m.WParam != Handle && TitleMenu != null) { TitleMenu(Cursor.Position); return; }
            if ((m.Msg == 0x4E || m.Msg == 0x204E) && Marshal.ReadInt32(m.LParam, 2 * IntPtr.Size) == -12)
            {
                var d = (Draw)Marshal.PtrToStructure(m.LParam, typeof(Draw));
                m.Result = (IntPtr)(m.Msg == 0x4E ? DrawTitle(d) : DrawRow(d));
                return;
            }
            int note = m.Msg == 0x4E ? Marshal.ReadInt32(m.LParam, 2 * IntPtr.Size) : 0, column = note == -327 || note == -325 ? Marshal.ReadInt32(m.LParam, 3 * IntPtr.Size) : -1;
            if (note == -326) Pulling = true;
            base.WndProc(ref m);
            if (note == -16 && Pulling && column < 0) BeginInvoke((Action)(() => Pulling = false));      // let go; also when somebody pressed Esc
            if (column >= 0 && Pulled != null) BeginInvoke((Action)(() => { Pulled(column); Pulling = false; }));          // afterwards: now the old width still holds. Pulled with the mouse, or a double click between two titles
        }

        /// <summary>When the list becomes narrower, Windows sometimes leaves a scroll bar for columns that fit again.</summary>
        public void NoEmptyScrollBar()
        {
            if (Native.Show == -1 || !IsHandleCreated || Columns.Count == 0 || (GetWindowLongW(Handle, -16) & 0x100000) == 0) return;
            int sum = 0;
            foreach (ColumnHeader h in Columns) sum += h.Width;
            if (sum > ClientSize.Width) return;
            int w = Columns[0].Width;
            Columns[0].Width = w - 1;
            Columns[0].Width = w;
        }

        const int Before = 1, After = 2, OneBefore = 0x10001, AskEach = 0x20, AskAfter = 0x10, Done = 4;

        int DrawTitle(Draw d)
        {
            using (var g = Graphics.FromHdc(d.Hdc))
            {
                if (d.Stage == Before) return AskEach | AskAfter;
                if (d.Stage == After)                          // the place behind the last title
                {
                    var box = new int[4];
                    GetClientRect(d.Head.Window, box);
                    int x = 0;
                    foreach (ColumnHeader h in Columns) x += h.Width;
                    if (x < box[2]) Ground(g, new Rectangle(x, 0, box[2] - x, box[3]), Look.Soften);
                    return 0;
                }
                if (d.Stage != OneBefore) return 0;
                int n = (int)d.Item;
                if (n >= Columns.Count) return 0;
                var r = Rectangle.FromLTRB(d.L, d.T, d.R, d.B);
                var k = (Column)Columns[n].Tag;
                bool by = k == Sorted;
                Ground(g, r, (d.State & 1) != 0 ? Look.Chosen : Look.Soften);
                if (r.Right < ClientSize.Width - 2) using (var p = new Pen(Look.Line)) g.DrawLine(p, r.Right - 1, r.Top + Ui.Px(8), r.Right - 1, r.Bottom - Ui.Px(8));       // here it can be made wider
                var color = by ? Look.StrongOnSoft : Look.Soft;
                int edge = Ui.Px(10), arrow = by ? Ui.Px(15) : 0, wide = Math.Max(0, Math.Min(Ui.Wide(k.Title, Face.Title, 14), r.Width - 2 * edge - arrow));
                int left = k.Right ? r.Right - edge - arrow - wide : r.Left + edge;
                Ui.Write(g, k.Title, Face.Title, 14, new Rectangle(left, r.Top, wide, r.Height), color, Ui.Line);
                if (by)
                {
                    float x = left + wide + Ui.Px(5), y = r.Top + r.Height / 2f, s = Ui.Px(4);
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    using (var b = new SolidBrush(color)) g.FillPolygon(b, Down ? new[] { new PointF(x, y - s / 2), new PointF(x + 2 * s, y - s / 2), new PointF(x + s, y + s) } : new[] { new PointF(x, y + s / 2), new PointF(x + 2 * s, y + s / 2), new PointF(x + s, y - s) });
                }
                return Done;
            }
        }

        static void Ground(Graphics g, Rectangle r, Color c)
        {
            using (var b = new SolidBrush(c)) g.FillRectangle(b, r);
            using (var p = new Pen(Look.Line)) g.DrawLine(p, r.Left, r.Bottom - 1, r.Right, r.Bottom - 1);
        }

        int DrawRow(Draw d)
        {
            if (d.Stage == Before) return AskEach;
            if (d.Stage != OneBefore) return 0;
            int i = (int)d.Item;
            var f = FileAt == null ? null : FileAt(i);
            var r = Rectangle.FromLTRB(d.L, d.T, d.R, d.B);
            if (r.Height <= 0) return Done;
            int state = (int)SendMessageW(Handle, 0x102C, (IntPtr)i, (IntPtr)3);
            bool chosen = (state & 2) != 0;
            using (var g = Graphics.FromHdc(d.Hdc))
            {
                r = new Rectangle(0, r.Top, Math.Max(ClientSize.Width, r.Right), r.Height);
                using (var b = new SolidBrush(chosen ? Look.Chosen : Look.Plate)) g.FillRectangle(b, r);
                using (var p = new Pen(Look.Thin)) g.DrawLine(p, r.Left, r.Bottom - 1, r.Right, r.Bottom - 1);
                if (f == null) return Done;
                Color ink = chosen ? Look.InkOnChosen : Look.InkOnPlate, soft = chosen ? Look.InkOnChosen : Look.Soft;
                var order = new List<ColumnHeader>();
                foreach (ColumnHeader h in Columns) order.Add(h);
                order.Sort((a, b) => a.DisplayIndex.CompareTo(b.DisplayIndex));
                int x = d.L, edge = Ui.Px(10);
                foreach (var h in order)
                {
                    var k = (Column)h.Tag;
                    var cell = new Rectangle(x + edge, r.Top, h.Width - 2 * edge, r.Height - 1);
                    x += h.Width;
                    if (cell.Width <= 0) continue;
                    if (k.Code == "ime")
                    {
                        g.SetClip(new Rectangle(cell.Left - edge, cell.Top, h.Width, cell.Height));
                        Sign(g, f, new Rectangle(cell.Left, cell.Top + (cell.Height - Ui.Px(18)) / 2, Ui.Px(35), Ui.Px(18)));
                        g.ResetClip();
                        cell = Rectangle.FromLTRB(Math.Min(cell.Left + Badge, cell.Right), cell.Top, cell.Right, cell.Bottom);
                        if (cell.Width > 0) Ui.Write(g, f.Name, Face.Medium, 14.5, cell, ink, Ui.Line);
                    }
                    else if (k.Code == "mapa") Ui.Write(g, Shorter(f.Folder, cell.Width), Face.Usual, 14.5, cell, soft, Ui.Line);
                    else Ui.Write(g, k.Text(f), Face.Usual, 14.5, cell, ink, k.Right ? Ui.ToTheRight : Ui.Line);
                }
                if (chosen) using (var b = new SolidBrush(Look.Mark)) g.FillRectangle(b, 0, r.Top, Ui.Px(4), r.Height);
                if ((state & 1) != 0 && Focused && SelectedIndices.Count != 1) using (var p = new Pen(Look.Strong)) g.DrawRectangle(p, 0, r.Top, ClientSize.Width - 1, r.Height - 2);     // from here the arrow keys go on
            }
            return Done;
        }

        /// <summary>
        /// A path that is too long loses its beginning: what tells the folders apart is at the end. Where only "RISBE" would be left and there is
        /// still room, the folder above it comes too, and then the end has the dots.
        /// </summary>
        static string Shorter(string path, int wide)
        {
            if (Ui.Wide(path, Face.Usual, 14.5) <= wide) return path;
            string longer = null;
            for (int i = path.IndexOf('\\', path.StartsWith("\\\\") ? 2 : 0); i >= 0 && i < path.Length - 1; i = path.IndexOf('\\', i + 1))
            {
                string s = "…" + path.Substring(i);
                int w = Ui.Wide(s, Face.Usual, 14.5);
                if (w <= wide) return longer != null && w < wide * 0.6 ? longer : s;
                longer = s;
            }
            return longer ?? path;
        }

        // The kinds of files have the same colors as in the other apps where these have them.
        static readonly Dictionary<string, int> Colors = new Dictionary<string, int>
        {
            { "dwg", 0x1F6AA5 }, { "dxf", 0x2F7D74 }, { "step", 0x5B4397 }, { "stp", 0x5B4397 }, { "pdf", 0xA92A1A },
            { "xls", 0x2D6F1B }, { "xlsx", 0x2D6F1B }, { "xlsm", 0x2D6F1B }, { "ods", 0x2D6F1B }, { "csv", 0x2D6F1B },
            { "doc", 0x3A4FA0 }, { "docx", 0x3A4FA0 }, { "odt", 0x3A4FA0 }, { "rtf", 0x3A4FA0 }, { "ppt", 0xA8430F }, { "pptx", 0xA8430F },
        };

        static void Sign(Graphics g, Found f, Rectangle r)
        {
            if (f.IsFolder)
            {
                float u = r.Height / 18f, x = r.Left + (r.Width - 24 * u) / 2, y = r.Top;
                var was = g.SmoothingMode;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                var p = new[] { new PointF(x + u, y + 2 * u), new PointF(x + 9 * u, y + 2 * u), new PointF(x + 11.5f * u, y + 5 * u), new PointF(x + 23 * u, y + 5 * u), new PointF(x + 23 * u, y + 16 * u), new PointF(x + u, y + 16 * u) };
                using (var b = new SolidBrush(Look.Gold)) g.FillPolygon(b, p);
                using (var pen = new Pen(Look.GoldDark, 1.2f * u) { LineJoin = System.Drawing.Drawing2D.LineJoin.Round }) g.DrawPolygon(pen, p);
                g.SmoothingMode = was;
                return;
            }
            string e = System.IO.Path.GetExtension(f.Name).TrimStart('.').ToLowerInvariant();
            int color;
            if (!Colors.TryGetValue(e, out color)) color = 0x4F6168;
            if (e.Length > 4) e = e.Substring(0, 4);
            Ui.Box(g, r, 4.5, Color.FromArgb(255, Color.FromArgb(color)), Color.Empty);
            Ui.Write(g, e.ToUpperInvariant(), Face.Title, 11.5, r, Color.White, Ui.Centered);
        }
    }
}
