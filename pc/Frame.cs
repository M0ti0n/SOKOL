using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Sokol.Pc
{
    /// <summary>The colors of the window: sky blue, because every app of the family has its own color. Somebody who has chosen strong contrast in Windows gets his own colors.</summary>
    static class Look
    {
        static Color Or(int color, Color system) { return SystemInformation.HighContrast ? system : Color.FromArgb(255, Color.FromArgb(color)); }
        public static Color Row { get { return Or(0x8CC3EC, SystemColors.Control); } }            // the title bar
        public static Color Behind { get { return Or(0x5C9ED1, SystemColors.Control); } }         // a tab that is not in front
        public static Color Hover { get { return Or(0xB0D8F5, SystemColors.Control); } }          // a button of the window under the mouse
        public static Color Near { get { return Or(0x79B4E0, SystemColors.Control); } }           // a tab that is not in front, under the mouse
        public static Color Ink { get { return Or(0x16242B, SystemColors.ControlText); } }        // the words on these blues
        public static Color Asleep { get { return Or(0x46606E, SystemColors.GrayText); } }        // the buttons of a window that is not in front
        public static Color Gold { get { return Or(0xF2B705, SystemColors.Highlight); } }         // marks the tab in front
        public static Color Floor { get { return Or(0xE3EAE9, SystemColors.Control); } }          // around the list
        public static Color Plate { get { return Or(0xFFFFFF, SystemColors.Window); } }           // the tab in front, the search, the list, menus and small windows
        public static Color InkOnPlate { get { return Or(0x16242B, SystemColors.WindowText); } }
        public static Color Soft { get { return Or(0x4F6168, SystemColors.WindowText); } }        // small explanations
        public static Color Weak { get { return Or(0x7D8C92, SystemColors.GrayText); } }          // cannot be used now
        public static Color Line { get { return Or(0xD0DBDB, SystemColors.WindowText); } }
        public static Color Thin { get { return Or(0xE9EFEF, SystemColors.Window); } }            // between two rows
        public static Color Edge { get { return Or(0x93A4A6, SystemColors.WindowText); } }        // of an empty box to tick
        public static Color Soften { get { return Or(0xF1F5F5, SystemColors.Window); } }          // titles of columns, names of files in a question, a button under the mouse
        public static Color Chosen { get { return Or(0xDDEFFB, SystemColors.Highlight); } }
        public static Color OnChosen { get { return Or(0x1B5E93, SystemColors.HighlightText); } }
        public static Color InkOnChosen { get { return Or(0x16242B, SystemColors.HighlightText); } }
        public static Color Strong { get { return Or(0x1B5E93, SystemColors.WindowText); } }      // the most important button, small pictures
        public static Color StrongDark { get { return Or(0x164C77, SystemColors.Highlight); } }
        public static Color OnStrong { get { return Or(0xFFFFFF, SystemColors.Window); } }
        public static Color StrongOnSoft { get { return Or(0x1B5E93, SystemColors.WindowText); } }
        public static Color Mark { get { return Or(0x1F6AA5, SystemColors.HighlightText); } }     // at the left of a chosen row
        public static Color GoldDark { get { return Or(0x8A6500, SystemColors.WindowText); } }
        public static Color Good { get { return Or(0x3F8F29, SystemColors.WindowText); } }
        public static Color Wrong { get { return Or(0xB02A1A, SystemColors.WindowText); } }
        public static Color WrongSoft { get { return Or(0xFCE5E1, SystemColors.Window); } }
        public static Color WrongInk { get { return Or(0x8F2013, SystemColors.WindowText); } }
        public static Color Under { get { return Or(0xFFFFFF, SystemColors.Control); } }          // a small button in the title bar under the mouse
    }

    /// <summary>What the mouse can hit in the top row, with the numbers that Windows uses.</summary>
    static class Hit
    {
        public const int Through = -1, Client = 1, Caption = 2, Minimize = 8, Maximize = 9, Top = 12, TopLeft = 13, TopRight = 14, Close = 20;
    }

    /// <summary>
    /// A window whose tabs lie in the title bar, so that they need no row of their own.
    /// It stays an ordinary window for Windows: moving, double click, snapping to the edges, the menu, the shadow and the animations are those of Windows.
    /// Only the place of the title is given to the tabs, and <see cref="TabRow"/> says which part of it is what.
    /// </summary>
    class Frame : Form
    {
        [StructLayout(LayoutKind.Sequential)] struct Track { public int Size, Flags; public IntPtr Window; public int Time; }
        [StructLayout(LayoutKind.Sequential)] struct BarData { public int Size; public IntPtr Window; public int Message, Edge, L, T, R, B; public IntPtr Param; }

        [DllImport("user32")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, int flags);
        [DllImport("user32")] static extern bool IsZoomed(IntPtr window);
        [DllImport("user32")] static extern bool IsIconic(IntPtr window);
        [DllImport("user32")] static extern int GetSystemMetrics(int what);
        [DllImport("user32")] static extern bool TrackMouseEvent(ref Track t);
        [DllImport("user32")] static extern IntPtr GetSystemMenu(IntPtr window, bool reset);
        [DllImport("user32")] static extern int EnableMenuItem(IntPtr menu, int item, int how);
        [DllImport("user32")] static extern bool SetMenuDefaultItem(IntPtr menu, int item, int byPlace);
        [DllImport("user32")] static extern int TrackPopupMenuEx(IntPtr menu, int flags, int x, int y, IntPtr window, IntPtr nothing);
        [DllImport("user32")] static extern bool PostMessageW(IntPtr window, int message, IntPtr w, IntPtr l);
        [DllImport("shell32")] static extern IntPtr SHAppBarMessage(int message, ref BarData data);

        const int DoRestore = 0xF120, DoMove = 0xF010, DoSize = 0xF000, DoMinimize = 0xF020, DoMaximize = 0xF030, DoClose = 0xF060;

        protected readonly TabRow row = new TabRow { Dock = DockStyle.Top };

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (Native.Show != -1) SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, 0x37);        // Windows asks again how much room the title needs
        }

        /// <summary>
        /// When a minimized or maximized window comes back, Windows gives it the right size. Then .NET sets the size once more, with room for a title.
        /// This window has none and would grow every time, so that second step is left out.
        /// </summary>
        bool placed;
        protected override void SetBoundsCore(int x, int y, int width, int height, BoundsSpecified which) { if (!placed) base.SetBoundsCore(x, y, width, height, which); }

        static Point At(IntPtr l) { long x = l.ToInt64(); return new Point((short)(x & 0xFFFF), (short)((x >> 16) & 0xFFFF)); }

        protected override void WndProc(ref Message m)
        {
            if (Native.Show == -1) { base.WndProc(ref m); return; }
            int hit = m.WParam.ToInt64() > 0 && m.WParam.ToInt64() < 100 ? (int)m.WParam : 0;
            bool button = hit == Hit.Minimize || hit == Hit.Maximize || hit == Hit.Close;
            switch (m.Msg)
            {
                case 0x83:                                     // how much of the window is title and border
                    int top = Marshal.ReadInt32(m.LParam, 4);
                    base.WndProc(ref m);                       // left, right and below as always
                    if (IsIconic(Handle)) return;
                    if (IsZoomed(Handle))
                    {
                        top += GetSystemMetrics(33) + GetSystemMetrics(92);        // a maximized window reaches over the edge of the screen by its border
                        var d = new BarData { Size = Marshal.SizeOf(typeof(BarData)) };
                        if (((long)SHAppBarMessage(4, ref d) & 1) != 0) Marshal.WriteInt32(m.LParam, 12, Marshal.ReadInt32(m.LParam, 12) - 2);   // a taskbar that hides needs an edge to come back
                    }
                    Marshal.WriteInt32(m.LParam, 4, top);
                    return;
                case 0x47:                                     // Windows has placed the window
                    placed = true;
                    try { base.WndProc(ref m); }
                    finally { placed = false; }
                    return;
                case 0x84:                                     // what is under the mouse
                    base.WndProc(ref m);
                    if ((int)m.Result != Hit.Client) return;
                    var p = row.PointToClient(At(m.LParam));
                    if (row.ClientRectangle.Contains(p)) m.Result = (IntPtr)row.Zone(p);
                    return;
                case 0x86:                                     // in front or not; -1: without painting the old title
                    row.Awake = m.WParam != IntPtr.Zero;
                    m.LParam = (IntPtr)(-1);
                    break;
                case 0xA0:                                     // the mouse moves over the title
                    row.Hover(button ? hit : 0);
                    var t = new Track { Size = Marshal.SizeOf(typeof(Track)), Flags = 0x12, Window = Handle };
                    TrackMouseEvent(ref t);
                    break;
                case 0x2A2: row.Hover(0); break;               // and leaves it
                case 0xA1:                                     // pressed; Windows would paint its own old buttons here
                case 0xA3:
                    if (!button) break;
                    row.Press(hit);
                    return;
                case 0xA2:                                     // let go
                    if (!button) break;
                    bool same = row.Pressed == hit;
                    row.Press(0);
                    if (same) Command(hit == Hit.Close ? DoClose : hit == Hit.Minimize ? DoMinimize : IsZoomed(Handle) ? DoRestore : DoMaximize);
                    return;
                case 0xA5:                                     // right button
                    if (hit == Hit.Caption) { ShowMenu(At(m.LParam)); return; }
                    break;
                case 0x33F:                                    // a screen reader asks where the buttons are
                    base.WndProc(ref m);
                    Put(m.LParam, 4, row.RectangleToScreen(row.ClientRectangle));
                    Put(m.LParam, 44 + 2 * 16, row.RectangleToScreen(row.ButtonPlace(Hit.Minimize)));
                    Put(m.LParam, 44 + 3 * 16, row.RectangleToScreen(row.ButtonPlace(Hit.Maximize)));
                    Put(m.LParam, 44 + 5 * 16, row.RectangleToScreen(row.ButtonPlace(Hit.Close)));
                    return;
            }
            base.WndProc(ref m);
        }

        static void Put(IntPtr at, int offset, Rectangle r)
        {
            Marshal.WriteInt32(at, offset, r.Left);
            Marshal.WriteInt32(at, offset + 4, r.Top);
            Marshal.WriteInt32(at, offset + 8, r.Right);
            Marshal.WriteInt32(at, offset + 12, r.Bottom);
        }

        void Command(int what) { PostMessageW(Handle, 0x112, (IntPtr)what, IntPtr.Zero); }

        /// <summary>The menu that every window has: move, size, close.</summary>
        void ShowMenu(Point at)
        {
            var menu = GetSystemMenu(Handle, false);
            bool full = IsZoomed(Handle);
            Action<int, bool> can = (item, yes) => EnableMenuItem(menu, item, yes ? 0 : 1);
            can(DoRestore, full);
            can(DoMove, !full);
            can(DoSize, !full);
            can(DoMinimize, true);
            can(DoMaximize, !full);
            SetMenuDefaultItem(menu, DoClose, 0);
            int chosen = TrackPopupMenuEx(menu, 0x102, at.X, at.Y, Handle, IntPtr.Zero);
            if (chosen != 0) Command(chosen);
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            row.Full = WindowState == FormWindowState.Maximized;
        }
    }
}
