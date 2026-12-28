using System.Buffers;

namespace Sokol;

enum Kind : byte { Any, Folder, Cad, Step, Pdf, Picture, Office }

static class Kinds
{
    static readonly Dictionary<string, Kind> Of = new(StringComparer.OrdinalIgnoreCase)
    {
        [".dwg"] = Kind.Cad, [".dxf"] = Kind.Cad, [".step"] = Kind.Step, [".stp"] = Kind.Step, [".pdf"] = Kind.Pdf,
        [".png"] = Kind.Picture, [".jpg"] = Kind.Picture, [".jpeg"] = Kind.Picture, [".tif"] = Kind.Picture, [".tiff"] = Kind.Picture, [".bmp"] = Kind.Picture, [".gif"] = Kind.Picture,
        [".doc"] = Kind.Office, [".docx"] = Kind.Office, [".xls"] = Kind.Office, [".xlsx"] = Kind.Office, [".xlsm"] = Kind.Office, [".ods"] = Kind.Office, [".odt"] = Kind.Office,
        [".csv"] = Kind.Office, [".txt"] = Kind.Office, [".rtf"] = Kind.Office, [".ppt"] = Kind.Office, [".pptx"] = Kind.Office,
    };
    static readonly Dictionary<string, Kind>.AlternateLookup<ReadOnlySpan<char>> Quick = Of.GetAlternateLookup<ReadOnlySpan<char>>();

    public static bool Is(string name, Kind k) => k == Kind.Any || Quick.TryGetValue(Path.GetExtension(name.AsSpan()), out var is_) && is_ == k;

    /// <summary>The names in the agreement (docs/SEARCH.md). null: there is no such kind.</summary>
    public static Kind? Parse(string s) => s switch
    {
        "" or "any" => Kind.Any, "folder" => Kind.Folder, "cad" => Kind.Cad, "step" => Kind.Step, "pdf" => Kind.Pdf, "picture" => Kind.Picture, "office" => Kind.Office, _ => null,
    };
}

/// <summary>Letters as people type them: no difference between big and small, nor between č and c.</summary>
static class Folding
{
    static readonly char[] Table = Make();

    static char[] Make()
    {
        var t = new char[65536];
        for (int c = 0; c < t.Length; c++) t[c] = c is >= 0x300 and < 0x370 ? '\0' : char.ToLowerInvariant((char)c);    // \0: an accent that is a character of its own
        foreach (string s in (string[])["aàáâãäåāăą", "cçćĉċč", "dďđð", "eèéêëēĕėęě", "gĝğġģ", "hĥħ", "iìíîïĩīĭįı", "jĵ", "kķ", "lĺļľŀł", "nñńņň", "oòóôõöøōŏő", "rŕŗř", "sśŝşšș", "tţťŧț", "uùúûüũūŭůűų", "wŵ", "yýÿŷ", "zźżž"])
            foreach (char c in s) { t[c] = s[0]; t[char.ToUpperInvariant(c)] = s[0]; }
        t['İ'] = 'i';
        return t;
    }

    public static int Fold(ReadOnlySpan<char> from, Span<char> to)
    {
        int n = 0;
        foreach (char c in from) { char f = Table[c]; to[n] = f; if (f != 0) n++; }
        return n;
    }

    /// <summary>Only letters and digits: 1606-10-02, 1606.10.02 and 16061002 are the same.</summary>
    public static int Bare(ReadOnlySpan<char> folded, Span<char> to)
    {
        int n = 0;
        foreach (char c in folded) if (char.IsLetterOrDigit(c)) to[n++] = c;
        return n;
    }

    public static string Fold(string s) { Span<char> b = s.Length <= 512 ? stackalloc char[s.Length] : new char[s.Length]; return new(b[..Fold(s, b)]); }
}

/// <summary>What somebody typed: words in any order, "words together", !not-this, and names with * and ?.</summary>
sealed class Query
{
    readonly record struct Word(string Text, string Bare, bool Pattern);

    readonly List<Word> words = [], not = [];
    readonly string whole;
    readonly bool anyBare, path;
    public readonly Kind Kind;
    public readonly uint Full;                                 // a bit for each word

    public bool Empty => words.Count == 0;

    /// <summary>Files with these endings, for example "bak", are only counted.</summary>
    public HashSet<string>.AlternateLookup<ReadOnlySpan<char>>? Hide;

    public bool Hides(string name) => Hide is { } h && Path.GetExtension(name.AsSpan()) is { Length: > 1 } e && h.Contains(e[1..]);

    Query(string text, Kind kind, bool path = false)
    {
        Kind = kind;
        this.path = path;
        foreach (var (t, no) in Split(text))
        {
            string f = Folding.Fold(t);
            if (f.Length == 0) continue;
            Span<char> b = new char[f.Length];
            string bare = new(b[..Folding.Bare(f, b)]);
            bool pattern = f.AsSpan().ContainsAny('*', '?');
            var w = new Word(f, !pattern && bare.Length >= 3 && bare.Any(char.IsAsciiDigit) ? bare : "", pattern);
            if (no) not.Add(w); else if (words.Count < 32) words.Add(w);
        }
        anyBare = words.Concat(not).Any(w => w.Bare.Length > 0);
        Full = words.Count == 32 ? uint.MaxValue : (1u << words.Count) - 1;
        whole = path && words.Count > 0 ? words[^1].Text : string.Join(' ', words.Select(w => w.Text));
    }

    const int Longest = 500;

