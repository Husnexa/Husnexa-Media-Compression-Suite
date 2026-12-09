using System.Globalization;
using System.Text;

namespace Husnexa.Core;

/// <summary>
/// An FFmpeg command line kept as a list of separate arguments, so no quoting is ever
/// needed when it is handed to the process. <see cref="Preview"/> renders it for humans.
/// </summary>
public sealed class ArgList
{
    private readonly List<string> _items = new();

    public IReadOnlyList<string> Items => _items;

    public ArgList Add(string flag)                 { _items.Add(flag); return this; }
    public ArgList Add(string flag, string value)   { _items.Add(flag); _items.Add(value); return this; }
    public ArgList Add(string flag, int value)      => Add(flag, value.ToString(CultureInfo.InvariantCulture));
    public ArgList AddIf(bool cond, string flag)    => cond ? Add(flag) : this;
    public ArgList AddIf(bool cond, string flag, string value) => cond ? Add(flag, value) : this;

    /// <summary>Splits a user-typed string into arguments; "double quoted" parts stay together.</summary>
    public ArgList AddRaw(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return this;
        var cur = new StringBuilder();
        var quoted = false;
        foreach (var ch in text)
        {
            if (ch == '"') { quoted = !quoted; continue; }
            if (char.IsWhiteSpace(ch) && !quoted)
            {
                if (cur.Length > 0) { _items.Add(cur.ToString()); cur.Clear(); }
                continue;
            }
            cur.Append(ch);
        }
        if (cur.Length > 0) _items.Add(cur.ToString());
        return this;
    }

    public static string Seconds(double s) => s.ToString("0.###", CultureInfo.InvariantCulture);

    public string Preview(string program = "ffmpeg")
    {
        var sb = new StringBuilder(program);
        foreach (var a in _items)
        {
            sb.Append(' ');
            sb.Append(a.Length == 0 || a.IndexOfAny([' ', '\'', ',', '(']) >= 0 ? "\"" + a + "\"" : a);
        }
        return sb.ToString();
    }
}
