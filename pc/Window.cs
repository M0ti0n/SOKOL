using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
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
    }

    sealed class Window : Frame
    {
        static readonly CultureInfo Slovenian = MakeCulture();
        static readonly string[] KindNames = { "Vse", "Mape", "DWG, DXF", "STEP", "PDF", "Slike", "Dokumenti" }, KindCodes = { "", "folder", "cad", "step", "pdf", "picture", "office" };
        // The first one always stays: it has the sign of the kind, and a list without names would be of no use.
        static readonly Column[] Columns =
        {
            new Column { Code = "ime", Title = "Ime", Sort = "name", Width = 340, Text = f => f.Name },
            new Column { Code = "mapa", Title = "Mapa", Sort = "path", Width = 430, Text = f => f.Folder },
            new Column { Code = "vrsta", Title = "Vrsta", Sort = "type", Width = 80, Usual = false, Text = f => f.IsFolder ? "mapa" : Path.GetExtension(f.Name).TrimStart('.').ToUpperInvariant() },
            new Column { Code = "velikost", Title = "Velikost", Sort = "size", Width = 88, Right = true, BigFirst = true, Text = f => f.IsFolder ? "" : N((f.Size + 1023) / 1024) + " kB" },
            new Column { Code = "spremenjeno", Title = "Spremenjeno", Sort = "time", Width = 155, BigFirst = true, Text = f => f.IsFolder ? "" : f.Time.ToString("d. M. yyyy  H:mm", CultureInfo.InvariantCulture) },
        };
        // Windows runs these instead of showing them, so the window asks first.
        static readonly HashSet<string> Programs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".exe", ".com", ".bat", ".cmd", ".ps1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".msi", ".msp", ".scr", ".hta", ".lnk", ".url", ".reg", ".pif", ".cpl", ".jar", ".msc", ".chm", ".application", ".appref-ms", ".scf", ".inf" };

        readonly Memory memory = new Memory();
        readonly Field field = new Field(true, "Išči");
        readonly TextBox box;
        readonly Choice kind = new Choice("Vrsta datoteke", KindNames);
        readonly CalmList list = new CalmList { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, VirtualMode = true, HideSelection = false, BorderStyle = BorderStyle.None, MultiSelect = true, AccessibleName = "Najdeno" };
        readonly Middle note = new Middle();
        readonly BottomLine bottom = new BottomLine();
        readonly Label left;
        readonly Panel top = new Panel { Dock = DockStyle.Top }, middle = new Panel { Dock = DockStyle.Fill };
        readonly Sheet sheet = new Sheet { Dock = DockStyle.Fill };
        readonly ImageList icons = new ImageList { ColorDepth = ColorDepth.Depth32Bit };         // only for the height of the rows
        readonly System.Windows.Forms.Timer typing = new System.Windows.Forms.Timer { Interval = 60 }, watch = new System.Windows.Forms.Timer { Interval = 2000 };

        Server server;
        CancellationTokenSource running;
        readonly HashSet<string> refused = new HashSet<string>();
        Answer answer = new Answer();
        Column sort;                                           // null: the best first
        bool down, away;
        bool old = true, chooseWhenDone;                       // old: the list on the screen is not yet for the words in the box

        const int MostTabs = 50;
        readonly List<Tab> tabs = new List<Tab>(), closed = new List<Tab>();
        Tab tab;                                               // the one in front; the fields above belong to it
        List<string> hidden;                                   // what this person does not want to see (class Hiding)
        bool loading;                                          // the box is filled by the window, not by a person

        static CultureInfo MakeCulture() { var c = (CultureInfo)CultureInfo.GetCultureInfo("sl-SI").Clone(); c.NumberFormat.NumberGroupSeparator = "."; return c; }

        public Window()
        {
            Text = "SOKOL";
            Font = Ui.Letters(Face.Usual, 14.5);
            AutoScaleMode = AutoScaleMode.None;                // sizes come from Ui.Px
            StartPosition = FormStartPosition.CenterScreen;
            var screen = Screen.PrimaryScreen.WorkingArea;
            Size = new Size(Math.Min(screen.Width, Ui.Px(1120)), Math.Min(screen.Height, Ui.Px(720)));
            using (var g = CreateGraphics()) MinimumSize = new Size(Math.Max((int)(560 * g.DpiX / 96), TabRow.Least() + 24), Math.Max((int)(320 * g.DpiX / 96), Ui.Px(280)));       // with bigger letters the title bar needs more room
            using (var s = typeof(Window).Assembly.GetManifestResourceStream("sokol.ico")) if (s != null) Icon = new Icon(s);

            box = field.Box;
            left = bottom.Left_;
            hidden = Hiding.Read(memory["skrij"]);
            row.Height = Ui.Px(48);
            top.Height = Ui.Px(66);
            top.Controls.Add(field);
            top.Controls.Add(kind);
            top.Layout += (s, e) => PlaceTop();
            middle.Padding = new Padding(Ui.Px(8));
            middle.Controls.Add(sheet);
            sheet.Inside.Controls.Add(note);
            sheet.Inside.Controls.Add(list);

            icons.ImageSize = new Size(Math.Min(256, Ui.Px(40)), Math.Min(256, CalmList.RowHeight - 1));
            icons.Images.Add(new Bitmap(icons.ImageSize.Width, icons.ImageSize.Height));
            list.SmallImageList = icons;
            list.FileAt = i => i >= 0 && i < answer.Items.Count ? answer.Items[i] : null;
            list.AllowColumnReorder = true;
            string[] by = memory["razvrsti"].Split(':');
            sort = Array.Find(Columns, k => k.Code == by[0]);
            down = sort != null && by.Length > 1 && by[1] == "dol";
            tabs.Add(tab = new Tab());                         // the tabs of the last time come when the window shows
            if (memory["videz"] != "3") { memory["stolpci"] = Regex.Replace(memory["stolpci"], ":\\d+", ""); memory["videz"] = "3"; }       // widths from before version 0.3 were for smaller letters
            SetColumns(memory["stolpci"]);
            Dress();
            Controls.Add(middle);
            Controls.Add(top);
            Controls.Add(row);
            Controls.Add(bottom);

            var menu = new Popup();
            menu.Add("Odpri", "open", Open, "Enter");
            menu.Add("Odpri mapo", "folder", OpenFolder, "Ctrl+Enter");
            menu.Add("Kopiraj", "copy", CopyFiles, "Ctrl+C");
            menu.Add("Kopiraj pot", "path", CopyPath, "Ctrl+Shift+C");
            menu.Line();
            var hide = menu.Add("Ne pokaži več", "hide", HideChosen);
            var columns = menu.Add("Stolpci", "columns", null);
            columns.DropDownItems.Add("");                     // so that it has an arrow from the beginning
            menu.Opening += (s, e) =>
            {
                e.Cancel = Chosen() == null;
                string x = EndingOfChosen();
                hide.Visible = x != null;
                hide.Text = hide.AccessibleName = "Ne pokaži več datotek ." + x;
                FillColumnMenu(columns.DropDownItems);
            };
            var titles = new Popup();
            list.TitleMenu += at => { FillColumnMenu(titles.Items); titles.Show(at); };
            list.ContextMenuStrip = menu;

            list.RetrieveVirtualItem += (s, e) => e.Item = Row(e.ItemIndex);
            list.DoubleClick += (s, e) => Open();
            list.ColumnClick += (s, e) => SortBy((Column)list.Columns[e.Column].Tag);
            list.ClientSizeChanged += (s, e) => { Fit(); if (IsHandleCreated) BeginInvoke((Action)(() => { if (!list.Pulling) list.NoEmptyScrollBar(); })); };
            list.Pulled += n => { if (n >= list.Columns.Count) return; var h = list.Columns[n]; if (n == 0 && h.Width < LeastName) h.Width = LeastName; wanted[(Column)h.Tag] = h.Width; };
            list.ColumnReordered += (s, e) => BeginInvoke((Action)(() => memory["stolpci"] = GetColumns()));     // afterwards: now the old places still hold
            list.KeyDown += ListKey;
            box.KeyDown += BoxKey;
            box.TextChanged += (s, e) => { if (loading) return; old = true; chooseWhenDone = false; tab.Everything = false; typing.Stop(); typing.Start(); ShowTabs(); };
            kind.Changed += () => { if (loading) return; ShowTabs(); Search(true); };
            row.Choose += i => ToTab(tabs[i]);
            row.Shut += i => CloseTab(tabs[i]);
            row.New += () => NewTab(new Tab { Sort = sort, Down = down }, tabs.Count);
            row.Moved += (from, to) => { var t = tabs[from]; tabs.RemoveAt(from); tabs.Insert(to, t); ShowTabs(); };
            row.Menu += TabMenu;
            row.ShowAll += AllTabs;
            row.Main += MainMenu;
            note.Button.Click += (s, e) => AskSettings();
            bottom.More.Click += (s, e) => { tab.Everything = !tab.Everything; box.Focus(); Search(true); };
            typing.Tick += (s, e) => { typing.Stop(); Search(true); };
            watch.Tick += async (s, e) => await Watch();
            Shown += (s, e) =>
            {
                Native.Hint(box, "Ime, številka risbe ali naročila");
                Native.Name(box, box.AccessibleName);
                Fit();
                RememberedTabs();
                if (memory["streznik"].Length == 0) AskSettings(); else Connect(memory["streznik"]);
                box.Focus();
            };
            FormClosing += (s, e) => { memory["stolpci"] = GetColumns(); RememberTabs(); };
            FormClosed += (s, e) => { watch.Stop(); if (running != null) running.Cancel(); };
        }

        protected override void OnSystemColorsChanged(EventArgs e)
        {
            base.OnSystemColorsChanged(e);
            Dress();
            Invalidate(true);
        }

        void Dress()
        {
            BackColor = middle.BackColor = sheet.BackColor = Look.Floor;
            top.BackColor = field.BackColor = kind.BackColor = sheet.Inside.BackColor = list.BackColor = note.BackColor = bottom.BackColor = Look.Plate;
            list.ForeColor = Look.InkOnPlate;
        }

        /// <summary>The box gets the room that the kinds of files leave. In a narrow window these are one button with a menu.</summary>
        void PlaceTop()
        {
            int edge = Ui.Px(12), gap = Ui.Px(10), high = Ui.Px(42), room = top.ClientSize.Width - 2 * edge - gap;
            if (room < 50) return;
            bool small = room - kind.Best.Width < Ui.Px(300);
            var k = small ? kind.Least : kind.Best;
            kind.Small = small;
            field.SetBounds(edge, edge, room - k.Width, high);
            kind.SetBounds(edge + room - k.Width + gap, edge, k.Width, high);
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
                var a = await server.Search(box.Text, KindCodes[kind.Index], sort == null ? "" : sort.Sort, down, tab.Everything ? new List<string>() : Hiding.Endings(hidden), mine.Token);
                if (mine.IsCancellationRequested) return;
                Show(a, fromTop, clock.ElapsedMilliseconds);
            }
            catch (Exception e) when (e is HttpRequestException || e is OperationCanceledException || e is ObjectDisposedException) { if (!mine.IsCancellationRequested) Away(); }
            catch (Exception e) when (e is FormatException || e is ArgumentException || e is InvalidCastException || e is KeyNotFoundException || e is InvalidOperationException)
            {
                if (!mine.IsCancellationRequested) Away("Na tem naslovu odgovarja nekaj, kar ni SOKOL\nPreveri naslov v nastavitvah.");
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
            if (a.Items.Count > 0) note.Visible = false;
            else if (a.Hidden > 0) note.Say("Vse najdeno je skrito\nSpodaj klikni »Pokaži«. Kaj je skrito, izbereš v nastavitvah.", "hide");
            else if (a.Files > 0) note.Say(Advice(), "nothing");
            else note.Say(a.Listing ? "SOKOL še dela seznam\nPočakaj malo." : "Seznam na strežniku je prazen", "search");
            if (tab.Everything) bottom.Say("Prikazane so tudi skrite", "Skrij");
            else bottom.Say("Skritih: " + N(a.Hidden), a.Hidden > 0 ? "Pokaži" : "");
            bottom.State((a.Listing ? "Seznam še nastaja: " : "Na seznamu: ") + N(a.Files) + " datotek", N(a.Files) + " datotek", !a.Listing);
        }

        /// <summary>What to try when nothing was found; what people get wrong most often.</summary>
        string Advice()
        {
            string s = box.Text.Trim();
            if (s.IndexOfAny(new[] { '\\', '"' }) < 0)
            {
                if (s.IndexOfAny(new[] { '*', '?' }) >= 0) return "Nič ni najdeno\nZ zvezdico mora ustrezati celo ime; poskusi brez nje.";
                if (s.IndexOfAny(new[] { ',', ';', '\n' }) >= 0 || s.IndexOf(" ali ", StringComparison.OrdinalIgnoreCase) >= 0) return "Nič ni najdeno\nV imenu morajo biti vse besede. Za vsako številko odpri svoj zavihek (Ctrl+T).";
            }
            return "Nič ni najdeno\nPoskusi z manj besedami ali samo z začetkom besede.";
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
            note.Say(why ?? "SOKOL ne odgovarja\nNaslov je " + memory["streznik"] + ". Poskušam naprej. Preveri omrežje ali naslov v nastavitvah.", "away", true, true);
            left.Text = "";
            bottom.Say("", "");
            bottom.State("Ni povezave", "", false);
        }

        static string N(long n) { return n.ToString("#,0", Slovenian); }

        ListViewItem Row(int i)
        {
            if (i >= answer.Items.Count) return new ListViewItem(new string[list.Columns.Count]);
            var f = answer.Items[i];
            var texts = new string[list.Columns.Count];
            for (int c = 0; c < texts.Length; c++) texts[c] = ((Column)list.Columns[c].Tag).Text(f);
            return new ListViewItem(texts) { ImageIndex = 0 };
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
            tab.Kind = kind.Index;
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
            kind.Index = t.Kind;
            loading = false;
            sort = t.Sort;
            down = t.Down;
            if (sort != null && !("," + GetColumns()).Contains("," + sort.Code + ":")) { sort = null; down = false; }      // its column was hidden in the meantime
            ShowArrow();
            old = t.Old || t.Answer == null;
            if (server != null && !away)
            {
                if (t.Answer != null) { Fill(t.Answer, t.Chosen, t.Front, t.Top); left.Text = Summary(t.Answer); }
                else { answer = new Answer(); list.SelectedIndices.Clear(); list.VirtualListSize = 0; note.Visible = false; left.Text = ""; bottom.Say("", ""); }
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
            var m = new Popup();
            m.Add("Nov zavihek", "plus", () => NewTab(new Tab { Sort = sort, Down = down }, tabs.Count), "Ctrl+T");
            m.Add("Podvoji zavihek", "copy", () => { ShowTabs(); NewTab(new Tab { Words = t.Words, Kind = t.Kind, Sort = t.Sort, Down = t.Down }, tabs.IndexOf(t) + 1); });
            m.Add("Znova odpri zaprti zavihek", "back", Reopen, "Ctrl+Shift+T").Enabled = closed.Count > 0;
            m.Line();
            m.Add("Zapri zavihek", "close", () => CloseTab(t), "Ctrl+W").Enabled = tabs.Count > 1;
            m.Add("Zapri druge zavihke", "others", () => { ToTab(t); foreach (var x in tabs.ToArray()) if (x != t) CloseTab(x); }).Enabled = tabs.Count > 1;
            m.Once(at);
        }

        void AllTabs(Point at)
        {
            ShowTabs();
            var m = new Popup();
            foreach (var x in tabs)
            {
                var t = x;
                string s = Title(t);
                m.Add(s.Length > 60 ? s.Substring(0, 60) + "…" : s, t == tab ? "right" : "search", () => ToTab(t));
            }
            m.Once(at);
        }

        /// <summary>The menu under the name of the program.</summary>
        void MainMenu(Point at)
        {
            var m = new Popup();
            m.Add("Nastavitve…", "gear", () => AskSettings());
            m.Add("Nastavitve strežnika…", "open", ServerSettings).Enabled = server != null;
            m.Line();
            m.Add("O programu", "info", About);
            m.Once(at);
        }

        /// <summary>They are on the page of the server, for the browser.</summary>
        void ServerSettings()
        {
            try { using (Process.Start(new ProcessStartInfo(server.Page + "/#nastavitve") { UseShellExecute = true })) { } left.Text = "Odpiram brskalnik …"; }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception || e is FileNotFoundException) { Question.Tell(this, "Brskalnika ne morem odpreti", server.Page, "Odpri ga sam in vpiši ta naslov."); }
        }

        async void About()
        {
            string on = "Strežnik: ni povezave";
            if (server != null)
                try { await server.Change(CancellationToken.None); on = "Strežnik: različica " + server.Version + " (" + memory["streznik"] + ")"; }
                catch (Exception) { }                          // the window says elsewhere that the server is away
            if (IsDisposed) return;
            using (var d = new AboutDialog(on)) d.Ask(this);
            box.Focus();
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
            else if (k == Keys.F10) { if (!held) row.OpenMain(); }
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
            list.Sorted = sort;
            list.Down = down;
            foreach (ColumnHeader h in list.Columns) { var k = (Column)h.Tag; h.Text = k.Title + (k != sort ? "" : down ? "  ▼" : "  ▲"); }
        }

        readonly Dictionary<Column, int> wanted = new Dictionary<Column, int>();     // how wide the person wants them; in a narrow window some are narrower
        bool fitting;
        static int LeastName { get { return Ui.Px(150); } }     // so that a drawing number can always be read

        /// <summary>In a narrow window first the folder and then the name give room, so that size and date stay in sight. In a wide one they are as before.</summary>
        void Fit()
        {
            if (fitting || list.Pulling || list.Columns.Count == 0 || !Visible || WindowState == FormWindowState.Minimized) return;
            int over = -list.ClientSize.Width;
            foreach (ColumnHeader h in list.Columns) over += wanted[(Column)h.Tag];
            fitting = true;
            foreach (string code in new[] { "mapa", "ime" })
                foreach (ColumnHeader h in list.Columns)
                {
                    var k = (Column)h.Tag;
                    if (k.Code != code) continue;
                    int w = Math.Min(wanted[k], Math.Max(wanted[k] - Math.Max(0, over), Ui.Px(code == "ime" ? 190 : 70)));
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
            return string.Join(",", l.ConvertAll(h => ((Column)h.Tag).Code + ":" + (int)Math.Round((wanted.ContainsKey((Column)h.Tag) ? wanted[(Column)h.Tag] : h.Width) / Ui.Factor)));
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
                if (order.Contains(k)) list.Columns.Add(new ColumnHeader { Text = k.Title, Tag = k, Width = (int)((wide.ContainsKey(k) ? wide[k] : k.Width) * Ui.Factor), TextAlign = k.Right ? HorizontalAlignment.Right : HorizontalAlignment.Left });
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
                var i = Popup.Add(items, k.Title, null, () => Toggle(k, shown));
                i.Checked = shown;
                i.Enabled = k != Columns[0];
            }
            items.Add(new ToolStripSeparator());
            Popup.Add(items, "Najboljše ujemanje najprej", null, () => SortBy(null)).Checked = sort == null;
            Popup.Add(items, "Ponastavi stolpce", "again", () => { SetColumns(""); memory["stolpci"] = GetColumns(); });
        }

        void Toggle(Column k, bool shown)
        {
            var l = new List<string>(GetColumns().Split(','));
            if (shown) l.RemoveAll(x => x.StartsWith(k.Code + ":")); else l.Add(k.Code);
            SetColumns(string.Join(",", l));
            memory["stolpci"] = GetColumns();
        }

        // ---- hidden files ---------------------------------------------------------------------------------------------

        /// <summary>The ending of the chosen files, if all have the same one and it may be hidden from the menu.</summary>
        string EndingOfChosen()
        {
            string x = null;
            foreach (var f in AllChosen())
            {
                string y = Hiding.Of(f);
                if (y == null || x != null && x != y) return null;
                x = y;
            }
            return x != null && Hiding.Endings(hidden).Contains(x) ? null : x;          // it is hidden already and only shown for now
        }

        void HideChosen()
        {
            string x = EndingOfChosen();
            if (x == null) return;
            var l = new List<string>(hidden) { "." + x };
            Hide(l);
            Search(true);
        }

        void Hide(List<string> l)
        {
            hidden = l;
            memory["skrij"] = Hiding.Write(l);
            foreach (var t in tabs) { t.Answer = null; t.Everything = false; }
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
            Question.Tell(this, "Tega ne morem odpreti", "", "Strežnik ne ve, kako se ta mapa odpre na tvojem računalniku. Skrbnik jo vpiše v nastavitvah strežnika (klikni sokola levo zgoraj).");
            return false;
        }

        void Open()
        {
            var all = AllChosen();
            if (all.Count > 5 && !Question.Yes(this, "Izbranih je " + N(all.Count) + ". Res odprem vse?", "", "")) return;
            foreach (var f in all) { if (!CanOpen(f)) return; OpenOne(f); }
        }

        void OpenOne(Found f)
        {
            if (!f.IsFolder && Programs.Contains(Path.GetExtension(f.Name)) && !Question.Yes(this, "To je program, ne dokument. Ga res zaženem?", f.Name, "")) return;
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
                    if (!(f.IsFolder ? Directory.Exists(f.Full) : File.Exists(f.Full))) bad = "Preveri, ali imaš dostop do te mape v Raziskovalcu. Če je datoteka pravkar izbrisana ali premaknjena, išči še enkrat.";
                    else Process.Start(what);
                }
                catch (Win32Exception e)
                {
                    if (e.NativeErrorCode == 1155) { try { Process.Start("rundll32.exe", "shell32.dll,OpenAs_RunDLL " + f.Full); } catch (Win32Exception) { } }    // no program for this kind: Windows asks which
                    else if (e.NativeErrorCode != 1223) bad = e.Message;       // 1223: the person said no
                }
                try { BeginInvoke((Action)(() => { left.Text = bad == null ? "Odprto: " + f.Name : "Ni odprto: " + f.Name; if (bad != null) Question.Tell(this, "Tega ne morem odpreti", f.Full, bad); })); }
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
                    good = Question.Yes(this, "Strežnik pravi, da je mapa »" + s.Key + "« zdaj tukaj:", s.Value, "Prej je bila tukaj: " + old + "\nJe to prav?");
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

        void AskSettings()
        {
            using (var d = new SettingsDialog(memory["streznik"], hidden))
            {
                if (d.Ask(this) == DialogResult.OK)
                {
                    bool other = Hiding.Write(d.Hidden) != Hiding.Write(hidden);
                    if (other) Hide(d.Hidden);
                    if (server == null || d.Address != memory["streznik"]) { memory["streznik"] = d.Address; Connect(d.Address); }
                    else if (other) Search(true);
                }
                else if (server == null) note.Say("Kje je strežnik?\nV nastavitvah vpiši ime strežnika, na katerem teče SOKOL.", "gear", false, true);
            }
            box.Focus();
        }
    }
}
