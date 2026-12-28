namespace Sokol;

/// <summary>Which names belong on the list (docs/PLAN.md, "Which files").</summary>
static class Rules
{
    /// <summary>File names on Windows are the same when only the case differs.</summary>
    public static readonly StringComparer Names = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    static readonly HashSet<string> Cad = new(StringComparer.OrdinalIgnoreCase) { ".dwg", ".dxf", ".step", ".stp" };
    static readonly HashSet<string> Paper = new(StringComparer.OrdinalIgnoreCase) { ".pdf", ".png", ".jpg", ".jpeg", ".tif", ".tiff" };

    /// <summary>A drawing: CAD files anywhere, "paper" only inside a folder such as RISBE.</summary>
    public static bool Wanted(string name, bool inside)
    {
        string ext = Path.GetExtension(name);
        return Cad.Contains(ext) || inside && Paper.Contains(ext);
    }

    public static bool LeftOut(ReadOnlySpan<char> name) =>
        name.Length == 0 || name[0] is '~' or '.'
        || name.Equals("$RECYCLE.BIN", StringComparison.OrdinalIgnoreCase)
        || name.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase)
        || !OperatingSystem.IsWindows() && name.Equals("lost+found", StringComparison.Ordinal);

    /// <summary>NTFS allows names that are not valid Unicode. They cannot be sent as JSON. On Linux .NET puts U+FFFD in their place, and with that name nobody could open the file.</summary>
    public static bool IsText(ReadOnlySpan<char> name)
    {
        if (!OperatingSystem.IsWindows() && name.Contains('\uFFFD')) return false;
        for (int i = 0; i < name.Length; i++)
        {
            if (!char.IsSurrogate(name[i])) continue;
            if (!char.IsHighSurrogate(name[i]) || i + 1 == name.Length || !char.IsLowSurrogate(name[i + 1])) return false;
            i++;
        }
        return true;
    }
}
