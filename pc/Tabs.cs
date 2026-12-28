using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Sokol.Pc
{
    /// <summary>One search with everything that belongs to it. While its tab is in front, the window itself holds the newest state.</summary>
    sealed class Tab
    {
        public string Words = "";
        public int Kind, Top;
        public Column Sort;
        public bool Down, InList, Old = true;                  // Old: the answer is not for these words
        public Answer Answer;                                  // null: never asked, or not to be trusted any more
        public HashSet<string> Chosen = new HashSet<string>();
        public string Front;                                   // the row from which the arrow keys go on
    }

    /// <summary>
    /// The row of tabs in the title bar, with the icon on the left and the three buttons of the window on the right. It only draws and says what was clicked; the window decides.
    /// Tabs become narrower when there are more of them. When even that is not enough, an arrow at the end shows a menu with all of them.
    /// </summary>
    sealed class TabRow : Control
    {
        const int Nothing = -1, Plus = -2, All = -3;

        public event Action<int> Choose, Shut;
        public event Action New;
        public event Action<int, int> Moved;                   // from, to
        public event Action<int, Point> Menu;                  // the tab and the place on the screen
        public event Action<Point> ShowAll;

        string[] titles = { "" };
        int active, first, shown = 1, wide;                    // first, shown: which tabs have a place now
        int under = Nothing, pressed = Nothing;
        bool underX, pressedX, dragging;
        Point start;
        readonly ToolTip tip = new ToolTip();

        public TabRow()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);         // a click must not take the keyboard away from the search
            TabStop = false;
            Text = AccessibleName = "Zavihki";
            AccessibleRole = AccessibleRole.PageTabList;
        }

        // ---- the part that belongs to the title of the window ------------------------------------------------------------

        bool awake = true, full;
        int hover;
        public Icon Picture;
        public int Pressed { get; private set; }

        /// <summary>The window is in front.</summary>
        public bool Awake { set { if (awake == value) return; awake = value; Invalidate(); } }

        /// <summary>The window fills the screen.</summary>
        public bool Full { set { if (full == value) return; full = value; Invalidate(); } }

        public void Hover(int button) { if (hover == button) return; hover = button; if (button != Pressed) Pressed = 0; Invalidate(); }
        public void Press(int button) { Pressed = button; Invalidate(); }

        public Rectangle ButtonPlace(int button)
        {
            int w = Unit * 3;
            return new Rectangle(Width - w * (button == Hit.Close ? 1 : button == Hit.Maximize ? 2 : 3), 0, w, Height - 1);
        }

        public int Zone(Point p)
        {
            if (!full && p.Y < Edge) return p.X < Unit ? Hit.TopLeft : p.X >= Width - Unit ? Hit.TopRight : Hit.Top;       // here the window is made higher
            foreach (int b in new[] { Hit.Minimize, Hit.Maximize, Hit.Close }) if (ButtonPlace(b).Contains(p)) return b;
            if (p.X < Begin) return Hit.SystemMenu;
            bool x;
            return At(p, out x) == Nothing ? Hit.Caption : Hit.Client;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x84 && Native.Show != -1)            // everything that is not a tab is left to the window behind
            {
                long l = m.LParam.ToInt64();
                if (Zone(PointToClient(new Point((short)(l & 0xFFFF), (short)((l >> 16) & 0xFFFF)))) != Hit.Client) { m.Result = (IntPtr)Hit.Through; return; }
            }
            base.WndProc(ref m);
        }

        public void Fill(string[] titles, int active)
        {
            this.titles = titles;
            this.active = active;
            Arrange();
            Tip();
        }

        // ---- places -----------------------------------------------------------------------------------------------------

        // Everything follows the size of the letters, so it is right for every scaling of the screen.
        int Unit { get { return Font.Height; } }
        int Edge { get { return Unit / 3; } }
        int Begin { get { return SystemInformation.SmallIconSize.Width + Unit; } }

        /// <summary>How wide the row has to be, for letters of this height: icon, one tab, + and the arrow, something to hold, the three buttons.</summary>
        public int Least(int unit) { return SystemInformation.SmallIconSize.Width + unit + unit * 15 / 2 + unit * 4 + unit * 3 + unit * 9; }

        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); Height = Unit * 2; Arrange(); }
        protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Arrange(); }

        void Arrange()
        {
            int button = Unit * 2, least = Unit * 15 / 2;               // an order number still has room
            int room = ButtonPlace(Hit.Minimize).Left - Unit * 3 - Begin - button;         // something is left to hold when the window is moved
            shown = titles.Length;
            if (shown * least > room) shown = Math.Max(1, Math.Min(shown, (room - button) / least));
            if (shown < titles.Length) room -= button;
            wide = Math.Max(least, Math.Min(Unit * 13, room / shown));
            first = Math.Max(0, Math.Min(first, titles.Length - shown));
            if (active < first) first = active;
            if (active >= first + shown) first = active - shown + 1;
            Invalidate();
        }

        bool Hidden { get { return shown < titles.Length; } }
        Rectangle Place(int i) { return new Rectangle(Begin + (i - first) * wide, Edge, wide, Height - Edge); }
        Rectangle PlusPlace { get { return new Rectangle(Begin + shown * wide, Edge, Unit * 2, Height - Edge); } }
        Rectangle AllPlace { get { return new Rectangle(PlusPlace.Right, Edge, Unit * 2, Height - Edge); } }
        Rectangle XPlace(int i) { var r = Place(i); int s = Unit + Unit / 4; return new Rectangle(r.Right - s - Unit / 3, r.Top + (r.Height - s) / 2, s, s); }
        bool HasX { get { return titles.Length > 1; } }        // the only tab cannot be closed
        Rectangle WordsPlace(int i) { var r = Place(i); int left = r.Left + Unit / 2; return Rectangle.FromLTRB(left, r.Top, HasX ? XPlace(i).Left : r.Right - Unit / 3, r.Bottom); }

        int At(Point p, out bool x)
        {
            x = false;
            if (full && p.Y >= 0) p.Y = Math.Max(p.Y, Edge);   // at the very edge of the screen a tab can be hit, too
            if (PlusPlace.Contains(p)) return Plus;
            if (Hidden && AllPlace.Contains(p)) return All;
            for (int i = first; i < first + shown; i++)
                if (Place(i).Contains(p)) { x = HasX && XPlace(i).Contains(p); return i; }
            return Nothing;
        }

        // ---- drawing ----------------------------------------------------------------------------------------------------

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Look.Row);
            int size = SystemInformation.SmallIconSize.Width;
            if (Picture != null) g.DrawIcon(Picture, new Rectangle(Unit / 2, (Height - size) / 2, size, size));
            foreach (int b in new[] { Hit.Minimize, Hit.Maximize, Hit.Close }) Button(g, b);
            bool lines = SystemInformation.HighContrast;       // there all the areas have the same color, so lines keep them apart
            using (var line = new Pen(Look.Line))
            {
                if (lines) g.DrawLine(line, 0, Height - 1, Width, Height - 1);
                for (int i = first; i < first + shown; i++)
                {
                    var r = Place(i);
                    r.Width -= 2;                              // the blue between two tabs
                    using (var b = new SolidBrush(i == active ? Look.Bar : i == under && !dragging ? Look.Near : Look.Behind)) g.FillRectangle(b, r.Left, r.Top, r.Width, r.Height - (lines && i != active ? 1 : 0));
                    if (lines) g.DrawLines(line, new[] { new Point(r.Left, r.Bottom - 1), new Point(r.Left, r.Top), new Point(r.Right, r.Top), new Point(r.Right, r.Bottom - 1) });
                    if (i == active) using (var b = new SolidBrush(Look.Gold)) g.FillRectangle(b, r.Left, r.Top, r.Width, Math.Max(3, Unit / 5));
                    TextRenderer.DrawText(g, titles[i], Font, WordsPlace(i), Look.Ink, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
                    if (HasX)
                    {
                        if (i == under && underX) Light(g, XPlace(i));
                        Cross(g, XPlace(i), true);
                    }
                }
            }
            if (under == Plus) Light(g, Rectangle.Inflate(PlusPlace, -Unit / 4, -Unit / 6));
            Cross(g, PlusPlace, false);
            if (Hidden)
            {
                var r = AllPlace;
                if (under == All) Light(g, Rectangle.Inflate(r, -Unit / 4, -Unit / 6));
                int s = Unit / 4, x = r.Left + r.Width / 2, y = r.Top + r.Height / 2;
                Lines(g, new Point(x - s, y - s / 2), new Point(x, y + s - s / 2), new Point(x + s, y - s / 2));
            }
        }

        static void Light(Graphics g, Rectangle r) { using (var b = new SolidBrush(Look.Under)) g.FillRectangle(b, r); }

        /// <summary>× or +</summary>
        void Cross(Graphics g, Rectangle r, bool x)
        {
            int s = x ? Unit / 4 : Unit / 3, cx = r.Left + r.Width / 2, cy = r.Top + r.Height / 2;
            if (x) { Lines(g, new Point(cx - s, cy - s), new Point(cx + s, cy + s)); Lines(g, new Point(cx - s, cy + s), new Point(cx + s, cy - s)); }
            else { Lines(g, new Point(cx - s, cy), new Point(cx + s, cy)); Lines(g, new Point(cx, cy - s), new Point(cx, cy + s)); }
        }

        /// <summary>One of the three buttons of the window, drawn like those of Windows.</summary>
        void Button(Graphics g, int button)
        {
            var r = ButtonPlace(button);
            bool on = hover == button, close = button == Hit.Close;
            if (on) using (var b = new SolidBrush(SystemInformation.HighContrast ? SystemColors.Highlight : close ? Color.FromArgb(196, 43, 28) : Pressed == button ? Look.Behind : Look.Hover)) g.FillRectangle(b, r);
            Color c = on ? (SystemInformation.HighContrast ? SystemColors.HighlightText : close ? Color.White : Look.Ink) : awake ? Look.Ink : Look.Asleep;
            int s = Unit / 3, x = r.Left + r.Width / 2 - s, y = r.Top + r.Height / 2 - s, w = 2 * s;
            using (var pen = new Pen(c, Math.Max(1, Unit / 15)))
            {
                if (button == Hit.Minimize) g.DrawLine(pen, x, y + s, x + w, y + s);
                else if (close)
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.DrawLine(pen, x, y, x + w, y + w);
                    g.DrawLine(pen, x, y + w, x + w, y);
                    g.SmoothingMode = SmoothingMode.Default;
                }
                else if (!full) g.DrawRectangle(pen, x, y, w, w);
                else
                {
                    int d = Math.Max(2, s / 2);
                    g.DrawRectangle(pen, x, y + d, w - d, w - d);
                    g.DrawLines(pen, new[] { new Point(x + d, y + d), new Point(x + d, y), new Point(x + w, y), new Point(x + w, y + w - d), new Point(x + w - d, y + w - d) });
                }
            }
        }

        void Lines(Graphics g, params Point[] p)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(Look.Ink, Math.Max(1f, Unit / 11f))) g.DrawLines(pen, p);
            g.SmoothingMode = SmoothingMode.Default;
        }

        // ---- mouse ------------------------------------------------------------------------------------------------------

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            pressed = At(e.Location, out pressedX);
            start = e.Location;
            dragging = false;
            if (e.Button == MouseButtons.Left && pressed >= 0 && !pressedX && pressed != active && Choose != null) Choose(pressed);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool x;
            int i = At(e.Location, out x);
            if (e.Button == MouseButtons.Left && pressed >= 0 && !pressedX)
            {
                if (Math.Abs(e.X - start.X) > SystemInformation.DragSize.Width) dragging = true;
                if (dragging)                                  // the tab goes along with the mouse, also when that is a little above or below
                {
                    int to = Math.Max(first, Math.Min(first + shown - 1, first + (e.X - Begin) / wide));
                    if (to != active && Moved != null) Moved(active, to);
                }
                return;
            }
            if (i == under && x == underX) return;
            under = i;
            underX = x;
            Tip();
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            bool x, drag = dragging;
            int i = At(e.Location, out x), was = pressed;
            pressed = Nothing;
            dragging = false;
            Invalidate();
            if (drag) return;
            if (e.Button == MouseButtons.Right) { if (i >= 0 && Menu != null) Menu(i, PointToScreen(e.Location)); return; }
            if (i != was) return;                              // pressed here, let go somewhere else: changed one's mind
            if (e.Button == MouseButtons.Middle) { if (i >= 0 && Shut != null) Shut(i); }
            else if (e.Button != MouseButtons.Left) return;
            else if (i == Plus) { if (New != null) New(); }
            else if (i == All) { if (ShowAll != null) ShowAll(PointToScreen(new Point(AllPlace.Left, AllPlace.Bottom))); }
            else if (i >= 0 && x && pressedX && Shut != null) Shut(i);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            under = Nothing;
            underX = false;
            Tip();
            Invalidate();
        }

        string said = "";
        void Tip()
        {
            string s = under == Plus ? "Nov zavihek (Ctrl+T)" : under == All ? "Vsi zavihki" : under < 0 || under >= titles.Length ? "" : underX ? "Zapri zavihek (Ctrl+W)"
                : TextRenderer.MeasureText(titles[under], Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width > WordsPlace(under).Width ? titles[under] : "";
            if (s.Length > 300) s = s.Substring(0, 300) + "…";
            if (s != said) tip.SetToolTip(this, said = s);
        }

        // ---- for screen readers and tests -------------------------------------------------------------------------------

        protected override AccessibleObject CreateAccessibilityInstance() { return new Row(this); }

        sealed class Row : ControlAccessibleObject
        {
            readonly TabRow t;
            public Row(TabRow t) : base(t) { this.t = t; }
            public override int GetChildCount() { return t.titles.Length + (t.Hidden ? 2 : 1); }
            public override AccessibleObject GetChild(int i) { return i < 0 || i >= GetChildCount() ? null : new Part(t, this, i < t.titles.Length ? i : i == t.titles.Length ? Plus : All); }
            public override AccessibleObject HitTest(int x, int y)
            {
                bool cross;
                int i = t.At(t.PointToClient(new Point(x, y)), out cross);
                if (i == Nothing) return this;
                return new Part(t, this, i);
            }
        }

        sealed class Part : AccessibleObject
        {
            readonly TabRow t;
            readonly Row row;
            readonly int i;
            public Part(TabRow t, Row row, int i) { this.t = t; this.row = row; this.i = i; }
            public override AccessibleObject Parent { get { return row; } }
            public override AccessibleRole Role { get { return i >= 0 ? AccessibleRole.PageTab : AccessibleRole.PushButton; } }
            public override string Name { get { return i == Plus ? "Nov zavihek" : i == All ? "Vsi zavihki" : i < t.titles.Length ? t.titles[i] : ""; } }
            public override Rectangle Bounds { get { return i >= 0 && Out ? Rectangle.Empty : t.RectangleToScreen(i == Plus ? t.PlusPlace : i == All ? t.AllPlace : t.Place(i)); } }
            bool Out { get { return i < t.first || i >= t.first + t.shown; } }
            public override AccessibleStates State { get { return i < 0 ? AccessibleStates.None : AccessibleStates.Selectable | (i == t.active ? AccessibleStates.Selected : 0) | (Out ? AccessibleStates.Offscreen | AccessibleStates.Invisible : 0); } }
            public override AccessibleObject Navigate(AccessibleNavigation to)
            {
                int at = i >= 0 ? i : i == Plus ? t.titles.Length : t.titles.Length + 1;
                if (to == AccessibleNavigation.Next || to == AccessibleNavigation.Right) return row.GetChild(at + 1);
                if (to == AccessibleNavigation.Previous || to == AccessibleNavigation.Left) return row.GetChild(at - 1);
                return null;
            }
            public override string DefaultAction { get { return i >= 0 ? "Izberi" : "Pritisni"; } }
            public override void DoDefaultAction()
            {
                if (i == Plus) { if (t.New != null) t.New(); }
                else if (i == All) { if (t.ShowAll != null) t.ShowAll(new Point(Bounds.Left, Bounds.Bottom)); }
                else if (t.Choose != null) t.Choose(i);
            }
        }
    }
}
