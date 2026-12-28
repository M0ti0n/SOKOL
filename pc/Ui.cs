using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Sokol.Pc
{
    enum Face { Usual, Medium, Strong, Title }

    /// <summary>
    /// Letters, sizes and small pictures, the same as in the other apps of the family. All sizes are numbers for a screen without scaling;
    /// <see cref="Px"/> makes them bigger with the scaling of the screen and with the size of letters that a person has chosen in Windows.
    /// </summary>
    static class Ui
    {
        [DllImport("gdi32")] static extern IntPtr AddFontMemResourceEx(IntPtr data, int size, IntPtr nothing, out int count);
        [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr window, int what, ref int value, int size);

        public static readonly float Factor = MakeFactor();
        static readonly PrivateFontCollection own = new PrivateFontCollection();
        static readonly Dictionary<string, Font> made = new Dictionary<string, Font>();
        static readonly string[] Names = { "Barlow", "Barlow Medium", "Barlow SemiBold", "Barlow Semi Condensed SemiBold" };
        static readonly FontFamily[] families = Load();

        static float MakeFactor()
        {
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) return Math.Max(1, SystemFonts.MessageBoxFont.SizeInPoints / 9) * g.DpiX / 96;
        }

        public static int Px(double n) { return (int)Math.Round(n * Factor); }

        /// <summary>The letters are in the program itself, so nothing has to be installed. Windows gets them twice: for its own controls and for .NET.</summary>
        static FontFamily[] Load()
        {
            var l = new FontFamily[Names.Length];
            try
            {
                foreach (string file in new[] { "Barlow-Regular", "Barlow-Medium", "Barlow-SemiBold", "BarlowSemiCondensed-SemiBold" })
                    using (var s = typeof(Ui).Assembly.GetManifestResourceStream(file + ".ttf"))
                    {
                        if (s == null) continue;
                        var b = new byte[s.Length];
                        for (int n = 0, k; n < b.Length && (k = s.Read(b, n, b.Length - n)) > 0;) n += k;
                        var at = Marshal.AllocCoTaskMem(b.Length);             // stays as long as the program
                        Marshal.Copy(b, 0, at, b.Length);
                        int count;
                        if (Native.Show != -1) AddFontMemResourceEx(at, b.Length, IntPtr.Zero, out count);
                        own.AddMemoryFont(at, b.Length);
                    }
                for (int i = 0; i < l.Length; i++) l[i] = Array.Find(own.Families, f => f.Name == Names[i]);
            }
            catch (Exception e) when (e is ExternalException || e is ArgumentException || e is FileNotFoundException) { }     // then with the letters of Windows
            return l;
        }

        /// <summary>size: in pixels on a screen without scaling</summary>
        public static Font Letters(Face face, double size)
        {
            string key = face + ":" + size.ToString(CultureInfo.InvariantCulture);
            Font f;
            if (made.TryGetValue(key, out f)) return f;
            var family = families[(int)face];
            f = family != null ? new Font(family, (float)(size * Factor), FontStyle.Regular, GraphicsUnit.Pixel) : OfWindows(face, size);
            return made[key] = f;
        }

        static Font OfWindows(Face face, double size) { return new Font(SystemFonts.MessageBoxFont.FontFamily, (float)(size * Factor * 0.86), face >= Face.Strong ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel); }

        /// <summary>For this text: our letters, or those of Windows if ours do not have all the characters (Cyrillic, for example).</summary>
        public static Font Letters(Face face, double size, string text)
        {
            foreach (char c in text)
                if (c > 0x7E && !(c >= 0xA0 && c < 0x114) && !(c > 0x115 && c < 0x149 && c != 0x12C && c != 0x132 && c != 0x138 && c != 0x13F) && !(c > 0x149 && c < 0x17F && c != 0x14E) && "–—‘’‚“”„†‡•…‰€™ΔΩμπ≤≥≠≈∞−".IndexOf(c) < 0)
                {
                    string key = "Windows " + face + ":" + size.ToString(CultureInfo.InvariantCulture);
                    Font f;
                    return made.TryGetValue(key, out f) ? f : made[key] = OfWindows(face, size);
                }
            return Letters(face, size);
        }

        const TextFormatFlags Plain = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.PreserveGraphicsTranslateTransform;
        public const TextFormatFlags Line = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis, Centered = Line | TextFormatFlags.HorizontalCenter, ToTheRight = Line | TextFormatFlags.Right;
        public const TextFormatFlags Lines = TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl;          // breaks also inside a word that is too long, as a path can be

        public static void Write(Graphics g, string s, Face face, double size, Rectangle r, Color c, TextFormatFlags how) { TextRenderer.DrawText(g, s, Letters(face, size, s), r, c, how | Plain); }
        public static int Wide(string s, Face face, double size) { return s.Length == 0 ? 0 : TextRenderer.MeasureText(s, Letters(face, size, s), Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width; }
        public static int High(string s, Face face, double size, int width, TextFormatFlags how = Lines) { return s.Length == 0 ? 0 : TextRenderer.MeasureText(s, Letters(face, size, s), new Size(width, int.MaxValue), how | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Height; }

        public static GraphicsPath Round(RectangleF r, float by)
        {
            var p = new GraphicsPath();
            float d = Math.Min(2 * by, Math.Min(r.Width, r.Height));
            if (d < 1) { p.AddRectangle(r); return p; }
            p.AddArc(r.Left, r.Top, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        /// <summary>A round corner box. line: Color.Empty for none.</summary>
        public static void Box(Graphics g, Rectangle r, double by, Color fill, Color line, double thick = 1.5)
        {
            var was = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float t = line.IsEmpty ? 0 : (float)Math.Max(1, thick * Factor);
            var inner = new RectangleF(r.Left + t / 2, r.Top + t / 2, r.Width - t - (t > 0 ? 0 : 0.5f), r.Height - t - (t > 0 ? 0 : 0.5f));
            using (var p = Round(inner, (float)(by * Factor)))
            {
                if (!fill.IsEmpty) using (var b = new SolidBrush(fill)) g.FillPath(b, p);
                if (t > 0) using (var pen = new Pen(line, t)) g.DrawPath(pen, p);
            }
            g.SmoothingMode = was;
        }

        // ---- small pictures: the same line drawings as in the other apps, on a field of 24 x 24 ---------------------------

        static readonly Dictionary<string, string> Drawings = new Dictionary<string, string>
        {
            { "search", "M4 10.5a6.5 6.5 0 1013 0a6.5 6.5 0 10-13 0M15.3 15.3L21 21" },
            { "nothing", "M4 10.5a6.5 6.5 0 1013 0a6.5 6.5 0 10-13 0M15.3 15.3L21 21M7.5 10.5h6" },
            { "away", "M3 5h18v6H3zM3 14h9M3 14v5h9M6.5 8h.01M16 15l5 5M21 15l-5 5" },
            { "gear", "M9 12a3 3 0 106 0a3 3 0 10-6 0M10.3 5.2L10.6 2.8L13.4 2.8L13.7 5.2L15.6 6.0L17.5 4.5L19.5 6.5L18.0 8.4L18.8 10.3L21.2 10.6L21.2 13.4L18.8 13.7L18.0 15.6L19.5 17.5L17.5 19.5L15.6 18.0L13.7 18.8L13.4 21.2L10.6 21.2L10.3 18.8L8.4 18.0L6.5 19.5L4.5 17.5L6.0 15.6L5.2 13.7L2.8 13.4L2.8 10.6L5.2 10.3L6.0 8.4L4.5 6.5L6.5 4.5L8.4 6.0Z" },
            { "info", "M3 12a9 9 0 1018 0a9 9 0 10-18 0M12 11v5M12 8h.01" },
            { "open", "M14 4h6v6M20 4l-9 9M10 5H5v14h14v-5" },
            { "folder", "M3 6h6l2 3h10v10H3z" },
            { "copy", "M8 8h12v12H8zM16 8V4H4v12h4" },
            { "path", "M9 15l6-6M10 6l2-2a4.5 4.5 0 016.5 6.5l-2 2M14 18l-2 2a4.5 4.5 0 01-6.5-6.5l2-2" },
            { "columns", "M3 5h18v14H3zM9 5v14M15 5v14" },
            { "hide", "M2 12s4-7 10-7 10 7 10 7-4 7-10 7S2 12 2 12zM9 12a3 3 0 106 0a3 3 0 10-6 0M4 4l16 16" },
            { "plus", "M12 5v14M5 12h14" },
            { "back", "M9 6L4 11l5 5M4 11h10a6 6 0 016 6v1" },
            { "close", "M6 6l12 12M18 6L6 18" },
            { "others", "M3 8h11v11H3zM8 8V4h13v11h-7M6.5 11.5l4 4M10.5 11.5l-4 4" },
            { "again", "M4 5v5h5M4.5 10a8 8 0 11-.5 4" },
            { "tick", "M5 12l5 5L19 7" },
            { "down", "M5 9l7 7 7-7" },
            { "right", "M9 5l7 7-7 7" },
        };
        static readonly Dictionary<string, GraphicsPath> paths = new Dictionary<string, GraphicsPath>();

        public static void Picture(Graphics g, string name, Rectangle r, Color c, double thick = 1.8)
        {
            GraphicsPath p;
            if (!paths.TryGetValue(name, out p)) paths[name] = p = Read(Drawings[name]);
            var was = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TranslateTransform(r.Left, r.Top);
            g.ScaleTransform(r.Width / 24f, r.Height / 24f);
            using (var pen = new Pen(c, (float)thick) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) g.DrawPath(pen, p);
            g.Restore(was);
        }

        /// <summary>Reads the lines of an SVG drawing: M L H V C S A Z, also written close together.</summary>
        static GraphicsPath Read(string d)
        {
            var path = new GraphicsPath();
            int i = 0;
            float x = 0, y = 0, sx = 0, sy = 0, cx = 0, cy = 0;
            char what = 'M';
            Func<bool> more = () => { while (i < d.Length && (d[i] == ' ' || d[i] == ',')) i++; return i < d.Length && !char.IsLetter(d[i]); };
            Func<float> number = () =>
            {
                more();
                int from = i;
                bool dot = false;
                if (d[i] == '-') i++;
                while (i < d.Length && (char.IsDigit(d[i]) || d[i] == '.' && !dot)) { dot |= d[i] == '.'; i++; }
                return float.Parse(d.Substring(from, i - from), CultureInfo.InvariantCulture);
            };
            Func<bool> flag = () => { more(); return d[i++] == '1'; };
            while (i < d.Length)
            {
                if (!more()) { if (i >= d.Length) break; what = d[i++]; }
                bool from = char.IsLower(what);
                float ox = from ? x : 0, oy = from ? y : 0, nx = x, ny = y;
                char k = char.ToUpperInvariant(what);
                if (k == 'Z') { path.CloseFigure(); x = cx = sx; y = cy = sy; continue; }
                if (k == 'M') { x = cx = sx = ox + number(); y = cy = sy = oy + number(); path.StartFigure(); what = from ? 'l' : 'L'; continue; }
                if (k == 'L') { nx = ox + number(); ny = oy + number(); }
                else if (k == 'H') nx = ox + number();
                else if (k == 'V') ny = oy + number();
                else if (k == 'C' || k == 'S')
                {
                    float ax = k == 'C' ? ox + number() : 2 * x - cx, ay = k == 'C' ? oy + number() : 2 * y - cy;
                    float bx = ox + number(), by = oy + number();
                    nx = ox + number(); ny = oy + number();
                    path.AddBezier(x, y, ax, ay, bx, by, nx, ny);
                    x = nx; y = ny; cx = bx; cy = by;
                    continue;
                }
                else                                           // A: here always a part of a circle
                {
                    float r = number(); number(); number();
                    bool large = flag(), sweep = flag();
                    nx = ox + number(); ny = oy + number();
                    double dx = nx - x, dy = ny - y, q = Math.Sqrt(dx * dx + dy * dy);
                    r = Math.Max(r, (float)(q / 2));
                    double h = Math.Sqrt(Math.Max(0, r * r - q * q / 4)) * (large == sweep ? -1 : 1);
                    double mx = (x + nx) / 2 - h * dy / q, my = (y + ny) / 2 + h * dx / q;
                    double a = Math.Atan2(y - my, x - mx) * 180 / Math.PI, b = Math.Atan2(ny - my, nx - mx) * 180 / Math.PI - a;
                    if (sweep && b < 0) b += 360;
                    if (!sweep && b > 0) b -= 360;
                    path.AddArc((float)(mx - r), (float)(my - r), 2 * r, 2 * r, (float)a, (float)b);
                    x = cx = nx; y = cy = ny;
                    continue;
                }
                path.AddLine(x, y, nx, ny);
                x = cx = nx; y = cy = ny;
            }
            return path;
        }

        /// <summary>Round corners where Windows can do that (Windows 11).</summary>
        public static void RoundWindow(IntPtr window)
        {
            if (Native.Show == -1) return;
            int round = 2;
            try { DwmSetWindowAttribute(window, 33, ref round, 4); }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
        }

        static Bitmap falcon;
        /// <summary>The falcon, from the icon of the program.</summary>
        public static void Falcon(Graphics g, Rectangle r)
        {
            if (falcon == null)
                using (var s = typeof(Ui).Assembly.GetManifestResourceStream("sokol.ico"))
                {
                    if (s == null) return;
                    using (var i = new Icon(s, 128, 128)) falcon = i.ToBitmap();
                }
            var was = g.Save();
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(falcon, r);
            g.Restore(was);
        }
    }

    // ---- controls: ordinary controls of Windows, so keyboard and screen readers work as everywhere; only the drawing is ours --------

    /// <summary>A text, also with several lines. The first line can be a title.</summary>
    sealed class Words : Label
    {
        public Face Face;
        public double Letters = 15;
        public bool Quote;                                     // on a soft ground, as names of files are

        public Words() { UseMnemonic = false; AutoSize = false; Margin = Padding.Empty; }

        int Around { get { return Quote ? Ui.Px(10) : 0; } }
        public override Size GetPreferredSize(Size most) { return new Size(most.Width, Ui.High(Text, Face, Letters, most.Width - 2 * Around) + 2 * Around + Ui.Px(1)); }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent.BackColor);
            if (Quote) Ui.Box(e.Graphics, ClientRectangle, 8, BackColor, SystemInformation.HighContrast ? Look.Line : Color.Empty);
            Ui.Write(e.Graphics, Text, Face, Letters, Rectangle.Inflate(ClientRectangle, -Around, -Around), ForeColor, Ui.Lines);
        }
    }

    /// <summary>One line of text, in the middle of its height; what is too long ends with dots.</summary>
    sealed class OneLine : Label
    {
        public OneLine() { UseMnemonic = false; AutoSize = false; Margin = Padding.Empty; DoubleBuffered = ResizeRedraw = true; }
        protected override void OnPaint(PaintEventArgs e) { e.Graphics.Clear(BackColor); Ui.Write(e.Graphics, Text, Face.Usual, 14, ClientRectangle, ForeColor, Ui.Line); }
    }

    enum Way { Usual, Main, Link, Quiet, Choice }

    /// <summary>A button. Quiet: only a cross; Link: words with a line under them; Choice: opens a menu.</summary>
    sealed class Knob : Button
    {
        public Way Way;
        bool over, down;

        public Knob()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            UseMnemonic = false;
            Margin = Padding.Empty;
        }

        public Size Best { get { return new Size(Way == Way.Link ? Ui.Wide(Text, Face.Strong, 14) + Ui.Px(10) : Math.Max(Ui.Px(104), Ui.Wide(Text, Face.Strong, 15) + Ui.Px(36)), Ui.Px(Way == Way.Link ? 26 : 40)); } }

        /// <summary>For screen readers, when the words on the button do not say enough.</summary>
        public string Said { set { AccessibleName = value; if (IsHandleCreated) Native.Name(this, value); } }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); if (AccessibleName != null) Native.Name(this, AccessibleName); }

        protected override void OnMouseEnter(EventArgs e) { over = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { over = down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var r = ClientRectangle;
            var ground = BackColor;
            g.Clear(ground);
            if (Way == Way.Quiet)
            {
                if (over) Ui.Box(g, r, 6, down ? Look.Chosen : Look.Soften, Color.Empty);
                int s = Ui.Px(18);
                Ui.Picture(g, "close", new Rectangle(r.Left + (r.Width - s) / 2, r.Top + (r.Height - s) / 2, s, s), over ? Look.Ink : ForeColor, 2);
            }
            else if (Way == Way.Link)
            {
                Ui.Write(g, Text, Face.Strong, 14, r, Look.Strong, Ui.Centered);
                int wide = Ui.Wide(Text, Face.Strong, 14), y = r.Top + r.Height / 2 + Ui.Px(8);
                using (var p = new Pen(Look.Strong, Math.Max(1, Ui.Px(over ? 2 : 1)))) g.DrawLine(p, (r.Width - wide) / 2, y, (r.Width + wide) / 2, y);
            }
            else
            {
                bool main = Way == Way.Main;
                Ui.Box(g, r, 8, main ? over ? Look.StrongDark : Look.Strong : over ? Look.Soften : Look.Plate, main ? over ? Look.StrongDark : Look.Strong : Look.Line);
                var c = main ? Look.OnStrong : Look.InkOnPlate;
                if (Way == Way.Choice)
                {
                    int s = Ui.Px(14);
                    Ui.Write(g, Text, Face.Title, 15, Rectangle.FromLTRB(Ui.Px(12), 0, r.Right - s - Ui.Px(16), r.Bottom), c, Ui.Line);
                    Ui.Picture(g, "down", new Rectangle(r.Right - s - Ui.Px(11), (r.Height - s) / 2, s, s), c, 2.6);
                }
                else Ui.Write(g, Text, Face.Strong, 15, r, c, Ui.Centered);
            }
            if (Focused) Ui.Box(g, r, Way == Way.Usual || Way == Way.Main || Way == Way.Choice ? 8 : 6, Color.Empty, Look.Gold, 2.5);
        }
    }

    /// <summary>A box to tick. The words in brackets at the end are an explanation.</summary>
    sealed class Tick : CheckBox
    {
        public Tick()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            UseMnemonic = false;
            AutoSize = false;
            Margin = Padding.Empty;
        }

        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            int s = Ui.Px(21), y = (Height - s) / 2, x = s + Ui.Px(14);
            Draw(g, new Rectangle(Ui.Px(3), y, s, s), Checked, true);
            if (Focused) Ui.Box(g, Rectangle.Inflate(new Rectangle(Ui.Px(3), y, s, s), Ui.Px(3), Ui.Px(3)), 7, Color.Empty, Look.Gold, 2.5);
            int cut = Text.IndexOf(" (", StringComparison.Ordinal);
            string name = cut < 0 ? Text : Text.Substring(0, cut), more = cut < 0 ? "" : Text.Substring(cut + 2).TrimEnd(')');
            Ui.Write(g, name, Face.Strong, 15, new Rectangle(x, 0, Width - x, Height), Look.InkOnPlate, Ui.Line);
            x += Ui.Wide(name, Face.Strong, 15) + Ui.Px(10);
            Ui.Write(g, more, Face.Usual, 14, new Rectangle(x, 0, Width - x, Height), Look.Soft, Ui.Line);
        }

        public static void Draw(Graphics g, Rectangle r, bool on, bool can)
        {
            Ui.Box(g, r, 5, on ? can ? Look.Strong : Look.Soft : Look.Plate, on ? can ? Look.Strong : Look.Soft : Look.Edge);
            if (on) Ui.Picture(g, "tick", Rectangle.Inflate(r, -r.Width / 6, -r.Height / 6), Look.OnStrong, 3);
        }
    }

    /// <summary>A few choices side by side, one of them chosen. If there is not enough room, one button with a menu.</summary>
    sealed class Choice : Control
    {
        sealed class Part : RadioButton
        {
            public Choice Whole;
            bool over;

            public Part()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                UseMnemonic = false;
                AutoSize = false;
                Margin = Padding.Empty;
                Appearance = Appearance.Button;
            }

            protected override void OnMouseEnter(EventArgs e) { over = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { over = false; Invalidate(); base.OnMouseLeave(e); }
            protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
            protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.Clear(Whole.BackColor);
                g.TranslateTransform(-Left, 0);
                var all = Whole.ClientRectangle;
                Ui.Box(g, all, 8, Look.Plate, Look.Line);                       // the whole row, of which this is a part
                g.ResetTransform();
                int t = Math.Max(1, Ui.Px(1.5));
                bool first = Left == 0, last = Right >= Whole.Width;
                var r = Rectangle.FromLTRB(t, t, last ? Width - t : Width, Height - t);
                if (Checked || over)
                    using (var p = Ui.Round(Rectangle.FromLTRB(first ? r.Left : r.Left - Ui.Px(20), r.Top, last ? r.Right : r.Right + Ui.Px(20), r.Bottom), Ui.Px(6.5)))
                    using (var b = new SolidBrush(Checked ? Look.Chosen : Look.Soften))
                    {
                        g.SetClip(r);
                        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                        g.FillPath(b, p);
                        g.ResetClip();
                    }
                if (!first) using (var b = new SolidBrush(Look.Line)) g.FillRectangle(b, 0, t, Math.Max(1, Ui.Px(1)), Height - 2 * t);
                Ui.Write(g, Text, Face.Title, 15, new Rectangle(t / 2, 0, Width - t / 2, Height), Checked ? Look.OnChosen : Look.InkOnPlate, Ui.Centered);
                if (Focused) Ui.Box(g, Rectangle.Inflate(ClientRectangle, 0, 0), 8, Color.Empty, Look.Gold, 2.5);
            }
        }

        readonly Part[] parts;
        readonly Knob one = new Knob { Way = Way.Choice, Visible = false };
        readonly int[] widths;
        int chosen;
        bool setting;
        public event Action Changed;

        public Choice(string name, params string[] names)
        {
            SetStyle(ControlStyles.Selectable, false);
            AccessibleName = Text = name;
            parts = Array.ConvertAll(names, n => new Part { Text = n, Whole = this });
            widths = Array.ConvertAll(names, n => Ui.Wide(n, Face.Title, 15) + Ui.Px(26));
            for (int i = 0; i < parts.Length; i++)
            {
                int k = i;
                parts[i].CheckedChanged += (s, e) => { if (!setting && parts[k].Checked) Index = k; };
                Controls.Add(parts[i]);
            }
            parts[0].Checked = true;
            one.Click += (s, e) =>
            {
                var m = new Popup();
                for (int i = 0; i < parts.Length; i++) { int k = i; m.Add(parts[i].Text, null, () => Index = k).Checked = i == chosen; }
                m.Once(one.PointToScreen(new Point(0, one.Height + 2)));
            };
            Controls.Add(one);
            Size = Best;
        }

        public Size Best { get { int w = 0; foreach (int x in widths) w += x; return new Size(w, Ui.Px(42)); } }
        public Size Least { get { return new Size(Ui.Px(132), Ui.Px(42)); } }

        public int Index
        {
            get { return chosen; }
            set
            {
                bool other = chosen != value;
                chosen = value;
                setting = true;
                parts[value].Checked = true;
                setting = false;
                one.Text = parts[value].Text;
                one.Said = Text + ": " + one.Text;
                if (other && Changed != null) Changed();
            }
        }

        /// <summary>One button instead of the row.</summary>
        public bool Small { get { return one.Visible; } set { if (one.Visible == value && one.Text.Length > 0) return; Index = chosen; one.Visible = value; foreach (var p in parts) p.Visible = !value; PerformLayout(); } }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (parts == null) return;
            one.SetBounds(0, 0, Width, Height);
            for (int i = 0, x = 0; i < parts.Length; x += widths[i++]) parts[i].SetBounds(x, 0, widths[i], Height);
        }

        protected override void OnBackColorChanged(EventArgs e) { base.OnBackColorChanged(e); if (one != null) one.BackColor = BackColor; }
    }

    /// <summary>A box to type in, with round corners and a gold edge while the keyboard is there.</summary>
    sealed class Field : Control
    {
        public readonly TextBox Box = new TextBox { BorderStyle = BorderStyle.None, AutoSize = false };
        public readonly Knob Clear = new Knob { Way = Way.Quiet, AccessibleName = "Pobriši iskanje", TabStop = false, Visible = false };
        readonly bool search;
        bool bad;

        public Field(bool search, string name)
        {
            this.search = search;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            Box.AccessibleName = name;
            Box.Font = search ? Ui.Letters(Face.Medium, 19) : Ui.Letters(Face.Usual, 16);
            Box.GotFocus += (s, e) => Invalidate();
            Box.LostFocus += (s, e) => Invalidate();
            Box.TextChanged += (s, e) => Clear.Visible = search && Box.TextLength > 0;
            Clear.Click += (s, e) => { Box.Clear(); Box.Focus(); };
            Box.Height = Box.Font.Height + Ui.Px(5);           // otherwise the lower part of g and j is cut off
            Controls.Add(Box);
            Controls.Add(Clear);
            Height = Ui.Px(42);
            Cursor = Cursors.IBeam;
            Clear.Cursor = Cursors.Default;
        }

        /// <summary>What is in it cannot be used.</summary>
        public bool Bad { set { bad = value; Invalidate(); } }

        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Box.Focus(); }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (Box == null) return;
            int s = Ui.Px(32), left = Ui.Px(search ? 43 : 12);
            Clear.SetBounds(Width - s - Ui.Px(6), (Height - s) / 2, s, s);
            Box.SetBounds(left, (Height - Box.Height) / 2 + Ui.Px(1), Math.Max(10, Width - left - (search ? s + Ui.Px(10) : Ui.Px(12))), Box.Height);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            Box.BackColor = Clear.BackColor = Look.Plate;
            Box.ForeColor = Look.InkOnPlate;
            Clear.ForeColor = Look.Soft;
            Ui.Box(e.Graphics, ClientRectangle, 8, Look.Plate, bad ? Look.Wrong : Box.Focused ? Look.Gold : Look.Line, Box.Focused || bad ? 2.5 : 1.5);
            int s = Ui.Px(20);
            if (search) Ui.Picture(e.Graphics, "search", new Rectangle(Ui.Px(14), (Height - s) / 2, s, s), Look.Strong, 2);
        }
    }

    /// <summary>The white sheet with round corners on which the list lies.</summary>
    sealed class Sheet : Control
    {
        public readonly Panel Inside = new Panel();

        public Sheet()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            Controls.Add(Inside);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (Inside == null || Width < 20 || Height < 20) return;
            int t = Math.Max(1, Ui.Px(1));
            var r = new Rectangle(t, t, Width - 2 * t, Height - 2 * t);
            if (Inside.Bounds == r && Inside.Region != null) return;
            Inside.Bounds = r;
            using (var p = Ui.Round(new RectangleF(0, 0, r.Width, r.Height), Ui.Px(9))) { var old = Inside.Region; Inside.Region = new Region(p); if (old != null) old.Dispose(); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            Ui.Box(e.Graphics, ClientRectangle, 10, Look.Plate, Look.Line, 1);
        }
    }

    /// <summary>What stands in the middle when there is no list: a picture, a title (the first line) and a sentence, sometimes with a button.</summary>
    sealed class Middle : Label
    {
        public readonly Knob Button = new Knob { Way = Way.Main, Text = "Nastavitve…", Visible = false };
        string picture = "search";
        bool bad;

        public Middle() { UseMnemonic = false; AutoSize = false; Dock = DockStyle.Fill; Controls.Add(Button); ResizeRedraw = true; DoubleBuffered = true; Visible = false; }

        public void Say(string text, string picture, bool bad = false, bool button = false)
        {
            this.picture = picture;
            this.bad = bad;
            Button.Visible = button;
            Text = text;
            Place(null);
            Visible = true;
            Invalidate();
        }

        protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); if (Button != null) Place(null); }

        void Place(Graphics g)
        {
            int cut = Text.IndexOf('\n');
            string title = cut < 0 ? Text : Text.Substring(0, cut), rest = cut < 0 ? "" : Text.Substring(cut + 1);
            int wide = Math.Max(20, Math.Min(Width - Ui.Px(32), Ui.Px(420))), icon = Ui.Px(46), gap = Ui.Px(6);
            int a = Ui.High(title, Face.Title, 21, wide), b = Ui.High(rest, Face.Usual, 15, wide), c = Button.Visible ? Button.Best.Height + 2 * gap : 0;
            bool room = icon + gap + a + gap + b + c + 2 * gap <= Height;         // in a low window without the picture
            int y = Math.Max(Ui.Px(4), (Height - (room ? icon + gap : 0) - a - gap - b - c) / 2), x = (Width - wide) / 2;
            if (room)
            {
                if (g != null) Ui.Picture(g, picture, new Rectangle((Width - icon) / 2, y, icon, icon), bad ? Look.Wrong : Look.Behind, 1.5);
                y += icon + gap;
            }
            if (g != null) Ui.Write(g, title, Face.Title, 21, new Rectangle(x, y, wide, a), Look.InkOnPlate, Ui.Lines | TextFormatFlags.HorizontalCenter);
            y += a + gap;
            if (g != null) Ui.Write(g, rest, Face.Usual, 15, new Rectangle(x, y, wide, b), Look.Soft, Ui.Lines | TextFormatFlags.HorizontalCenter);
            y += b + 2 * gap;
            if (g == null) { Button.BackColor = Look.Plate; Button.SetBounds((Width - Button.Best.Width) / 2, y, Button.Best.Width, Button.Best.Height); }
        }

        protected override void OnPaint(PaintEventArgs e) { e.Graphics.Clear(Look.Plate); Place(e.Graphics); }
    }

    /// <summary>The line at the bottom: what was found, what is hidden, and the state of the list on the server.</summary>
    sealed class BottomLine : Control
    {
        public readonly OneLine Left_ = new OneLine(), Hidden = new OneLine(), Right_ = new OneLine();
        public readonly Knob More = new Knob { Way = Way.Link, Visible = false };
        string few = "";
        bool? good;

        public BottomLine()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            Dock = DockStyle.Bottom;
            Height = Ui.Px(32);
            foreach (Control c in new Control[] { Left_, Hidden, More, Right_ }) Controls.Add(c);
            Left_.TextChanged += (s, e) => PerformLayout();
        }

        /// <summary>The words on the right with a green or red point; few: when there is less room.</summary>
        public void State(string text, string few, bool? good) { this.few = few; this.good = good; Tag = text; PerformLayout(); Invalidate(); }

        /// <summary>What is not shown. link: what the button beside it does; empty for nothing.</summary>
        public void Say(string hidden, string link) { Hidden.Text = hidden; More.Text = link; PerformLayout(); }

        int dot;
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (More == null || few == null) return;
            int edge = Ui.Px(14), gap = Ui.Px(12), point = Ui.Px(17), room = Width - 2 * edge;
            Func<string, int> wide = s => s.Length == 0 ? 0 : Ui.Wide(s, Face.Usual, 14) + Ui.Px(8);
            string all = Tag as string ?? "";
            int left = wide(Left_.Text), hide = More.Text.Length == 0 ? 0 : wide(Hidden.Text), link = More.Text.Length == 0 ? 0 : More.Best.Width;
            int need = left + (link > 0 ? gap + hide + link : 0) + gap;         // what somebody has just done is more important than the state on the right
            string right = need + wide(all) + point <= room ? all : need + wide(few) + point <= room ? few : "";
            int r = right.Length == 0 ? 0 : wide(right) + point;
            if (link > 0 && left + gap + hide + link + gap + r > room && Math.Min(left, room / 2) + gap + hide + link > room) hide = 0;
            left = Math.Max(0, Math.Min(left, room - r - gap - (link > 0 ? gap + hide + link : 0)));
            int x = edge, h = Height - 1;
            Left_.SetBounds(x, 1, left, h);
            x += left + gap;
            Hidden.Visible = hide > 0;
            Hidden.SetBounds(x, 1, hide, h);
            x += hide;
            More.Visible = link > 0;
            More.SetBounds(x, 1 + (h - More.Best.Height) / 2, link, More.Best.Height);
            Right_.Text = right;
            Right_.Visible = right.Length > 0;
            Right_.SetBounds(Width - edge - r + point, 1, r - point, h);
            dot = right.Length > 0 && good != null ? Width - edge - r : -1;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Look.Plate);
            foreach (Control c in Controls) c.BackColor = Look.Plate;
            Left_.ForeColor = Look.InkOnPlate;
            Hidden.ForeColor = Right_.ForeColor = Look.Soft;
            using (var p = new Pen(Look.Line)) g.DrawLine(p, 0, 0, Width, 0);
            if (dot < 0) return;
            int s = Ui.Px(9);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(good == true ? Look.Good : Look.Wrong)) g.FillEllipse(b, dot, (Height - s) / 2 + Ui.Px(1), s, s);
        }
    }
}
