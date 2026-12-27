using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Sokol.Pc
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            bool first;
            using (var one = new Mutex(true, "Local\\Sokol.Iskanje", out first))
            {
                if (!first) { Native.ShowOther(); return; }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new Window());
                GC.KeepAlive(one);
            }
        }
    }

    static class Native
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct FileInfo { public IntPtr Icon; public int Index; public uint Attributes; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string Type; }

        [DllImport("shell32", CharSet = CharSet.Unicode)] static extern IntPtr SHGetFileInfoW(string path, uint attributes, ref FileInfo info, int size, uint flags);
        [DllImport("user32")] static extern bool DestroyIcon(IntPtr icon);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern int RegisterWindowMessageW(string name);
        [DllImport("user32")] static extern bool PostMessageW(IntPtr window, int message, IntPtr w, IntPtr l);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageW(IntPtr window, int message, IntPtr w, string l);

        public static readonly int Show = Environment.OSVersion.Platform == PlatformID.Win32NT ? RegisterWindowMessageW("Sokol.Iskanje.Show") : -1;
        public static void ShowOther() { if (Show != -1) PostMessageW((IntPtr)0xffff, Show, IntPtr.Zero, IntPtr.Zero); }

        /// <summary>The grey words in an empty box.</summary>
        public static void Hint(TextBox box, string text) { if (Show != -1) SendMessageW(box.Handle, 0x1501, (IntPtr)1, text); }

        /// <summary>The icon that Windows has for this kind of file. The file itself is not touched.</summary>
        public static Bitmap Icon(string extension, bool folder)
        {
            if (Show == -1) return null;
            var i = new FileInfo();
            if (SHGetFileInfoW(folder ? "x" : "x" + extension, folder ? 0x10u : 0x80u, ref i, Marshal.SizeOf(typeof(FileInfo)), 0x111) == IntPtr.Zero || i.Icon == IntPtr.Zero) return null;
            using (var icon = System.Drawing.Icon.FromHandle(i.Icon)) { var b = icon.ToBitmap(); DestroyIcon(i.Icon); return b; }
        }
    }

    /// <summary>A list that does not flicker while somebody types.</summary>
    sealed class CalmList : ListView { public CalmList() { DoubleBuffered = true; } }

    sealed class Window : Form
    {
        static readonly CultureInfo Slovenian = MakeCulture();
        static readonly string[] KindNames = { "Vse", "Mape", "DWG, DXF", "STEP", "PDF", "Slike", "Dokumenti" }, KindCodes = { "", "folder", "cad", "step", "pdf", "picture", "office" };
        static readonly string[] Columns = { "Ime", "Mapa", "Velikost", "Spremenjeno" }, Sorts = { "name", "path", "size", "time" };
        // Windows runs these instead of showing them, so the window asks first.
        static readonly HashSet<string> Programs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".exe", ".com", ".bat", ".cmd", ".ps1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".msi", ".msp", ".scr", ".hta", ".lnk", ".url", ".reg", ".pif", ".cpl", ".jar", ".msc", ".chm", ".application", ".appref-ms", ".scf", ".inf" };

        readonly Memory memory = new Memory();
        readonly TextBox box = new TextBox { AccessibleName = "Išči" };
        readonly ComboBox kind = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Vrsta datoteke" };
        readonly Button settings = new Button { Text = "Nastavitve…", AutoSize = true };
        readonly CalmList list = new CalmList { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, VirtualMode = true, HideSelection = false, BorderStyle = BorderStyle.None, MultiSelect = false, AccessibleName = "Najdeno" };
        readonly Label note = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Visible = false };
        readonly StatusStrip bottom = new StatusStrip();
        readonly ToolStripStatusLabel left = new ToolStripStatusLabel { Spring = true, TextAlign = ContentAlignment.MiddleLeft }, right = new ToolStripStatusLabel();
        readonly ImageList icons = new ImageList { ColorDepth = ColorDepth.Depth32Bit };
        readonly System.Windows.Forms.Timer typing = new System.Windows.Forms.Timer { Interval = 60 }, watch = new System.Windows.Forms.Timer { Interval = 2000 };

        Server server;
        CancellationTokenSource running;
        readonly HashSet<string> refused = new HashSet<string>();
        Answer answer = new Answer();
        int sort = -1;                                         // -1: the best first
        bool down, away;
        bool old, chooseWhenDone;                              // old: the list on the screen is not yet for the words in the box

        static CultureInfo MakeCulture() { var c = (CultureInfo)CultureInfo.GetCultureInfo("sl-SI").Clone(); c.NumberFormat.NumberGroupSeparator = "."; return c; }

        public Window()
        {
            Text = "SOKOL";
            Font = SystemFonts.MessageBoxFont;
            AutoScaleMode = AutoScaleMode.Dpi;
            float scale;
            using (var g = CreateGraphics()) scale = g.DpiX / 96f;
            Func<int, int> px = n => (int)(n * scale);
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(px(1040), px(640));
            MinimumSize = new Size(px(560), px(320));
            using (var s = typeof(Window).Assembly.GetManifestResourceStream("sokol.ico")) if (s != null) Icon = new Icon(s);

            box.Font = new Font(Font.FontFamily, 14);
            box.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            box.Margin = new Padding(0, 0, px(8), 0);
            kind.Items.AddRange(KindNames);
            kind.SelectedIndex = 0;
            kind.Font = new Font(Font.FontFamily, 11);
            kind.Width = px(130);
            kind.Anchor = AnchorStyles.None;
            kind.Margin = new Padding(0, 0, px(8), 0);
            settings.Anchor = AnchorStyles.None;
            settings.Margin = Padding.Empty;
            var top = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 3, RowCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(px(10)) };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.Controls.Add(box, 0, 0);
            top.Controls.Add(kind, 1, 0);
            top.Controls.Add(settings, 2, 0);

            icons.ImageSize = new Size(px(16), px(16));
            list.SmallImageList = icons;
            int[] wide = { 340, 420, 90, 140 };
            for (int i = 0; i < Columns.Length; i++) list.Columns.Add(Columns[i], px(wide[i]), i == 2 ? HorizontalAlignment.Right : HorizontalAlignment.Left);
            note.BackColor = list.BackColor;
            note.ForeColor = SystemColors.GrayText;
            note.Font = new Font(Font.FontFamily, 11);
            bottom.Items.AddRange(new ToolStripItem[] { left, right });
            bottom.ShowItemToolTips = false;
            var middle = new Panel { Dock = DockStyle.Fill };
            middle.Controls.Add(note);
            middle.Controls.Add(list);
            Controls.Add(middle);
            Controls.Add(top);
            Controls.Add(bottom);

            var menu = new ContextMenuStrip();
            menu.Items.Add("Odpri", null, (s, e) => Open());
            menu.Items[0].Font = new Font(menu.Font, FontStyle.Bold);
            menu.Items.Add("Odpri mapo", null, (s, e) => OpenFolder());
            menu.Items.Add("Kopiraj pot", null, (s, e) => CopyPath());
            ((ToolStripMenuItem)menu.Items[0]).ShortcutKeyDisplayString = "Enter";
            ((ToolStripMenuItem)menu.Items[1]).ShortcutKeyDisplayString = "Ctrl+Enter";
            ((ToolStripMenuItem)menu.Items[2]).ShortcutKeyDisplayString = "Ctrl+C";
            menu.Opening += (s, e) => e.Cancel = Chosen() == null;
            list.ContextMenuStrip = menu;

            list.RetrieveVirtualItem += (s, e) => e.Item = Row(e.ItemIndex);
            list.DoubleClick += (s, e) => Open();
            list.ColumnClick += (s, e) => SortBy(e.Column);
            list.KeyDown += ListKey;
            box.KeyDown += BoxKey;
            box.TextChanged += (s, e) => { old = true; chooseWhenDone = false; typing.Stop(); typing.Start(); };
            kind.SelectedIndexChanged += (s, e) => Search(true);
            settings.Click += (s, e) => AskServer();
            typing.Tick += (s, e) => { typing.Stop(); Search(true); };
            watch.Tick += async (s, e) => await Watch();
            Shown += (s, e) =>
            {
                Native.Hint(box, "Ime datoteke, številka risbe ali naročila");
                if (memory["streznik"].Length == 0) AskServer(); else Connect(memory["streznik"]);
                box.Focus();
            };
            FormClosed += (s, e) => { watch.Stop(); if (running != null) running.Cancel(); };
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.Show && Native.Show != -1)
            {
                if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
                Activate();
                box.Focus();
                box.SelectAll();
            }
            base.WndProc(ref m);
        }

        // ---- searching ------------------------------------------------------------------------------------------------

        void Connect(string address)
        {
            if (server != null) server.Dispose();
            server = new Server(address);
            Text = "SOKOL – " + address;
            Search(true);
            watch.Start();
        }

        async void Search(bool fromTop)
        {
            if (server == null) return;
            fromTop |= old;                                    // a refresh must not take the place of a new search
            if (running != null) running.Cancel();
            var mine = running = new CancellationTokenSource();
            var clock = Stopwatch.StartNew();
            try
            {
                var a = await server.Search(box.Text, KindCodes[kind.SelectedIndex], sort < 0 ? "" : Sorts[sort], down, mine.Token);
                if (mine.IsCancellationRequested) return;
                Show(a, fromTop, clock.ElapsedMilliseconds);
            }
            catch (Exception e) when (e is HttpRequestException || e is OperationCanceledException || e is ObjectDisposedException) { if (!mine.IsCancellationRequested) Away(); }
            catch (Exception e) when (e is FormatException || e is ArgumentException || e is InvalidCastException || e is KeyNotFoundException || e is InvalidOperationException)
            {
                if (!mine.IsCancellationRequested) Away("Na tem naslovu odgovarja nekaj, kar ni SOKOL. Preveri naslov v nastavitvah.");
            }
        }

        async Task Watch()
        {
            if (server == null || !Visible || WindowState == FormWindowState.Minimized) return;
            watch.Stop();
            try
            {
                if (away) Search(false);
                else if (await server.Change(CancellationToken.None) != answer.Change) Search(false);
            }
            catch (Exception) { Away(); }                      // whatever it is, the next try says more
            finally { if (!IsDisposed) watch.Start(); }
        }

        void Show(Answer a, bool fromTop, long ms)
        {
            away = false;
            if (fromTop) old = typing.Enabled;
            string chosen = Chosen() == null ? null : Chosen().Folder + "\\" + Chosen().Name;
            answer = a;
            CheckShares(a);
            list.BeginUpdate();
            list.SelectedIndices.Clear();
            list.VirtualListSize = a.Items.Count;
            if (fromTop && a.Items.Count > 0) list.EnsureVisible(0);
            if (!fromTop && chosen != null)
            {
                int i = a.Items.FindIndex(x => x.Folder + "\\" + x.Name == chosen);
                if (i >= 0) list.SelectedIndices.Add(i);
            }
            list.EndUpdate();
            list.Invalidate();
            note.Visible = a.Items.Count == 0;
            note.Text = a.Files == 0 ? (a.Listing ? "SOKOL še dela seznam. Počakaj malo." : "Seznam na strežniku je prazen.") : "Nič ni najdeno. Poskusi z manj besedami.";
            left.Text = box.Text.Trim().Length == 0 ? "Zadnje spremenjeno" : "Najdenih: " + N(a.Count) + (a.Count > a.Items.Count ? ", prikazanih prvih " + N(a.Items.Count) : "") + "  (" + ms + " ms)";
            if (!old && chooseWhenDone) { chooseWhenDone = false; if (a.Items.Count > 0) ToList(); }
            right.Text = (a.Listing ? "Seznam še nastaja: " : "Na seznamu: ") + N(a.Files) + " datotek";
        }

        void Away(string why = null)
        {
            chooseWhenDone = false;
            away = true;
            answer = new Answer();
            list.VirtualListSize = 0;
            note.Visible = true;
            note.Text = why ?? "SOKOL na naslovu " + memory["streznik"] + " ne odgovarja.\nPoskušam naprej. Preveri omrežje ali naslov v nastavitvah.";
            left.Text = "Ni povezave";
            right.Text = "";
        }

        static string N(long n) { return n.ToString("#,0", Slovenian); }

        ListViewItem Row(int i)
        {
            if (i >= answer.Items.Count) return new ListViewItem(new[] { "", "", "", "" });
            var f = answer.Items[i];
            return new ListViewItem(new[] { f.Name, f.Folder, f.IsFolder ? "" : N((f.Size + 1023) / 1024) + " kB", f.IsFolder ? "" : f.Time.ToString("d. M. yyyy  H:mm", CultureInfo.InvariantCulture) }) { ImageIndex = IconFor(f) };
        }

        /// <summary>By number: a list that asks for its rows (VirtualMode) does not know the pictures by name.</summary>
        int IconFor(Found f)
        {
            string x = f.IsFolder ? "\\" : "." + Path.GetExtension(f.Name).TrimStart('.').ToLowerInvariant();
            if (!icons.Images.ContainsKey(x)) { var b = Native.Icon(x == "." ? "" : x, f.IsFolder) ?? new Bitmap(16, 16); icons.Images.Add(x, b); }
            return icons.Images.IndexOfKey(x);
        }

        void SortBy(int column)
        {
            // first click up, second down, third back to the best first; size and time begin with the biggest and the newest
            bool begin = column >= 2;
            if (sort != column) { sort = column; down = begin; }
            else if (down == begin) down = !down;
            else sort = -1;
            for (int i = 0; i < Columns.Length; i++) list.Columns[i].Text = Columns[i] + (i != sort ? "" : down ? "  ▼" : "  ▲");
            Search(true);
        }

        // ---- opening --------------------------------------------------------------------------------------------------

        Found Chosen() { return list.SelectedIndices.Count > 0 && list.SelectedIndices[0] < answer.Items.Count ? answer.Items[list.SelectedIndices[0]] : null; }

        bool CanOpen(Found f)
        {
            if (f == null) return false;
            if (f.Full.Length > 0) return true;
            Say("Strežnik ne ve, kako se ta mapa odpre na tvojem računalniku.\nNa strežniku zaženi »sokol setup« in vpiši pot do mape na drugih računalnikih.");
            return false;
        }

        void Open()
        {
            var f = Chosen();
            if (!CanOpen(f)) return;
            if (!f.IsFolder && Programs.Contains(Path.GetExtension(f.Name)) && MessageBox.Show(this, f.Name + "\n\nTo je program, ne dokument. Ga res zaženem?", "SOKOL", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            Start(new ProcessStartInfo(f.Full) { UseShellExecute = true, WorkingDirectory = f.IsFolder ? f.Full : f.Folder }, f);
        }

        void OpenFolder()
        {
            var f = Chosen();
            if (CanOpen(f)) Start(new ProcessStartInfo("explorer.exe", "/select,\"" + f.Full + "\"") { UseShellExecute = false }, f);
        }

        void CopyPath()
        {
            var f = Chosen();
            if (f == null) return;
            try { Clipboard.SetText(f.Full.Length > 0 ? f.Full : f.Folder + "\\" + f.Name); left.Text = "Pot je kopirana."; }
            catch (ExternalException) { left.Text = "Odložišče je zasedeno. Poskusi še enkrat."; }
        }

        /// <summary>On a thread of its own: a computer that is switched off must not stop the window for half a minute.</summary>
        void Start(ProcessStartInfo what, Found f)
        {
            left.Text = "Odpiram " + f.Name + " …";
            var t = new Thread(() =>
            {
                string bad = null;
                try
                {
                    if (!(f.IsFolder ? Directory.Exists(f.Full) : File.Exists(f.Full))) bad = "Tega ne morem odpreti:\n" + f.Full + "\n\nPreveri, ali imaš dostop do te mape v Raziskovalcu. Če je datoteka pravkar izbrisana ali premaknjena, išči še enkrat.";
                    else Process.Start(what);
                }
                catch (Win32Exception e)
                {
                    if (e.NativeErrorCode == 1155) { try { Process.Start("rundll32.exe", "shell32.dll,OpenAs_RunDLL " + f.Full); } catch (Win32Exception) { } }    // no program for this kind: Windows asks which
                    else if (e.NativeErrorCode != 1223) bad = "Tega ne morem odpreti:\n" + f.Full + "\n\n" + e.Message;       // 1223: the person said no
                }
                try { BeginInvoke((Action)(() => { left.Text = bad == null ? "Odprto: " + f.Name : "Ni odprto: " + f.Name; if (bad != null) Say(bad); })); }
                catch (InvalidOperationException) { }          // the window was closed meanwhile
            }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        /// <summary>Remembers where the folders are. If the server suddenly names another place, the person decides.</summary>
        void CheckShares(Answer a)
        {
            foreach (var s in a.Shares)
            {
                string key = "mapa:" + memory["streznik"] + ":" + s.Key, old = memory[key];
                if (s.Value.Length == 0 || s.Value == old) continue;
                bool good = old.Length == 0;
                if (!good && refused.Add(key + s.Value))       // asked once; until there is a yes nothing there can be opened
                {
                    good = MessageBox.Show(this, "Strežnik pravi, da je mapa »" + s.Key + "« zdaj tukaj:\n" + s.Value + "\n\nPrej je bila tukaj:\n" + old + "\n\nJe to prav?", "SOKOL", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
                }
                if (good) memory[key] = s.Value;
                else foreach (var f in a.Items) if (f.Root == s.Key) f.Full = "";
            }
        }

        // ---- keys and settings ----------------------------------------------------------------------------------------

        void BoxKey(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Down || e.KeyCode == Keys.PageDown || e.KeyCode == Keys.Enter)
            {
                if (old) chooseWhenDone = true;                // somebody types faster than the answer comes: never choose from the list before
                else if (answer.Items.Count > 0) ToList();
            }
            else if (e.KeyCode == Keys.Escape) box.Clear();
            else if (e.KeyCode == Keys.F5) Search(true);
            else return;
            e.Handled = e.SuppressKeyPress = true;
        }

        /// <summary>From the box to the list. Opening needs one more Enter there.</summary>
        void ToList()
        {
            if (list.SelectedIndices.Count == 0) list.SelectedIndices.Add(0);
            list.Items[list.SelectedIndices[0]].Focused = true;
            list.Focus();
        }

        void ListKey(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter) { if (e.Control) OpenFolder(); else Open(); }
            else if (e.KeyCode == Keys.C && e.Control) CopyPath();
            else if (e.KeyCode == Keys.F5) Search(true);
            else if (e.KeyCode == Keys.Escape || e.KeyCode == Keys.F && e.Control || e.KeyCode == Keys.Up && list.SelectedIndices.Count > 0 && list.SelectedIndices[0] == 0) { box.Focus(); box.SelectAll(); }
            else return;
            e.Handled = e.SuppressKeyPress = true;
        }

        void Say(string what) { MessageBox.Show(this, what, "SOKOL", MessageBoxButtons.OK, MessageBoxIcon.Information); }

        void AskServer()
        {
            using (var d = new Form { Text = "SOKOL – nastavitve", Font = Font, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, StartPosition = FormStartPosition.CenterParent, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink })
            {
                var p = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(14), ColumnCount = 1 };
                var text = new TextBox { Text = memory["streznik"], Width = Width / 3, AccessibleName = "Ime ali naslov strežnika", Margin = new Padding(3, 6, 3, 6) };
                var about = new Label { AutoSize = true, ForeColor = SystemColors.GrayText, MaximumSize = new Size(Width / 3, 0), Text = "Na primer STREZNIK ali 192.168.1.10. Na strežniku ga pokaže »sokol status«." };
                var ok = new Button { Text = "V redu", AutoSize = true, DialogResult = DialogResult.OK };
                var no = new Button { Text = "Prekliči", AutoSize = true, DialogResult = DialogResult.Cancel };
                var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Anchor = AnchorStyles.Right, Margin = new Padding(0, 14, 0, 0) };
                buttons.Controls.Add(no);
                buttons.Controls.Add(ok);
                p.Controls.Add(new Label { Text = "Ime ali naslov strežnika, na katerem teče SOKOL:", AutoSize = true });
                p.Controls.Add(text);
                p.Controls.Add(about);
                p.Controls.Add(buttons);
                d.Controls.Add(p);
                d.AcceptButton = ok;
                d.CancelButton = no;
                d.FormClosing += (s, e) =>
                {
                    if (d.DialogResult != DialogResult.OK || Server.Clean(text.Text) != null) return;
                    about.ForeColor = Color.Firebrick;
                    about.Text = "To ne more biti naslov. Vpiši samo ime strežnika, na primer STREZNIK, ali številke, na primer 192.168.1.10.";
                    e.Cancel = true;
                };
                if (d.ShowDialog(this) == DialogResult.OK) { memory["streznik"] = Server.Clean(text.Text); Connect(memory["streznik"]); }
                else if (server == null) { note.Visible = true; note.Text = "V nastavitvah vpiši ime strežnika, na katerem teče SOKOL."; }
            }
            box.Focus();
        }
    }
}
