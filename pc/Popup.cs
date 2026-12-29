using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Sokol.Pc
{
    /// <summary>A menu in the style of the family: white, with small pictures, and the keys in grey on the right.</summary>
    sealed class Popup : ContextMenuStrip
    {
        /// <summary>What a line shows besides its words.</summary>
        sealed class Look_ { public string Picture; public bool Ticks; }

        public Popup() { Dress(this); }

        protected override void OnOpening(System.ComponentModel.CancelEventArgs e) { base.OnOpening(e); Measure(this); }          // afterwards: only then the words are right

        public ToolStripMenuItem Add(string text, string picture, Action run, string keys = "") { return Add(Items, text, picture, run, keys); }

        /// <summary>picture: null for a line that can be ticked</summary>
        public static ToolStripMenuItem Add(ToolStripItemCollection to, string text, string picture, Action run, string keys = "")
        {
            var i = new ToolStripMenuItem(text.Replace("&", "&&")) { ShortcutKeyDisplayString = keys, Tag = new Look_ { Picture = picture, Ticks = picture == null }, AccessibleName = text };
            if (run != null) i.Click += (s, e) => run();
            to.Add(i);
            return i;
        }

        public void Line() { Items.Add(new ToolStripSeparator()); }

        static void Dress(ToolStripDropDown m)
        {
            m.Renderer = new Painter();
            m.Font = Ui.Letters(Face.Strong, 15);
            m.Padding = new Padding(Ui.Px(5));
            m.BackColor = Look.Plate;
            var menu = m as ToolStripDropDownMenu;
            if (menu != null) { menu.ShowImageMargin = true; menu.ShowCheckMargin = false; }
            m.HandleCreated += (s, e) => Ui.RoundWindow(m.Handle);
            if (!(m is Popup)) m.Opening += (s, e) => Measure(m);
        }

        /// <summary>Every line gets its size here, because the picture and the keys are drawn by <see cref="Painter"/>.</summary>
        static void Measure(ToolStripDropDown m)
        {
            int wide = Ui.Px(150);
            foreach (ToolStripItem i in m.Items)
            {
                var x = i as ToolStripMenuItem;
                if (x == null) continue;
                wide = Math.Max(wide, Ui.Px(42) + Ui.Wide(x.Text.Replace("&&", "&"), Face.Strong, 15) + (string.IsNullOrEmpty(x.ShortcutKeyDisplayString) ? 0 : Ui.Px(22) + Ui.Wide(x.ShortcutKeyDisplayString, Face.Usual, 13.5)) + Ui.Px(x.HasDropDownItems ? 38 : 19));
            }
            m.MinimumSize = new Size(wide + 2, 0);             // Windows would make it a little narrower than its lines
            foreach (ToolStripItem i in m.Items)
            {
                i.AutoSize = false;
                i.Margin = i.Padding = Padding.Empty;
                i.Size = new Size(wide, Ui.Px(i is ToolStripSeparator ? 11 : 34));
                var x = i as ToolStripMenuItem;
                if (x != null && x.HasDropDownItems && !(x.DropDown.Renderer is Painter)) Dress(x.DropDown);
            }
        }

        /// <summary>For a menu that is made anew every time.</summary>
        public void Once(Point at)
        {
            Closed += (s, e) => { if (IsHandleCreated) BeginInvoke((Action)Dispose); };        // afterwards: the click still has to arrive
            Show(at);
        }

        sealed class Painter : ToolStripRenderer
        {
            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { e.Graphics.Clear(Look.Plate); }
            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { using (var p = new Pen(Look.Line)) e.Graphics.DrawRectangle(p, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1); }
            protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }
            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) { }
            protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e) { }
            protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) { }
            protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) { if (!(e.Item is ToolStripMenuItem)) base.OnRenderArrow(e); }        // those for a menu that is too long
            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e) { using (var p = new Pen(Look.Line)) e.Graphics.DrawLine(p, Ui.Px(4), e.Item.Height / 2, e.ToolStrip.ClientSize.Width - e.Item.Bounds.Left - Ui.Px(9), e.Item.Height / 2); }

            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                var i = (ToolStripMenuItem)e.Item;
                var g = e.Graphics;
                var r = Rectangle.FromLTRB(0, 0, Math.Min(i.Width, e.ToolStrip.ClientSize.Width - i.Bounds.Left) - Ui.Px(5), i.Height);
                var look = i.Tag as Look_ ?? new Look_();
                bool on = i.Selected && i.Enabled || i.HasDropDownItems && i.DropDown.Visible;
                if (on) Ui.Box(g, Rectangle.FromLTRB(Ui.Px(4), 0, r.Right, r.Bottom), 6, Look.Chosen, Color.Empty);
                Color ink = !i.Enabled ? Look.Weak : on ? Look.OnChosen : Look.InkOnPlate;
                int s = Ui.Px(20), y = (r.Height - s) / 2;
                if (look.Ticks) Tick.Draw(g, new Rectangle(Ui.Px(10), y, s, s), i.Checked, i.Enabled);
                else if (look.Picture != null) Ui.Picture(g, look.Picture, new Rectangle(Ui.Px(10), y, s, s), i.Enabled ? on ? Look.OnChosen : Look.Strong : Look.Weak);
                Ui.Write(g, i.Text.Replace("&&", "&"), Face.Strong, 15, Rectangle.FromLTRB(Ui.Px(41), 0, r.Right, r.Bottom), ink, Ui.Line);
                if (!string.IsNullOrEmpty(i.ShortcutKeyDisplayString)) Ui.Write(g, i.ShortcutKeyDisplayString, Face.Usual, 13.5, Rectangle.FromLTRB(0, 0, r.Right - Ui.Px(11), r.Bottom), i.Enabled ? on ? Look.OnChosen : Look.Soft : Look.Weak, Ui.ToTheRight);
                if (i.HasDropDownItems) Ui.Picture(g, "right", new Rectangle(r.Right - Ui.Px(24), (r.Height - Ui.Px(14)) / 2, Ui.Px(14), Ui.Px(14)), ink, 2.4);
            }
        }
    }

    /// <summary>A window over the main one, with a blue top as the main one has. Its parts lie one under the other; the buttons are at the bottom on the right.</summary>
    class Dialog : Form
    {
        readonly List<Control> parts = new List<Control>();
        readonly List<int> gaps = new List<int>();
        readonly List<Knob> buttons = new List<Knob>();
        readonly Knob cross = new Knob { Way = Way.Quiet, AccessibleName = "Zapri", TabStop = false, DialogResult = DialogResult.Cancel };
        readonly int wide;

        static int Top_ { get { return Ui.Px(44); } }

        public Dialog(string title, int wide = 520)
        {
            this.wide = Ui.Px(wide);
            Text = title;
            FormBorderStyle = FormBorderStyle.None;
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Look.Plate;
            ForeColor = Look.InkOnPlate;
            Font = Ui.Letters(Face.Usual, 15);
            DoubleBuffered = ResizeRedraw = true;
            CancelButton = cross;
            cross.ForeColor = Look.Ink;
            cross.BackColor = Look.Row;
        }

        protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ClassStyle |= 0x20000; return p; } }        // a shadow

        protected T Add<T>(T part, int gap = 12) where T : Control
        {
            part.BackColor = part is Words && ((Words)(Control)part).Quote ? Look.Soften : Look.Plate;
            parts.Add(part);
            gaps.Add(Ui.Px(gap));
            Controls.Add(part);
            return part;
        }

        protected Words Say(string text, Face face = Face.Usual, double letters = 15, int gap = 12) { return Add(new Words { Text = text, Face = face, Letters = letters, ForeColor = Look.InkOnPlate }, gap); }

        protected Knob Button(string text, DialogResult what, Way way = Way.Usual)
        {
            var b = new Knob { Text = text, DialogResult = what, Way = way, BackColor = Look.Plate };
            buttons.Add(b);
            return b;
        }

        /// <summary>Gives everything its place, also after something was shown or hidden. With big letters on a small screen the parts move closer together.</summary>
        protected void Stack()
        {
            int most = Screen.FromControl(Owner ?? (Control)this).WorkingArea.Height;
            foreach (double air in new[] { 1, 0.6, 0.25 }) if (Stack(air) <= most) break;
            Invalidate();
        }

        int Stack(double air)
        {
            int edge = Ui.Px(22), y = Top_ + Ui.Px(20 * air);
            for (int i = 0; i < parts.Count; i++)
            {
                var c = parts[i];
                if (c.Tag as string == "away") { c.Visible = false; continue; }
                if (i > 0) y += (int)(gaps[i] * air);
                var choice = c as Choice;
                int w = choice != null ? choice.Best.Width : wide - 2 * edge;
                c.SetBounds(edge, y, w, c is Words ? c.GetPreferredSize(new Size(w, 0)).Height : c is Tick ? Ui.Px(air < 0.5 ? 25 : 31) : c.Height);
                c.Visible = true;
                y += c.Height;
            }
            y += Ui.Px(20 * air);
            int x = wide - edge;
            for (int i = buttons.Count - 1; i >= 0; i--)
            {
                var b = buttons[i];
                x -= b.Best.Width;
                b.SetBounds(x, y, b.Best.Width, b.Best.Height);
                x -= Ui.Px(8);
            }
            y += Ui.Px(40 + 22 * air);
            cross.SetBounds(wide - Ui.Px(42), Ui.Px(5), Ui.Px(36), Ui.Px(34));
            ClientSize = new Size(wide, y);
            return y;
        }

        protected static void Hide(Control c, bool away) { c.Tag = away ? "away" : null; }

        public DialogResult Ask(Form over)
        {
            foreach (var b in buttons) Controls.Add(b);        // after the other parts, so the Tab key comes to them last
            Controls.Add(cross);
            Owner = over;
            Stack();
            var r = over.WindowState == FormWindowState.Minimized ? Screen.FromControl(over).WorkingArea : over.Bounds;
            var all = Screen.FromControl(over).WorkingArea;
            Location = new Point(Math.Max(all.Left, Math.Min(all.Right - Width, r.Left + (r.Width - Width) / 2)), Math.Max(all.Top, Math.Min(all.Bottom - Height, r.Top + (r.Height - Height) / 2)));
            return ShowDialog(over);
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Ui.RoundWindow(Handle); }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg != 0x84 || (int)m.Result != Hit.Client || Native.Show == -1) return;
            long l = m.LParam.ToInt64();
            if (PointToClient(new Point((short)(l & 0xFFFF), (short)((l >> 16) & 0xFFFF))).Y < Top_) m.Result = (IntPtr)Hit.Caption;       // here the window is moved
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Look.Plate);
            using (var b = new SolidBrush(Look.Row)) g.FillRectangle(b, 0, 0, Width, Top_);
            int s = Ui.Px(32);
            Ui.Falcon(g, new Rectangle(Ui.Px(8), (Top_ - s) / 2, s, s));
            Ui.Write(g, Text, Face.Title, 16, Rectangle.FromLTRB(Ui.Px(49), 0, cross.Left, Top_), Look.Ink, Ui.Line);
            using (var p = new Pen(Look.Behind)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        }
    }

    /// <summary>A sentence with one button, or a question.</summary>
    sealed class Question : Dialog
    {
        Question(string title, string quote, string more, bool question) : base("SOKOL")
        {
            Say(title, Face.Title, 21);
            if (quote.Length > 0) Add(new Words { Text = quote, Face = Face.Medium, Quote = true, ForeColor = Look.InkOnPlate });
            if (more.Length > 0) Say(more);
            if (question)
            {
                Button("Da", DialogResult.Yes, Way.Main);
                var no = Button("Ne", DialogResult.No);
                Shown += (s, e) => no.Focus();                 // Enter alone never does what was asked about
            }
            else AcceptButton = Button("V redu", DialogResult.OK, Way.Main);
        }

        public static void Tell(Form over, string title, string quote, string more) { using (var d = new Question(title, quote, more, false)) d.Ask(over); }
        public static bool Yes(Form over, string title, string quote, string more) { using (var d = new Question(title, quote, more, true)) return d.Ask(over) == DialogResult.Yes; }
    }

    /// <summary>Which files a person does not want to see, as endings without the dot.</summary>
    static class Hiding
    {
        public sealed class Group { public string Code, Title; public string[] Endings; }

        public static readonly Group[] Groups =
        {
            new Group { Code = "kopije", Title = "Varnostne kopije", Endings = new[] { "bak", "sv$" } },
            new Group { Code = "zacasne", Title = "Začasne datoteke", Endings = new[] { "tmp", "ac$", "dwl", "dwl2" } },
            new Group { Code = "dnevniki", Title = "Dnevniki", Endings = new[] { "log" } },
        };
        // Nobody should hide these with one click by mistake.
        static readonly string[] Drawings = { "dwg", "dxf", "step", "stp", "pdf" };

        /// <summary>From the file with the settings: "kopije zacasne .lck". Nothing written there yet: backup copies and temporary files.</summary>
        public static List<string> Read(string text) { return new List<string>((text.Length == 0 ? "kopije zacasne" : text).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)); }

        public static string Write(List<string> l) { return l.Count == 0 ? "nic" : string.Join(" ", l); }

        public static List<string> Endings(List<string> l)
        {
            var all = new List<string>();
            foreach (string x in l)
            {
                var g = Array.Find(Groups, y => y.Code == x);
                foreach (string e in g != null ? g.Endings : x.StartsWith(".") && x.Length > 1 ? new[] { x.Substring(1) } : new string[0]) if (!all.Contains(e)) all.Add(e);
            }
            return all.Count > 100 ? all.GetRange(0, 100) : all;
        }

        /// <summary>The ending of a file, if it can be hidden with a click in the menu; otherwise null.</summary>
        public static string Of(Found f)
        {
            string e = f.IsFolder ? "" : System.IO.Path.GetExtension(f.Name).TrimStart('.').ToLowerInvariant();
            return e.Length == 0 || e.Length > 20 || e.IndexOf(' ') >= 0 || Array.IndexOf(Drawings, e) >= 0 ? null : e;
        }

        /// <summary>What was typed, for example "*.lck, old" → ".lck", ".old". bad: the part that cannot be an ending.</summary>
        public static List<string> Parse(string typed, out string bad)
        {
            var l = new List<string>();
            bad = null;
            foreach (string part in typed.Split(new[] { ' ', ',', ';', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string e = part.TrimStart('*').TrimStart('.').ToLowerInvariant();
                if (e.Length == 0 || e.Length > 20 || e.IndexOfAny("\\/:*?\"<>|.=".ToCharArray()) >= 0) { bad = part; return l; }
                if (!l.Contains("." + e)) l.Add("." + e);
            }
            return l;
        }
    }

    /// <summary>The settings: where the server is, and which files are not shown.</summary>
    sealed class SettingsDialog : Dialog
    {
        readonly Choice page = new Choice("Nastavitve", "Strežnik", "Skrite datoteke");
        readonly Field server = new Field(false, "Ime ali naslov strežnika"), others = new Field(false, "Druge končnice");
        readonly List<Control>[] pages = { new List<Control>(), new List<Control>() };
        readonly Words wrongServer, wrongEnding;
        readonly List<Tick> ticks = new List<Tick>();

        public string Address { get; private set; }
        public List<string> Hidden { get; private set; }

        public SettingsDialog(string address, List<string> hidden) : base("SOKOL – nastavitve")
        {
            Add(page);
            pages[0].Add(Say("Ime ali naslov strežnika, na katerem teče SOKOL:", Face.Strong, 15, 16));
            server.Box.Text = address;
            pages[0].Add(Add(server, 6));
            var about = Say("Na primer STREZNIK ali 192.168.1.10. Na strežniku ga pokaže »sokol status«.", Face.Usual, 14, 9);
            about.ForeColor = Look.Soft;
            pages[0].Add(about);
            wrongServer = Wrong("To ne more biti naslov. Vpiši samo ime strežnika, na primer STREZNIK, ali številke, na primer 192.168.1.10.");
            pages[1].Add(Say("Teh datotek ne pokaži", Face.Title, 20, 16));
            foreach (var g in Hiding.Groups)
            {
                var t = new Tick { Text = g.Title + " (" + string.Join(", ", Array.ConvertAll(g.Endings, e => "." + e)) + ")", Checked = hidden.Contains(g.Code), Height = Ui.Px(31) };
                ticks.Add(t);
                pages[1].Add(Add(t, ticks.Count == 1 ? 8 : 0));
            }
            pages[1].Add(Say("Druge končnice:", Face.Strong, 15, 10));
            others.Box.Text = string.Join(" ", hidden.FindAll(x => x.StartsWith(".")));
            others.Box.MaxLength = 1000;
            pages[1].Add(Add(others, 6));
            wrongEnding = Wrong("");
            var only = Say("Velja samo za iskanje na tem računalniku. Datoteke ostanejo na strežniku, SOKOL ničesar ne izbriše.", Face.Usual, 14, 9);
            only.ForeColor = Look.Soft;
            pages[1].Add(only);
            var ok = Button("V redu", DialogResult.None, Way.Main);
            ok.Click += (s, e) => Done();
            AcceptButton = ok;
            Button("Prekliči", DialogResult.Cancel);
            page.Changed += () => Turn(page.Index);
            Turn(0);
            Shown += (s, e) => { server.Box.Focus(); server.Box.SelectAll(); };
        }

        Words Wrong(string text)
        {
            var w = Add(new Words { Text = text, Face = Face.Medium, Quote = true }, 10);
            w.BackColor = Look.WrongSoft;
            w.ForeColor = Look.WrongInk;
            Hide(w, true);
            return w;
        }

        void Turn(int n)
        {
            for (int i = 0; i < 2; i++) foreach (var c in pages[i]) Hide(c, i != n);
            Hide(wrongServer, true);
            Hide(wrongEnding, true);
            server.Bad = others.Bad = false;
            Stack();
        }

        void Done()
        {
            string bad;
            var typed = Hiding.Parse(others.Box.Text, out bad);
            string address = Server.Clean(server.Box.Text);
            if (address == null || bad != null)
            {
                page.Index = address == null ? 0 : 1;
                Hide(wrongServer, address != null);
                Hide(wrongEnding, address == null);
                if (address == null) server.Bad = true;
                else { others.Bad = true; wrongEnding.Text = "»" + bad + "« ni končnica. Vpiši samo končnice, na primer .lck .old"; }
                Stack();
                (address == null ? server : others).Box.Focus();
                return;
            }
            Address = address;
            Hidden = new List<string>();
            for (int i = 0; i < ticks.Count; i++) if (ticks[i].Checked) Hidden.Add(Hiding.Groups[i].Code);
            var known = Hiding.Endings(Hidden);
            Hidden.AddRange(typed.FindAll(x => !known.Contains(x.Substring(1))));
            DialogResult = DialogResult.OK;
        }
    }

    sealed class AboutDialog : Dialog
    {
        public AboutDialog(string server) : base("O programu", 420)
        {
            Say("SOKOL", Face.Title, 26);
            Say("Hitro iskanje datotek na strežniku.", Face.Usual, 15, 2);
            Say("Okno: različica " + Application.ProductVersion + "\n" + server, Face.Medium, 15, 14);
            Say("Prost program z licenco GNU AGPL 3.0.\nCopyright (C) 2026 the SOKOL authors. Brez jamstva.", Face.Usual, 14, 12);
            Button("Izvorna koda", DialogResult.None).Click += delegate
            {
                try { using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://github.com/M0ti0n/SOKOL") { UseShellExecute = true })) { } }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception || e is System.IO.FileNotFoundException) { }
            };
            AcceptButton = Button("V redu", DialogResult.OK, Way.Main);
        }
    }
}
