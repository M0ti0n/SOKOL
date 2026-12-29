using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Sokol.Pc
{
    /// <summary>A file or a folder that was found.</summary>
    sealed class Found
    {
        public string Root, Name, Folder, Full;                // Root: the short name of the chosen folder. Full is empty when the server does not know how this computer opens it
        public bool IsFolder;
        public long Size;
        public DateTime Time;
    }

    sealed class Answer
    {
        public List<Found> Items = new List<Found>();
        public long Count, Hidden, Files, Change;
        public bool Listing;
        public Dictionary<string, string> Shares = new Dictionary<string, string>();
    }

    /// <summary>Questions to SOKOL on the server (docs/SEARCH.md).</summary>
    sealed class Server : IDisposable
    {
        const int Port = 8098, Secure = 8446;
        readonly HttpClient http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(6) };
        readonly string address;

        /// <summary>The same address in the browser.</summary>
        public string Page { get { return address; } }

        public Server(string typed)
        {
            bool s = typed.StartsWith("https://");
            string t = s ? typed.Substring(8) : typed;
            address = (s ? "https://" : "http://") + (t.LastIndexOf(':') > t.LastIndexOf(']') ? t : t + ":" + (s ? Secure : Port));
        }

        /// <summary>A name or a number of the server, with or without the port. null: this cannot be one.</summary>
        public static string Clean(string typed)
        {
            var m = Regex.Match(typed.Trim(), @"^(https?://)?([^/\\]*)", RegexOptions.IgnoreCase);
            string s = m.Groups[2].Value.Trim();
            Uri u;
            return Regex.IsMatch(s, @"^(\[[0-9a-fA-F:.]+\]|[^\s/\\:@?#\[\]]+)(:\d{1,5})?$") && Uri.TryCreate("http://" + s, UriKind.Absolute, out u) ? (m.Groups[1].Value.Equals("https://", StringComparison.OrdinalIgnoreCase) ? "https://" : "") + s : null;
        }

        async Task<Dictionary<string, object>> Ask(string path, object body, CancellationToken stop)
        {
            var json = new JavaScriptSerializer { MaxJsonLength = 50000000 };
            using (var c = new StringContent(json.Serialize(body), Encoding.UTF8, "application/json"))
            using (var a = await http.PostAsync(address + path, c, stop).ConfigureAwait(false))
            {
                if (!a.IsSuccessStatusCode) throw new HttpRequestException("HTTP " + (int)a.StatusCode);
                string text = await a.Content.ReadAsStringAsync().ConfigureAwait(false);
                var d = json.DeserializeObject(text) as Dictionary<string, object>;
                if (d == null || !d.ContainsKey("change")) throw new FormatException();
                return d;
            }
        }

        public string Version { get; private set; }

        public async Task<long> Change(CancellationToken stop)
        {
            var d = await Ask("/api/state", new Dictionary<string, object>(), stop).ConfigureAwait(false);
            object v;
            Version = d.TryGetValue("version", out v) ? v as string : "?";
            return Convert.ToInt64(d["change"]);
        }

        public async Task<Answer> Search(string words, string kind, string sort, bool down, List<string> hide, CancellationToken stop)
        {
            var d = await Ask("/api/search", new Dictionary<string, object> { { "q", words }, { "kind", kind }, { "sort", sort }, { "desc", down }, { "limit", 1000 }, { "hide", hide } }, stop).ConfigureAwait(false);
            var r = new Answer { Count = Convert.ToInt64(d["found"]), Files = Convert.ToInt64(d["files"]), Change = Convert.ToInt64(d["change"]), Listing = (bool)d["listing"] };
            var names = new List<string>();
            foreach (Dictionary<string, object> f in (object[])d["folders"]) { names.Add((string)f["name"]); r.Shares[(string)f["name"]] = GoodShare((string)f["share"]) ? (string)f["share"] : ""; }
            foreach (Dictionary<string, object> i in (object[])d["items"])
            {
                string p = ((string)i["p"]).Replace('/', '\\'), root = names[(int)i["f"]], share = r.Shares[root];
                if (("\\" + p + "\\").Contains("\\..\\")) continue;
                int cut = p.LastIndexOf('\\');
                string above = cut < 0 ? "" : p.Substring(0, cut);
                string start = share.Length > 0 ? share.TrimEnd('\\') : root;
                object size, time;
                var x = new Found { Root = root, Name = p.Substring(cut + 1), Folder = above.Length > 0 ? start + "\\" + above : share.Length == 3 ? share : start, Full = share.Length > 0 ? start + "\\" + p : "", IsFolder = i.ContainsKey("d") };
                if (i.TryGetValue("s", out size)) x.Size = Convert.ToInt64(size);
                if (i.TryGetValue("t", out time)) x.Time = DateTime.Parse((string)time, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal).ToLocalTime();
                r.Items.Add(x);
            }
            object hidden;
            if (d.TryGetValue("hidden", out hidden)) r.Hidden = Convert.ToInt64(hidden);
            else                                               // a server before version 0.3 sends them all
            {
                r.Hidden = r.Items.RemoveAll(x => !x.IsFolder && hide.Contains(Path.GetExtension(x.Name).TrimStart('.').ToLowerInvariant()));
                r.Count -= r.Hidden;
            }
            return r;
        }

        /// <summary>\\server\folder or N:\, and nothing that Windows would understand as something else.</summary>
        static bool GoodShare(string s) { return Regex.IsMatch(s, "^(\\\\\\\\[^\\\\/:*?\"<>|.][^\\\\/:*?\"<>|]*\\\\[^\\\\/:*?\"<>|]+(\\\\[^\\\\/:*?\"<>|]+)*|[A-Za-z]:\\\\([^\\\\/:*?\"<>|]+\\\\?)*)$"); }

        public void Dispose() { http.Dispose(); }
    }

    /// <summary>What the window remembers, in the person's own profile.</summary>
    sealed class Memory
    {
        static readonly string File = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Sokol", "iskanje.txt");
        readonly Dictionary<string, string> values = new Dictionary<string, string>();

        public Memory()
        {
            try
            {
                foreach (string l in System.IO.File.ReadAllLines(File)) { int i = l.IndexOf('='); if (i > 0) values[l.Substring(0, i)] = l.Substring(i + 1); }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public string this[string name]
        {
            get { string v; return values.TryGetValue(name, out v) ? v : ""; }
            set
            {
                if (this[name] == value) return;
                values[name] = value;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(File));
                    var l = new List<string>();
                    foreach (var x in values) l.Add(x.Key + "=" + x.Value);
                    System.IO.File.WriteAllLines(File, l);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
