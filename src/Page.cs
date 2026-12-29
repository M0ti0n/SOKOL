using System.Reflection;

namespace Sokol;

/// <summary>The page for the browser. Its files are inside the program (src/page, the letters from pc/fonts).</summary>
static class Page
{
    static readonly Dictionary<string, (string Name, string Type)> files = new()
    {
        ["/"] = ("index.html", "text/html; charset=utf-8"),
        ["/sokol.css"] = ("sokol.css", "text/css; charset=utf-8"),
        ["/sokol.js"] = ("sokol.js", "text/javascript; charset=utf-8"),
        ["/nastavitve.js"] = ("nastavitve.js", "text/javascript; charset=utf-8"),
        ["/sokol.png"] = ("sokol.png", "image/png"),
        ["/favicon.ico"] = ("sokol.png", "image/png"),
        ["/licenca.txt"] = ("LICENSE", "text/plain; charset=utf-8"),
        ["/drugi-deli.txt"] = ("THIRD-PARTY-NOTICES.md", "text/plain; charset=utf-8"),
        ["/barlow.ttf"] = ("Barlow-Regular.ttf", "font/ttf"),
        ["/barlow-medium.ttf"] = ("Barlow-Medium.ttf", "font/ttf"),
        ["/barlow-semibold.ttf"] = ("Barlow-SemiBold.ttf", "font/ttf"),
        ["/barlow-condensed.ttf"] = ("BarlowSemiCondensed-SemiBold.ttf", "font/ttf"),
    };
    static readonly Dictionary<string, Web.Out> ready = files.ToDictionary(f => f.Key, f =>
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(f.Value.Name) ?? throw new FileNotFoundException(f.Value.Name);
        var b = new byte[s.Length];
        s.ReadExactly(b);
        return new Web.Out(200, b, f.Value.Type, Page: true);
    });

    /// <summary>null: there is no such page.</summary>
    public static Web.Out? Get(string path)
    {
        if (ready.TryGetValue(path, out var o)) return o;
        if (path != "/ca.crt") return null;
        try { return new(200, File.ReadAllBytes(Places.Ca), "application/x-x509-ca-cert", Page: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }        // there is no https
    }
}
