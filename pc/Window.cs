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
using System.Web.Script.Serialization;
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
        [DllImport("user32")] static extern IntPtr SendMessageW(IntPtr window, int message, IntPtr w, IntPtr l);

        public static readonly int Show = Environment.OSVersion.Platform == PlatformID.Win32NT ? RegisterWindowMessageW("Sokol.Iskanje.Show") : -1;
        public static void ShowOther() { if (Show != -1) PostMessageW((IntPtr)0xffff, Show, IntPtr.Zero, IntPtr.Zero); }

        /// <summary>The grey words in an empty box.</summary>
        public static void Hint(TextBox box, string text) { if (Show != -1) SendMessageW(box.Handle, 0x1501, (IntPtr)1, text); }

        [ComImport, Guid("6E26E776-04F0-495D-80E4-3330352E3169"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface INames { void SetPropValue(IntPtr key, uint length, Guid what, [MarshalAs(UnmanagedType.Struct)] object value); void SetPropServer(IntPtr key, uint length, IntPtr what, int count, IntPtr server, int scope); void ClearProps(IntPtr key, uint length, IntPtr what, int count); void SetHwndProp(IntPtr window, uint id, uint child, Guid what, [MarshalAs(UnmanagedType.Struct)] object value); void SetHwndPropStr(IntPtr window, uint id, uint child, Guid what, [MarshalAs(UnmanagedType.LPWStr)] string value); }

        /// <summary>The name that a screen reader says. For a box to type in, Windows does not take it from .NET.</summary>
        public static void Name(Control c, string name)
        {
            if (Show == -1) return;
            try
            {
                var names = (INames)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("B5F8350B-0548-48B1-A6EE-88BD00B4A5E7")));
                foreach (string what in new[] { "608D3DF8-8128-4AA7-A428-F55E49267291", "C3A6921B-4A99-44F1-BCA6-61187052C431" })      // for older and for newer screen readers
                    names.SetHwndPropStr(c.Handle, 0xFFFFFFFC, 0, new Guid(what), name);
            }
            catch (COMException) { }                           // only a help; the window works without it
            catch (InvalidCastException) { }
        }

        /// <summary>From this row Shift and an arrow choose more.</summary>
        public static void Mark(ListView list, int row) { if (Show != -1) SendMessageW(list.Handle, 0x1043, IntPtr.Zero, (IntPtr)row); }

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
    sealed class CalmList : ListView
    {
        /// <summary>A right click on the titles of the columns (or the menu key for them), with the place on the screen.</summary>
        public event Action<Point> TitleMenu;

        public CalmList() { DoubleBuffered = true; }

        public Func<int> LeastFirst;

        /// <summary>A person has given this column another width. The ordinary event also comes when the program or Windows does it.</summary>
        public event Action<int> Pulled;

        protected override void WndProc(ref Message m)
        {
            // A person pulls the first column: below its smallest width it does not follow the mouse any more. HDN_ITEMCHANGING, with the answer "no".
            if (m.Msg == 0x4E && LeastFirst != null && Marshal.ReadInt32(m.LParam, 2 * IntPtr.Size) == -320 && Marshal.ReadInt32(m.LParam, 3 * IntPtr.Size) == 0)
            {
                var item = Marshal.ReadIntPtr(m.LParam, 3 * IntPtr.Size + 8);
                if (item != IntPtr.Zero && (Marshal.ReadInt32(item) & 1) != 0 && Marshal.ReadInt32(item, 4) < LeastFirst()) { m.Result = (IntPtr)1; return; }
            }
            // Windows passes this on from the row of titles, whose window is then named in the message.
            if (m.Msg == 0x7B && m.WParam != IntPtr.Zero && m.WParam != Handle && TitleMenu != null) { TitleMenu(Cursor.Position); return; }
            int note = m.Msg == 0x4E ? Marshal.ReadInt32(m.LParam, 2 * IntPtr.Size) : 0, column = note == -327 || note == -325 ? Marshal.ReadInt32(m.LParam, 3 * IntPtr.Size) : -1;
            base.WndProc(ref m);
            if (column >= 0 && Pulled != null) BeginInvoke((Action)(() => Pulled(column)));          // afterwards: now the old width still holds. Pulled with the mouse, or a double click between two titles
        }
    }

    /// <summary>What a column can show. The order here is the usual one; every person can change it.</summary>
    sealed class Column
    {
        public string Code, Title, Sort;
        public int Width;
        public bool Usual = true, Right, BigFirst;
        public Func<Found, string> Text;
    }

    sealed class Window : Frame
    {
        static readonly CultureInfo Slovenian = MakeCulture();
        static readonly string[] KindNames = { "Vse", "Mape", "DWG, DXF", "STEP", "PDF", "Slike", "Dokumenti" }, KindCodes = { "", "folder", "cad", "step", "pdf", "picture", "office" };
        // The first one always stays: it has the icon, and a list without names would be of no use.
        static readonly Column[] Columns =
        {
            new Column { Code = "ime", Title = "Ime", Sort = "name", Width = 340, Text = f => f.Name },
            new Column { Code = "mapa", Title = "Mapa", Sort = "path", Width = 420, Text = f => f.Folder },
            new Column { Code = "vrsta", Title = "Vrsta", Sort = "type", Width = 80, Usual = false, Text = f => f.IsFolder ? "mapa" : Path.GetExtension(f.Name).TrimStart('.').ToUpperInvariant() },
            new Column { Code = "velikost", Title = "Velikost", Sort = "size", Width = 90, Right = true, BigFirst = true, Text = f => f.IsFolder ? "" : N((f.Size + 1023) / 1024) + " kB" },
            new Column { Code = "spremenjeno", Title = "Spremenjeno", Sort = "time", Width = 140, BigFirst = true, Text = f => f.IsFolder ? "" : f.Time.ToString("d. M. yyyy  H:mm", CultureInfo.InvariantCulture) },
        };
        // Windows runs these instead of showing them, so the window asks first.
        static readonly HashSet<string> Programs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".exe", ".com", ".bat", ".cmd", ".ps1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".msi", ".msp", ".scr", ".hta", ".lnk", ".url", ".reg", ".pif", ".cpl", ".jar", ".msc", ".chm", ".application", ".appref-ms", ".scf", ".inf" };

        readonly Memory memory = new Memory();
        readonly TextBox box = new TextBox { AccessibleName = "Išči" };
        readonly ComboBox kind = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Vrsta datoteke" };
        readonly Button settings = new Button { Text = "Nastavitve…", AutoSize = true, UseVisualStyleBackColor = true };
        readonly CalmList list = new CalmList { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, VirtualMode = true, HideSelection = false, BorderStyle = BorderStyle.None, MultiSelect = true, AccessibleName = "Najdeno" };
        readonly Label note = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Visible = false };
        readonly StatusStrip bottom = new StatusStrip();
        readonly ToolStripStatusLabel left = new ToolStripStatusLabel { Spring = true, TextAlign = ContentAlignment.MiddleLeft }, right = new ToolStripStatusLabel();
        readonly ImageList icons = new ImageList { ColorDepth = ColorDepth.Depth32Bit };
        readonly System.Windows.Forms.Timer typing = new System.Windows.Forms.Timer { Interval = 60 }, watch = new System.Windows.Forms.Timer { Interval = 2000 };

        Server server;
        CancellationTokenSource running;
        readonly HashSet<string> refused = new HashSet<string>();
        Answer answer = new Answer();
        readonly float scale;
        Column sort;                                           // null: the best first
        bool down, away;
        bool old = true, chooseWhenDone;                       // old: the list on the screen is not yet for the words in the box

        const int MostTabs = 50;
        readonly List<Tab> tabs = new List<Tab>(), closed = new List<Tab>();
        Tab tab;                                               // the one in front; the fields above belong to it
        bool loading;                                          // the box is filled by the window, not by a person

        static CultureInfo MakeCulture() { var c = (CultureInfo)CultureInfo.GetCultureInfo("sl-SI").Clone(); c.NumberFormat.NumberGroupSeparator = "."; return c; }

        public Window()
        {
            Text = "SOKOL";
            Font = SystemFonts.MessageBoxFont;
            AutoScaleMode = AutoScaleMode.Dpi;
            using (var g = CreateGraphics()) scale = g.DpiX / 96f;
            Func<int, int> px = n => (int)(n * scale);
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(px(1040), px(640));
            MinimumSize = new Size(Math.Max(px(560), row.Least(Font.Height) + px(24)), px(320));       // with bigger letters the title bar needs more room
            using (var s = typeof(Window).Assembly.GetManifestResourceStream("sokol.ico")) if (s != null) Icon = new Icon(s);
            row.Picture = new Icon(Icon, SystemInformation.SmallIconSize);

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
            list.AllowColumnReorder = true;
            string[] by = memory["razvrsti"].Split(':');
            sort = Array.Find(Columns, k => k.Code == by[0]);
            down = sort != null && by.Length > 1 && by[1] == "dol";
            tabs.Add(tab = new Tab());                         // the tabs of the last time come when the window shows
            SetColumns(memory["stolpci"]);
            note.BackColor = list.BackColor;
            note.ForeColor = SystemColors.GrayText;
            note.Font = new Font(Font.FontFamily, 11);
            bottom.Items.AddRange(new ToolStripItem[] { left, right });
            bottom.ShowItemToolTips = false;
            bottom.Renderer = new Look.Bottom();
            BackColor = Look.Bar;
            var middle = new Panel { Dock = DockStyle.Fill };
            middle.Controls.Add(note);
            middle.Controls.Add(list);
            Controls.Add(middle);
            Controls.Add(top);
            Controls.Add(row);
            Controls.Add(bottom);

            var menu = new ContextMenuStrip();
            menu.Items.Add("Odpri", null, (s, e) => Open());
            menu.Items[0].Font = new Font(menu.Font, FontStyle.Bold);
            menu.Items.Add("Odpri mapo", null, (s, e) => OpenFolder());
            menu.Items.Add("Kopiraj", null, (s, e) => CopyFiles());
            menu.Items.Add("Kopiraj pot", null, (s, e) => CopyPath());
            ((ToolStripMenuItem)menu.Items[0]).ShortcutKeyDisplayString = "Enter";
            ((ToolStripMenuItem)menu.Items[1]).ShortcutKeyDisplayString = "Ctrl+Enter";
            ((ToolStripMenuItem)menu.Items[2]).ShortcutKeyDisplayString = "Ctrl+C";
            ((ToolStripMenuItem)menu.Items[3]).ShortcutKeyDisplayString = "Ctrl+Shift+C";
            var columns = new ToolStripMenuItem("Stolpci");
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(columns);
            menu.Opening += (s, e) => { e.Cancel = Chosen() == null; FillColumnMenu(columns.DropDownItems); };
            columns.DropDownItems.Add("");                     // so that it has an arrow from the beginning
            var titles = new ContextMenuStrip();
            list.TitleMenu += at => { FillColumnMenu(titles.Items); titles.Show(at); };
            list.ContextMenuStrip = menu;

            list.RetrieveVirtualItem += (s, e) => e.Item = Row(e.ItemIndex);
            list.DoubleClick += (s, e) => Open();
            list.ColumnClick += (s, e) => SortBy((Column)list.Columns[e.Column].Tag);
            list.ClientSizeChanged += (s, e) => Fit();
            list.LeastFirst = () => fitting ? 0 : LeastName;
            list.Pulled += n => { if (n >= list.Columns.Count) return; var h = list.Columns[n]; if (n == 0 && h.Width < LeastName) h.Width = LeastName; wanted[(Column)h.Tag] = h.Width; };
            list.ColumnReordered += (s, e) => BeginInvoke((Action)(() => memory["stolpci"] = GetColumns()));     // afterwards: now the old places still hold
            list.KeyDown += ListKey;
            box.KeyDown += BoxKey;
            box.TextChanged += (s, e) => { if (loading) return; old = true; chooseWhenDone = false; typing.Stop(); typing.Start(); ShowTabs(); };
            kind.SelectedIndexChanged += (s, e) => { if (loading) return; ShowTabs(); Search(true); };
            row.Choose += i => ToTab(tabs[i]);
            row.Shut += i => CloseTab(tabs[i]);
            row.New += () => NewTab(new Tab { Sort = sort, Down = down }, tabs.Count);
            row.Moved += (from, to) => { var t = tabs[from]; tabs.RemoveAt(from); tabs.Insert(to, t); ShowTabs(); };
            row.Menu += TabMenu;
            row.ShowAll += AllTabs;
            settings.Click += (s, e) => AskServer();
            typing.Tick += (s, e) => { typing.Stop(); Search(true); };
            watch.Tick += async (s, e) => await Watch();
            Shown += (s, e) =>
            {
                Native.Hint(box, "Ime, številka risbe ali naročila");
                Native.Name(box, box.AccessibleName);
                Fit();
                RememberedTabs();
                if (memory["streznik"].Length == 0) AskServer(); else Connect(memory["streznik"]);
                box.Focus();
            };
            FormClosing += (s, e) => { memory["stolpci"] = GetColumns(); RememberTabs(); };
            FormClosed += (s, e) => { watch.Stop(); if (running != null) running.Cancel(); };
        }

        protected override void OnSystemColorsChanged(EventArgs e)
        {
            base.OnSystemColorsChanged(e);
            BackColor = Look.Bar;
            Invalidate(true);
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
            foreach (var t in tabs) t.Answer = null;           // another server has other files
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
                var a = await server.Search(box.Text, KindCodes[kind.SelectedIndex], sort == null ? "" : sort.Sort, down, mine.Token);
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
            var chosen = new HashSet<string>(AllChosen().ConvertAll(Key));
            string front = Front();
            CheckShares(a);
            if (fromTop) Fill(a, null, null, 0); else Fill(a, chosen, front, -1);
            left.Text = Summary(a) + (box.Text.Trim().Length == 0 ? "" : "  (" + ms + " ms)");
            if (!old && chooseWhenDone) { chooseWhenDone = false; if (a.Items.Count > 0) ToList(); }
        }

        /// <summary>Puts an answer into the list. top: this row comes to the top, -1 leaves the place as it is.</summary>
        void Fill(Answer a, HashSet<string> chosen, string front, int top)
        {
            answer = a;
            list.BeginUpdate();
            list.SelectedIndices.Clear();
            list.VirtualListSize = a.Items.Count;
            if (chosen != null && chosen.Count > 0)
                for (int i = 0; i < a.Items.Count; i++)
                {
                    string x = Key(a.Items[i]);
                    if (chosen.Contains(x)) list.SelectedIndices.Add(i);
                    if (x == front) { list.Items[i].Focused = true; Native.Mark(list, i); }
                }
            if (top >= 0 && a.Items.Count > 0)
            {
                if (top > 0) list.EnsureVisible(a.Items.Count - 1);      // from below, so that the row stops at the top
                list.EnsureVisible(Math.Min(top, a.Items.Count - 1));
            }
            list.EndUpdate();
            list.Invalidate();
            note.Visible = a.Items.Count == 0;
            note.Text = a.Files == 0 ? (a.Listing ? "SOKOL še dela seznam. Počakaj malo." : "Seznam na strežniku je prazen.") : Advice();
            right.Text = (a.Listing ? "Seznam še nastaja: " : "Na seznamu: ") + N(a.Files) + " datotek";
        }

        /// <summary>What to try when nothing was found; what people get wrong most often.</summary>
        string Advice()
        {
            string s = box.Text.Trim();
            if (s.IndexOfAny(new[] { '\\', '"' }) < 0)
            {
                if (s.IndexOfAny(new[] { '*', '?' }) >= 0) return "Nič ni najdeno. Z zvezdico mora ustrezati celo ime; poskusi brez nje.";
                if (s.IndexOfAny(new[] { ',', ';', '\n' }) >= 0 || s.IndexOf(" ali ", StringComparison.OrdinalIgnoreCase) >= 0) return "Nič ni najdeno. V imenu morajo biti vse besede. Za vsako številko odpri svoj zavihek (Ctrl+T).";
            }
            return "Nič ni najdeno. Poskusi z manj besedami ali samo z začetkom besede.";
        }

        static string Key(Found f) { return f.Folder + "\\" + f.Name; }
        string Front() { var x = list.VirtualListSize > 0 ? list.FocusedItem : null; return x != null && x.Index >= 0 && x.Index < answer.Items.Count ? Key(answer.Items[x.Index]) : null; }

        string Summary(Answer a) { return box.Text.Trim().Length == 0 ? "Zadnje spremenjeno" : "Najdenih: " + N(a.Count) + (a.Count > a.Items.Count ? ", prikazanih prvih " + N(a.Items.Count) : ""); }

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
            if (i >= answer.Items.Count) return new ListViewItem(new string[list.Columns.Count]);
            var f = answer.Items[i];
            var texts = new string[list.Columns.Count];
            for (int c = 0; c < texts.Length; c++) texts[c] = ((Column)list.Columns[c].Tag).Text(f);
            return new ListViewItem(texts) { ImageIndex = IconFor(f) };
        }

        /// <summary>By number: a list that asks for its rows (VirtualMode) does not know the pictures by name.</summary>
        int IconFor(Found f)
        {
            string x = f.IsFolder ? "\\" : "." + Path.GetExtension(f.Name).TrimStart('.').ToLowerInvariant();
            if (!icons.Images.ContainsKey(x)) { var b = Native.Icon(x == "." ? "" : x, f.IsFolder) ?? new Bitmap(16, 16); icons.Images.Add(x, b); }
            return icons.Images.IndexOfKey(x);
        }

        // ---- tabs -----------------------------------------------------------------------------------------------------

        static string Title(Tab t)
        {
            string s = t.Words.Trim(), k = t.Kind == 0 ? "" : KindNames[t.Kind];
            return s.Length == 0 ? (k.Length == 0 ? "Novo iskanje" : k) : k.Length == 0 ? s : s + " · " + k;
        }

        /// <summary>Writes what is on the screen now into the tab in front.</summary>
        void Keep()
        {
            tab.Words = box.Text;
            tab.Kind = kind.SelectedIndex;
            tab.Sort = sort;
            tab.Down = down;
        }

        void ShowTabs()
        {
            Keep();
            row.Fill(tabs.ConvertAll(Title).ToArray(), tabs.IndexOf(tab));
        }

        /// <summary>Before another tab comes to the front: also the list, what is chosen in it, and how far down it is.</summary>
        void PutAside()
        {
            Keep();
            tab.Old = old || typing.Enabled;
            tab.Answer = away || answer.Files == 0 ? null : answer;
            tab.Chosen = new HashSet<string>(AllChosen().ConvertAll(Key));
            tab.Front = Front();
            tab.Top = list.VirtualListSize > 0 && list.TopItem != null ? list.TopItem.Index : 0;
            tab.InList = list.Focused;
        }

        void ToTab(Tab t)
        {
            if (t == tab) return;
            if (tabs.Contains(tab)) PutAside();
            BringUp(t);
        }

        /// <summary>First the list as it was, at once; then the server is asked whether it is still right.</summary>
        void BringUp(Tab t)
        {
            typing.Stop();
            if (running != null) running.Cancel();             // an answer for the other tab must not come into this one
            chooseWhenDone = false;
            tab = t;
            loading = true;
            box.Text = t.Words;
            box.SelectionStart = box.TextLength;
            kind.SelectedIndex = t.Kind;
            loading = false;
            sort = t.Sort;
            down = t.Down;
            if (sort != null && !("," + GetColumns()).Contains("," + sort.Code + ":")) { sort = null; down = false; }      // its column was hidden in the meantime
            ShowArrow();
            old = t.Old || t.Answer == null;
            if (server != null && !away)
            {
                if (t.Answer != null) { Fill(t.Answer, t.Chosen, t.Front, t.Top); left.Text = Summary(t.Answer); }
                else { answer = new Answer(); list.SelectedIndices.Clear(); list.VirtualListSize = 0; note.Visible = false; left.Text = ""; }
            }
            if (t.InList && list.VirtualListSize > 0) list.Focus(); else box.Focus();
            ShowTabs();
            RememberTabs();
            Search(false);
        }

        void NewTab(Tab t, int place)
        {
            if (tabs.Count >= MostTabs) { left.Text = "Odprtih je že " + MostTabs + " zavihkov. Najprej katerega zapri."; return; }
            tabs.Insert(place, t);
            ToTab(t);
        }

        /// <summary>The last tab stays; closing it only empties it.</summary>
        void CloseTab(Tab t)
        {
            if (t == tab) PutAside();
            if (t.Words.Trim().Length > 0 || t.Kind > 0)       // an empty one is not worth bringing back
            {
                closed.Add(new Tab { Words = t.Words, Kind = t.Kind, Sort = t.Sort, Down = t.Down });
                if (closed.Count > 20) closed.RemoveAt(0);
            }
            int i = tabs.IndexOf(t);
            tabs.Remove(t);
            if (tabs.Count == 0) tabs.Add(new Tab { Sort = sort, Down = down });
            if (t == tab) ToTab(tabs[Math.Min(i, tabs.Count - 1)]);
            else { ShowTabs(); RememberTabs(); }
        }

        void Reopen()
        {
            if (closed.Count == 0 || tabs.Count >= MostTabs) return;
            var t = closed[closed.Count - 1];
            closed.Remove(t);
            NewTab(t, tabs.Count);
        }

        void TabMenu(int i, Point at)
        {
            var t = tabs[i];
            var m = new ContextMenuStrip();
            m.Items.Add(new ToolStripMenuItem("Nov zavihek", null, (s, e) => NewTab(new Tab { Sort = sort, Down = down }, tabs.Count)) { ShortcutKeyDisplayString = "Ctrl+T" });
            m.Items.Add(new ToolStripMenuItem("Podvoji zavihek", null, (s, e) => { ShowTabs(); NewTab(new Tab { Words = t.Words, Kind = t.Kind, Sort = t.Sort, Down = t.Down }, tabs.IndexOf(t) + 1); }));
            m.Items.Add(new ToolStripMenuItem("Znova odpri zaprti zavihek", null, (s, e) => Reopen()) { ShortcutKeyDisplayString = "Ctrl+Shift+T", Enabled = closed.Count > 0 });
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(new ToolStripMenuItem("Zapri zavihek", null, (s, e) => CloseTab(t)) { ShortcutKeyDisplayString = "Ctrl+W", Enabled = tabs.Count > 1 });
            m.Items.Add(new ToolStripMenuItem("Zapri druge zavihke", null, (s, e) => { ToTab(t); foreach (var x in tabs.ToArray()) if (x != t) CloseTab(x); }) { Enabled = tabs.Count > 1 });
            ShowOnce(m, at);
        }

        void AllTabs(Point at)
        {
            ShowTabs();
            var m = new ContextMenuStrip();
            foreach (var x in tabs)
            {
                var t = x;
                string s = Title(t);
                m.Items.Add(new ToolStripMenuItem((s.Length > 60 ? s.Substring(0, 60) + "…" : s).Replace("&", "&&"), null, (o, e) => ToTab(t)) { Checked = t == tab });
            }
            ShowOnce(m, at);
        }

        void ShowOnce(ContextMenuStrip m, Point at)
        {
            m.Closed += (s, e) => BeginInvoke((Action)m.Dispose);        // afterwards: the click still has to arrive
            m.Show(at);
        }

        /// <summary>Several tabs are there again after the next start. A single one begins empty, as somebody who only wants to search expects.</summary>
        void RememberTabs()
        {
            Keep();
            var l = new List<object>();
            if (tabs.Count > 1) foreach (var t in tabs) l.Add(new[] { t.Words, KindCodes[t.Kind], t.Sort == null ? "" : t.Sort.Code + (t.Down ? ":dol" : ":gor") });
            memory["zavihki"] = l.Count == 0 ? "" : new JavaScriptSerializer().Serialize(l);
            memory["zavihek"] = l.Count == 0 ? "" : tabs.IndexOf(tab).ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Anything in the file that is not understood is left out.</summary>
        void RememberedTabs()
        {
            object[] l = null;
            try { l = memory["zavihki"].Length == 0 ? null : new JavaScriptSerializer().DeserializeObject(memory["zavihki"]) as object[]; }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            var found = new List<Tab>();
            foreach (var o in l ?? new object[0])
            {
                var x = o as object[];
                if (x == null || x.Length != 3 || !Array.TrueForAll(x, y => y is string) || found.Count == MostTabs) continue;
                string[] by = ((string)x[2]).Split(':');
                found.Add(new Tab { Words = (string)x[0], Kind = Math.Max(0, Array.IndexOf(KindCodes, (string)x[1])), Sort = Array.Find(Columns, k => k.Code == by[0]), Down = by.Length > 1 && by[1] == "dol" });
            }
            if (found.Count < 2) { ShowTabs(); return; }
            int n;
            tabs.Clear();
            tabs.AddRange(found);
            BringUp(tabs[int.TryParse(memory["zavihek"], out n) && n >= 0 && n < tabs.Count ? n : 0]);
        }

        /// <summary>The keys that browsers have for tabs. They work wherever the keyboard is in the window.</summary>
        protected override bool ProcessCmdKey(ref Message m, Keys k)
        {
            bool held = (m.LParam.ToInt64() & 0x40000000) != 0;          // a key that is kept down opens or closes only one
            int i = tabs.IndexOf(tab), n = tabs.Count;
            if (k == (Keys.Control | Keys.T)) { if (!held) NewTab(new Tab { Sort = sort, Down = down }, n); }
            else if (k == (Keys.Control | Keys.W) || k == (Keys.Control | Keys.F4)) { if (!held) CloseTab(tab); }
            else if (k == (Keys.Control | Keys.Shift | Keys.T)) { if (!held) Reopen(); }
            else if (k == (Keys.Control | Keys.Tab) || k == (Keys.Control | Keys.PageDown)) ToTab(tabs[(i + 1) % n]);
            else if (k == (Keys.Control | Keys.Shift | Keys.Tab) || k == (Keys.Control | Keys.PageUp)) ToTab(tabs[(i + n - 1) % n]);
            else if (k >= (Keys.Control | Keys.D1) && k <= (Keys.Control | Keys.D8)) { int x = k - (Keys.Control | Keys.D1); if (x < n) ToTab(tabs[x]); }
            else if (k == (Keys.Control | Keys.D9)) ToTab(tabs[n - 1]);                                                  // the last one, as in browsers
            else return base.ProcessCmdKey(ref m, k);
            return true;
        }

        // ---- columns --------------------------------------------------------------------------------------------------

        /// <summary>First click up, second click down. Size and time begin with the biggest and the newest.</summary>
        void SortBy(Column k)
        {
            down = k != null && (sort == k ? !down : k.BigFirst);
            sort = k;
            memory["razvrsti"] = k == null ? "" : k.Code + (down ? ":dol" : ":gor");
            ShowArrow();
            Search(true);
        }

        void ShowArrow()
        {
            foreach (ColumnHeader h in list.Columns) { var k = (Column)h.Tag; h.Text = k.Title + (k != sort ? "" : down ? "  ▼" : "  ▲"); }
        }

        readonly Dictionary<Column, int> wanted = new Dictionary<Column, int>();     // how wide the person wants them; in a narrow window some are narrower
        bool fitting;
        int LeastName { get { return Font.Height * 7; } }      // so that a drawing number can always be read

        /// <summary>In a narrow window first the folder and then the name give room, so that size and date stay in sight. In a wide one they are as before.</summary>
        void Fit()
        {
            if (fitting || list.Columns.Count == 0 || !Visible || WindowState == FormWindowState.Minimized) return;
            int over = -list.ClientSize.Width;
            foreach (ColumnHeader h in list.Columns) over += wanted[(Column)h.Tag];
            fitting = true;
            foreach (string code in new[] { "mapa", "ime" })
                foreach (ColumnHeader h in list.Columns)
                {
                    var k = (Column)h.Tag;
                    if (k.Code != code) continue;
                    int w = Math.Min(wanted[k], Math.Max(wanted[k] - Math.Max(0, over), Font.Height * (code == "ime" ? 11 : 6)));
                    over -= wanted[k] - w;
                    if (h.Width != w) h.Width = w;
                }
            fitting = false;
        }

        /// <summary>The columns from left to right with their widths, as "ime:340,mapa:420". Widths are for a screen without scaling.</summary>
        string GetColumns()
        {
            var l = new List<ColumnHeader>();
            foreach (ColumnHeader h in list.Columns) l.Add(h);
            l.Sort((x, y) => x.DisplayIndex.CompareTo(y.DisplayIndex));
            return string.Join(",", l.ConvertAll(h => ((Column)h.Tag).Code + ":" + (int)Math.Round((wanted.ContainsKey((Column)h.Tag) ? wanted[(Column)h.Tag] : h.Width) / scale)));
        }

        /// <summary>Shows these columns. Anything that is not understood is left out; empty means the usual ones.</summary>
        void SetColumns(string text)
        {
            var order = new List<Column>();
            var wide = new Dictionary<Column, int>();
            foreach (string part in text.Split(','))
            {
                string[] x = part.Split(':');
                var k = Array.Find(Columns, y => y.Code == x[0]);
                int n;
                if (k == null || order.Contains(k)) continue;
                order.Add(k);
                wide[k] = x.Length > 1 && int.TryParse(x[1], out n) ? Math.Max(30, Math.Min(n, 3000)) : k.Width;
            }
            if (order.Count == 0) foreach (var k in Columns) if (k.Usual) order.Add(k);
            if (!order.Contains(Columns[0])) order.Insert(0, Columns[0]);
            fitting = true;
            list.BeginUpdate();
            list.Columns.Clear();
            // In the list itself they are always in the usual order, so the icon stays with the name; only the place on the screen is different.
            foreach (var k in Columns)
                if (order.Contains(k)) list.Columns.Add(new ColumnHeader { Text = k.Title, Tag = k, Width = (int)((wide.ContainsKey(k) ? wide[k] : k.Width) * scale), TextAlign = k.Right ? HorizontalAlignment.Right : HorizontalAlignment.Left });
            for (int i = 0; i < order.Count; i++)
                foreach (ColumnHeader h in list.Columns) if (h.Tag == order[i]) { h.DisplayIndex = i; break; }
            if (sort != null && !order.Contains(sort)) SortBy(null);          // nobody could see why the list is in this order
            ShowArrow();
            wanted.Clear();
            foreach (ColumnHeader h in list.Columns)
            {
                if (h.Tag == Columns[0] && h.Width < LeastName) h.Width = LeastName;
                wanted[(Column)h.Tag] = h.Width;
            }
            list.EndUpdate();
            fitting = false;
            Fit();
            list.Invalidate();
        }

        void FillColumnMenu(ToolStripItemCollection items)
        {
            items.Clear();
            string now = "," + GetColumns();
            foreach (var x in Columns)
            {
                var k = x;
                bool shown = now.Contains("," + k.Code + ":");
                items.Add(new ToolStripMenuItem(k.Title, null, (s, e) => Toggle(k, shown)) { Checked = shown, Enabled = k != Columns[0] });
            }
            items.Add(new ToolStripSeparator());
            items.Add(new ToolStripMenuItem("Najboljše ujemanje najprej", null, (s, e) => SortBy(null)) { Checked = sort == null });
            items.Add(new ToolStripMenuItem("Ponastavi stolpce", null, (s, e) => { SetColumns(""); memory["stolpci"] = GetColumns(); }));
        }

        void Toggle(Column k, bool shown)
        {
            var l = new List<string>(GetColumns().Split(','));
            if (shown) l.RemoveAll(x => x.StartsWith(k.Code + ":")); else l.Add(k.Code);
            SetColumns(string.Join(",", l));
            memory["stolpci"] = GetColumns();
        }

        // ---- opening --------------------------------------------------------------------------------------------------

        Found Chosen() { return list.SelectedIndices.Count > 0 && list.SelectedIndices[0] < answer.Items.Count ? answer.Items[list.SelectedIndices[0]] : null; }

        List<Found> AllChosen()
        {
            var l = new List<Found>();
            foreach (int i in list.SelectedIndices) if (i < answer.Items.Count) l.Add(answer.Items[i]);
            return l;
        }

        bool CanOpen(Found f)
        {
            if (f == null) return false;
            if (f.Full.Length > 0) return true;
            Say("Strežnik ne ve, kako se ta mapa odpre na tvojem računalniku.\nNa strežniku zaženi »sokol setup« in vpiši pot do mape na drugih računalnikih.");
            return false;
        }

        void Open()
        {
            var all = AllChosen();
            if (all.Count > 5 && MessageBox.Show(this, "Izbranih je " + N(all.Count) + ". Res odprem vse?", "SOKOL", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            foreach (var f in all) { if (!CanOpen(f)) return; OpenOne(f); }
        }

        void OpenOne(Found f)
        {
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
            var all = AllChosen();
            if (all.Count > 0) ToClipboard(new DataObject(DataFormats.UnicodeText, Paths(all)), all.Count == 1 ? "Pot je kopirana." : "Kopiranih poti: " + N(all.Count));
        }

        static string Paths(List<Found> l) { return string.Join("\r\n", l.ConvertAll(f => f.Full.Length > 0 ? f.Full : f.Folder + "\\" + f.Name)); }

        /// <summary>
        /// The files themselves, as in Explorer: they can be pasted into a folder or an e-mail. Where only text fits, their paths are pasted.
        /// Nothing is read here; the program that pastes does the copying.
        /// </summary>
        void CopyFiles()
        {
            var all = AllChosen();
            foreach (var f in all) if (!CanOpen(f)) return;
            if (all.Count == 0) return;
            var paths = new System.Collections.Specialized.StringCollection();
            foreach (var f in all) paths.Add(f.Full);
            var d = new DataObject();
            d.SetFileDropList(paths);
            d.SetText(Paths(all));
            d.SetData("Preferred DropEffect", new MemoryStream(new byte[] { 1, 0, 0, 0 }));      // to copy, never to move
            ToClipboard(d, all.Count == 1 ? "Kopirano: " + all[0].Name : "Kopiranih: " + N(all.Count));
        }

        void ToClipboard(DataObject d, string done)
        {
            try { Clipboard.SetDataObject(d, true, 5, 50); left.Text = done; }
            catch (ExternalException) { left.Text = "Odložišče je zasedeno. Poskusi še enkrat."; }
        }

        void ChooseAll()
        {
            list.BeginUpdate();
            for (int i = 0; i < answer.Items.Count; i++) list.SelectedIndices.Add(i);
            list.EndUpdate();
            left.Text = "Izbranih: " + N(answer.Items.Count);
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
            else if (e.KeyCode == Keys.C && e.Control && e.Shift) CopyPath();
            else if ((e.KeyCode == Keys.C || e.KeyCode == Keys.Insert) && e.Control) CopyFiles();
            else if (e.KeyCode == Keys.A && e.Control) ChooseAll();
            else if (e.KeyCode == Keys.V && e.Control || e.KeyCode == Keys.Insert && e.Shift) { box.Focus(); box.SelectAll(); box.Paste(); }      // a number from a drawing: search for it
            else if (e.KeyCode == Keys.X && e.Control || e.KeyCode == Keys.Delete || e.KeyCode == Keys.F2) left.Text = "SOKOL datotek ne spreminja. Odpri mapo: Ctrl+Enter.";
            else if (e.KeyCode == Keys.F5) Search(true);
            else if (e.KeyCode == Keys.Escape || e.KeyCode == Keys.F && e.Control || e.KeyCode == Keys.Up && !e.Shift && list.SelectedIndices.Count == 1 && list.SelectedIndices[0] == 0) { box.Focus(); box.SelectAll(); }
            else return;
            e.Handled = e.SuppressKeyPress = true;
        }

        void Say(string what) { MessageBox.Show(this, what, "SOKOL", MessageBoxButtons.OK, MessageBoxIcon.Information); }

        void AskServer()
        {
            using (var d = new Form { Text = "SOKOL – nastavitve", BackColor = Look.Bar, Font = Font, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, StartPosition = FormStartPosition.CenterParent, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink })
            {
                var p = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(14), ColumnCount = 1 };
                var text = new TextBox { Text = memory["streznik"], Width = Width / 3, AccessibleName = "Ime ali naslov strežnika", Margin = new Padding(3, 6, 3, 6) };
                var about = new Label { AutoSize = true, ForeColor = Look.Soft, MaximumSize = new Size(Width / 3, 0), Text = "Na primer STREZNIK ali 192.168.1.10. Na strežniku ga pokaže »sokol status«." };
                var ok = new Button { Text = "V redu", AutoSize = true, UseVisualStyleBackColor = true, DialogResult = DialogResult.OK };
                var no = new Button { Text = "Prekliči", AutoSize = true, UseVisualStyleBackColor = true, DialogResult = DialogResult.Cancel };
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
