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
        public bool Everything;                                // also the files that are otherwise hidden, until other words are typed
    }

    /// <summary>
    /// The row of tabs in the title bar, with the falcon and the menu under it on the left and the three buttons of the window on the right. It only draws and says what was clicked; the window decides.
    /// Tabs become narrower when there are more of them. When even that is not enough, an arrow at the end shows a menu with all of them.
    /// </summary>
    sealed class TabRow : Control
    {
        const int Nothing = -1, Plus = -2, All = -3, Falcon = -4;

        public event Action<int> Choose, Shut;
        public event Action New;
        public event Action<int, int> Moved;                   // from, to
        public event Action<int, Point> Menu;                  // the tab and the place on the screen
        public event Action<Point> ShowAll, Main;              // the menus: all tabs, the program

        string[] titles = { "" };
        int active, first, shown = 1;                          // first, shown: which tabs have a place now
        int[] edges = { 0, 0 };                                // where the shown ones begin, and the end of the last one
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
        public int Pressed { get; private set; }

        /// <summary>The window is in front.</summary>
        public bool Awake { set { if (awake == value) return; awake = value; Invalidate(); } }

        /// <summary>The window fills the screen.</summary>
        public bool Full { set { if (full == value) return; full = value; Invalidate(); } }

        public void Hover(int button) { if (hover == button) return; hover = button; if (button != Pressed) Pressed = 0; Invalidate(); }
        public void Press(int button) { Pressed = button; Invalidate(); }

        public Rectangle ButtonPlace(int button)
        {
            int w = Ui.Px(46);
            return new Rectangle(Width - w * (button == Hit.Close ? 1 : button == Hit.Maximize ? 2 : 3), 0, w, Height);
        }

        public int Zone(Point p)
        {
            if (!full && p.Y < Grip) return p.X < 3 * Grip ? Hit.TopLeft : p.X >= Width - 3 * Grip ? Hit.TopRight : Hit.Top;       // here the window is made higher
            foreach (int b in new[] { Hit.Minimize, Hit.Maximize, Hit.Close }) if (ButtonPlace(b).Contains(p)) return b;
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

        const string Program = "SOKOL";
        static int Grip { get { return Ui.Px(5); } }
        static int Top_ { get { return Ui.Px(9); } }           // above the tabs
        static int Small { get { return Ui.Px(36); } }         // the place for + and the arrow
        static int Least1 { get { return Ui.Px(116); } }       // an order number still has room, then without the picture
        static int Usual { get { return Ui.Px(136); } }
        bool Named { get { return Width >= Ui.Px(760); } }
        Rectangle FalconPlace { get { return new Rectangle(Ui.Px(6), Ui.Px(4), Ui.Px(8 + 36 + 6 + 14 + 8) + (Named ? Ui.Px(5) + Ui.Wide(Program, Face.Title, 20) + Ui.Px(8) : 0), Height - Ui.Px(8)); } }
        int Begin { get { return FalconPlace.Right + Ui.Px(8); } }

        /// <summary>How wide the row has to be: falcon, one tab, + and the arrow, something to hold, the three buttons.</summary>
        public static int Least() { return Ui.Px(6 + 72 + 8) + Least1 + 2 * Small + Ui.Px(44 + 3 * 46); }

        protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Arrange(); }

        /// <summary>A tab is as wide as its words need. If there is not enough room, the widest ones give some first.</summary>
        void Arrange()
        {
            int least = Least1, room = ButtonPlace(Hit.Minimize).Left - Ui.Px(44) - Begin - Small;         // something is left to hold when the window is moved
            shown = titles.Length;
            if (shown * least > room) shown = Math.Max(1, Math.Min(shown, (room - Small) / least));
            if (shown < titles.Length) room -= Small;
            first = Math.Max(0, Math.Min(first, titles.Length - shown));
            if (active < first) first = active;
            if (active >= first + shown) first = active - shown + 1;
            var w = new int[shown];
            int sum = 0;
            for (int i = 0; i < shown; i++) sum += w[i] = Math.Max(Usual, Math.Min(Ui.Px(230), Ui.Wide(Short(titles[first + i]), Face.Title, 15.5) + Ui.Px(HasX ? 74 : 52)));
            for (int most = Ui.Px(230); sum > room && most > least;)
            {
                most = Math.Max(least, most - Math.Max(1, Ui.Px(2)));
                sum = 0;
                for (int i = 0; i < shown; i++) sum += w[i] = Math.Min(w[i], most);
            }
            edges = new int[shown + 1];
            edges[0] = Begin;
            for (int i = 0; i < shown; i++) edges[i + 1] = edges[i] + w[i];
            Invalidate();
        }

        static string Short(string s) { return s.Length > 100 ? s.Substring(0, 100) : s; }

        bool Hidden { get { return shown < titles.Length; } }
        Rectangle Place(int i) { return i < first || i >= first + shown ? Rectangle.Empty : new Rectangle(edges[i - first], Top_, edges[i - first + 1] - edges[i - first], Height - Top_); }
        Rectangle PlusPlace { get { return new Rectangle(edges[shown], Top_, Small, Height - Top_); } }
        Rectangle AllPlace { get { return new Rectangle(PlusPlace.Right, Top_, Small, Height - Top_); } }
        Rectangle XPlace(int i) { var r = Place(i); int s = Ui.Px(24); return new Rectangle(r.Right - s - Ui.Px(9), r.Top + (r.Height - s) / 2 + Ui.Px(1), s, s); }
        bool HasX { get { return titles.Length > 1; } }        // the only tab cannot be closed
        Rectangle WordsPlace(int i) { var r = Place(i); return Rectangle.FromLTRB(r.Left + Ui.Px(r.Width < Usual ? 12 : 33), r.Top + Ui.Px(2), HasX ? XPlace(i).Left - Ui.Px(2) : r.Right - Ui.Px(12), r.Bottom); }

        int At(Point p, out bool x)
        {
            x = false;
            if (full && p.Y >= 0) p.Y = Math.Max(p.Y, Top_);   // at the very edge of the screen a tab can be hit, too
            if (p.X < Begin - Ui.Px(4) && p.X >= 0) return Falcon;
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
            var f = FalconPlace;
            if (under == Falcon) Light(g, f, Look.Hover);
            int size = Ui.Px(36), arrow = Ui.Px(14);
            Ui.Falcon(g, new Rectangle(f.Left + Ui.Px(6), (Height - size) / 2, size, size));
            if (Named) Ui.Write(g, Program, Face.Title, 20, Rectangle.FromLTRB(f.Left + Ui.Px(51), 0, f.Right - arrow - Ui.Px(8), Height), Look.Ink, Ui.Line);
            Ui.Picture(g, "down", new Rectangle(f.Right - arrow - Ui.Px(6), (Height - arrow) / 2, arrow, arrow), Look.Ink, 2.8);
            foreach (int b in new[] { Hit.Minimize, Hit.Maximize, Hit.Close }) Button(g, b);
            bool lines = SystemInformation.HighContrast;       // there all the areas have the same color, so lines keep them apart
            using (var line = new Pen(Look.Line))
            {
                if (lines) g.DrawLine(line, 0, Height - 1, Width, Height - 1);
                for (int i = first; i < first + shown; i++)
                {
                    var r = Place(i);
                    r.Width -= Ui.Px(4);                       // the blue between two tabs
                    bool on = i == active;
                    if (on)
                    {
                        Tab_(g, r, Look.Gold);
                        r = Rectangle.FromLTRB(r.Left, r.Top + Math.Max(3, Ui.Px(3)), r.Right, r.Bottom);
                    }
                    Tab_(g, lines && !on ? Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom - 1) : r, on ? Look.Plate : i == under && !dragging ? Look.Near : Look.Behind);
                    if (lines) g.DrawLines(line, new[] { new Point(r.Left, r.Bottom - 1), new Point(r.Left, r.Top), new Point(r.Right, r.Top), new Point(r.Right, r.Bottom - 1) });
                    var ink = on ? Look.InkOnPlate : Look.Ink;
                    int s = Ui.Px(16);
                    var w = WordsPlace(i);
                    if (Place(i).Width >= Usual) Ui.Picture(g, "search", new Rectangle(r.Left + Ui.Px(11), w.Top + (w.Height - s) / 2, s, s), on ? Look.Strong : Look.Ink, 2.4);
                    Ui.Write(g, Short(titles[i]), Face.Title, 15.5, w, ink, Ui.Line);
                    if (HasX)
                    {
                        if (i == under && underX) Light(g, XPlace(i), on ? Look.Chosen : Look.Hover);
                        Cross(g, XPlace(i), true, ink);
                    }
                }
            }
            if (under == Plus) Light(g, Rectangle.Inflate(PlusPlace, -Ui.Px(2), -Ui.Px(4)), Look.Hover);
            Cross(g, PlusPlace, false, Look.Ink);
            if (Hidden)
            {
                var r = AllPlace;
                if (under == All) Light(g, Rectangle.Inflate(r, -Ui.Px(2), -Ui.Px(4)), Look.Hover);
                Ui.Picture(g, "down", new Rectangle(r.Left + (r.Width - arrow) / 2, r.Top + (r.Height - arrow) / 2, arrow, arrow), Look.Ink, 2.8);
            }
        }

        /// <summary>Round at the top, straight at the bottom.</summary>
        static void Tab_(Graphics g, Rectangle r, Color c)
        {
            g.SetClip(r);
            Ui.Box(g, new Rectangle(r.Left, r.Top, r.Width, r.Height + Ui.Px(12)), 8, c, Color.Empty);
            g.ResetClip();
        }

        static void Light(Graphics g, Rectangle r, Color c) { Ui.Box(g, r, 6, c, SystemInformation.HighContrast ? Look.Line : Color.Empty); }

        /// <summary>× or +</summary>
        static void Cross(Graphics g, Rectangle r, bool x, Color c)
        {
            int s = Ui.Px(x ? 15 : 20);
            Ui.Picture(g, x ? "close" : "plus", new Rectangle(r.Left + (r.Width - s) / 2, r.Top + (r.Height - s) / 2, s, s), c, x ? 2.4 : 2.2);
        }

        /// <summary>One of the three buttons of the window, drawn like those of Windows.</summary>
        void Button(Graphics g, int button)
        {
            var r = ButtonPlace(button);
            bool on = hover == button, close = button == Hit.Close;
            if (on) using (var b = new SolidBrush(SystemInformation.HighContrast ? SystemColors.Highlight : close ? Color.FromArgb(196, 43, 28) : Pressed == button ? Look.Behind : Look.Hover)) g.FillRectangle(b, r);
            Color c = on ? (SystemInformation.HighContrast ? SystemColors.HighlightText : close ? Color.White : Look.Ink) : awake ? Look.Ink : Look.Asleep;
            int s = Ui.Px(5), x = r.Left + r.Width / 2 - s, y = r.Top + r.Height / 2 - s, w = 2 * s;
            using (var pen = new Pen(c, Math.Max(1, Ui.Px(1.1))))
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
                    int to = active;                           // past the middle of its neighbor it changes places with it
                    while (to + 1 < first + shown && e.X > Middle(to + 1)) to++;
                    while (to > first && e.X < Middle(to - 1)) to--;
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

        int Middle(int i) { var r = Place(i); return r.Left + r.Width / 2; }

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
            else if (i == Falcon) OpenMain();
            else if (i == All) { if (ShowAll != null) ShowAll(PointToScreen(new Point(AllPlace.Left, AllPlace.Bottom))); }
            else if (i >= 0 && x && pressedX && Shut != null) Shut(i);
        }

        /// <summary>The menu of the program, under its name.</summary>
        public void OpenMain() { if (Main != null) Main(PointToScreen(new Point(FalconPlace.Left, Height))); }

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
            string s = under == Plus ? "Nov zavihek (Ctrl+T)" : under == All ? "Vsi zavihki" : under == Falcon ? "Meni (F10)" : under < 0 || under >= titles.Length ? "" : underX ? "Zapri zavihek (Ctrl+W)"
                : Ui.Wide(Short(titles[under]), Face.Title, 15.5) > WordsPlace(under).Width ? titles[under] : "";
            if (s.Length > 300) s = s.Substring(0, 300) + "…";
            if (s != said) tip.SetToolTip(this, said = s);
        }

        // ---- for screen readers and tests -------------------------------------------------------------------------------

        protected override AccessibleObject CreateAccessibilityInstance() { return new Row(this); }

        sealed class Row : ControlAccessibleObject
        {
            readonly TabRow t;
            public Row(TabRow t) : base(t) { this.t = t; }
            public override int GetChildCount() { return t.titles.Length + (t.Hidden ? 3 : 2); }
            public override AccessibleObject GetChild(int i) { return i < 0 || i >= GetChildCount() ? null : new Part(t, this, i < t.titles.Length ? i : i == t.titles.Length ? Plus : i == t.titles.Length + 1 ? Falcon : All); }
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
            public override string Name { get { return i == Plus ? "Nov zavihek" : i == All ? "Vsi zavihki" : i == Falcon ? "Meni" : i < t.titles.Length ? t.titles[i] : ""; } }
            public override Rectangle Bounds { get { return i >= 0 && Out ? Rectangle.Empty : t.RectangleToScreen(i == Plus ? t.PlusPlace : i == All ? t.AllPlace : i == Falcon ? t.FalconPlace : t.Place(i)); } }
            bool Out { get { return i < t.first || i >= t.first + t.shown; } }
            public override AccessibleStates State { get { return i < 0 ? AccessibleStates.None : AccessibleStates.Selectable | (i == t.active ? AccessibleStates.Selected : 0) | (Out ? AccessibleStates.Offscreen | AccessibleStates.Invisible : 0); } }
            public override AccessibleObject Navigate(AccessibleNavigation to)
            {
                int at = i >= 0 ? i : i == Plus ? t.titles.Length : i == Falcon ? t.titles.Length + 1 : t.titles.Length + 2;
                if (to == AccessibleNavigation.Next || to == AccessibleNavigation.Right) return row.GetChild(at + 1);
                if (to == AccessibleNavigation.Previous || to == AccessibleNavigation.Left) return row.GetChild(at - 1);
                return null;
            }
            public override string DefaultAction { get { return i >= 0 ? "Izberi" : "Pritisni"; } }
            public override void DoDefaultAction()
            {
                if (i == Plus) { if (t.New != null) t.New(); }
                else if (i == Falcon) t.OpenMain();
                else if (i == All) { if (t.ShowAll != null) t.ShowAll(new Point(Bounds.Left, Bounds.Bottom)); }
                else if (t.Choose != null) t.Choose(i);
            }
        }
    }
}