    /// <summary>
    /// What somebody typed. A whole path, copied from Explorer or a mail, is understood too: the part up to the chosen folder is taken away,
    /// because it is different on every computer (D:\Narocila, N:\, \\server\Narocila), and every part after it is looked for as it is.
    /// </summary>
    public static Query Of(string text, Kind kind, IReadOnlyList<Root> roots)
    {
        string t = text.Trim().Trim('"').Trim();
        if (t.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            t = Uri.UnescapeDataString(t[5..]).Replace('/', '\\');
            string bare = t.TrimStart('\\');
            t = bare.Length > 1 && bare[1] == ':' ? bare : "\\\\" + bare;
        }
        bool net = t.StartsWith("\\\\"), disk = t.Length > 2 && char.IsAsciiLetter(t[0]) && t[1] == ':' && t[2] is '\\' or '/';
        if (!net && !disk || t.Contains('"')) return new(text.Length > Longest ? text[..Longest] : text, kind);
        var parts = t.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        int from = Math.Min(parts.Length, net ? 2 : 1);
        foreach (var r in roots)
            foreach (string known in (string[])[r.Share, r.Path])
            {
                string name = known.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries).LastOrDefault("");
                if (name.Length == 0 || name.EndsWith(':')) continue;
                for (int i = 0; i < parts.Length; i++) if (Folding.Fold(parts[i]) == Folding.Fold(name)) { from = Math.Max(from, i + 1); break; }
            }
        return new(string.Join(' ', parts[from..].Select(p => $"\"{p}\"")), kind, true);
    }

    static IEnumerable<(string, bool)> Split(string s)
    {
        for (int i = 0; i < s.Length;)
        {
            if (IsSpace(s[i])) { i++; continue; }
            bool no = s[i] == '!';
            if (no) i++;
            int from = i;
            if (i < s.Length && s[i] == '"')
            {
                int end = s.IndexOf('"', i + 1);
                if (end < 0) end = s.Length;
                yield return (s[(i + 1)..end], no);
                i = end + 1;
                continue;
            }
            while (i < s.Length && !IsSpace(s[i])) i++;
            yield return (s[from..i], no);
        }
    }

    static bool IsSpace(char c) => char.IsWhiteSpace(c) || c is '\\' or '/';

    /// <summary>
    /// Which words are in this name or in the folders above it. null: it has a word that must not be there.
    /// rank: 0 the name is exactly this, 1 all words are in the name itself, 2 some are only in the folders above.
    /// </summary>
    public uint? Match(string name, uint above, out int rank)
    {
        rank = 2;
        if (words.Count == 0 && not.Count == 0) return 0;
        Span<char> b = name.Length <= 260 ? stackalloc char[520] : new char[name.Length * 2];
        ReadOnlySpan<char> folded = b[..Folding.Fold(name, b)];
        scoped ReadOnlySpan<char> bare = default;
        if (anyBare) bare = b.Slice(name.Length, Folding.Bare(folded, b[name.Length..]));
        foreach (var w in not) if (Has(w, folded, bare)) return null;
        uint here = 0;
        for (int i = 0; i < words.Count; i++) if (Has(words[i], folded, bare)) here |= 1u << i;
        if (here == Full) rank = folded.StartsWith(whole) && (folded.Length == whole.Length || folded.LastIndexOf('.') == whole.Length) ? 0 : 1;
        if (path && folded.SequenceEqual(whole)) rank = 0;     // the last part of the path is this file or folder itself
        return above | here;
    }

    static bool Has(Word w, ReadOnlySpan<char> folded, ReadOnlySpan<char> bare) =>
        w.Pattern ? System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(w.Text, folded, false)
            : folded.IndexOf(w.Text) >= 0 || w.Bare.Length > 0 && bare.IndexOf(w.Bare) >= 0;
}

readonly record struct Hit(Node Dir, string Name, long Size, long Time, int Folder, byte Rank, bool IsDir)
{
    public string Path => IsDir ? Dir.Rel : Dir.Of(Name);
}

enum Order : byte { Best, Name, Path, Type, Size, Time }

/// <summary>Counts all hits and keeps the first ones in the wanted order.</summary>
sealed class Hits(int most, Order order, bool down) : IComparer<Hit>
{
    PriorityQueue<Hit, Hit>? queue;
    public long Found, Hidden, Total, TotalDirs, Version;
    public bool Listing;

    public void Add(Hit h)
    {
        Found++;
        queue ??= new(Comparer<Hit>.Create((a, b) => Compare(b, a)));    // the worst one is on top
        if (queue.Count < most) queue.Enqueue(h, h);
        else if (Compare(h, queue.Peek()) < 0) queue.EnqueueDequeue(h, h);
    }

    public List<Hit> Sorted()
    {
        var l = queue == null ? [] : queue.UnorderedItems.Select(x => x.Element).ToList();
        l.Sort(this);
        return l;
    }

    public int Compare(Hit a, Hit b)
    {
        int c = order switch
        {
            Order.Name => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name),
            Order.Type => a.IsDir != b.IsDir ? (a.IsDir ? -1 : 1) : a.IsDir ? 0 : System.IO.Path.GetExtension(a.Name.AsSpan()).CompareTo(System.IO.Path.GetExtension(b.Name.AsSpan()), StringComparison.OrdinalIgnoreCase),
            Order.Size => a.Size.CompareTo(b.Size),
            Order.Time => a.Time.CompareTo(b.Time),
            Order.Path => a.Folder != b.Folder ? a.Folder.CompareTo(b.Folder) : a.Dir == b.Dir ? 0 : StringComparer.OrdinalIgnoreCase.Compare(a.Dir.RelForSort, b.Dir.RelForSort),
            _ => 0,
        };
        if (c != 0) return down ? -c : c;
        if (a.Rank != b.Rank) return a.Rank.CompareTo(b.Rank);
        if (a.IsDir != b.IsDir) return a.IsDir ? -1 : 1;
        if (a.Time != b.Time) return b.Time.CompareTo(a.Time);                                       // the newest first
        return StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name);
    }
}
