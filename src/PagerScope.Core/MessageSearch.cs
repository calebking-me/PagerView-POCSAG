using System.Text;

namespace PagerScope.Core;

// PagerView-POCSAG: the search box above the message lists.
//
// A page matches when every word typed appears somewhere in its text, its capcode (or one of the capcodes
// grouped on its row), or its favorite label, in any order and not case sensitive. Words in double quotes are
// searched for together as a phrase: "chest pain" finds CHEST PAIN but not PAIN IN CHEST.
public static class MessageSearch
{
    public static IReadOnlyList<string> Words(string query)
    {
        var words = new List<string>();
        var current = new StringBuilder();
        bool quoted = false;
        foreach (char c in query)
        {
            if (c == '"')
            {
                quoted = !quoted;
                Flush();
            }
            else if (char.IsWhiteSpace(c) && !quoted)
            {
                Flush();
            }
            else
            {
                current.Append(char.IsWhiteSpace(c) ? ' ' : c);
            }
        }
        Flush();
        return words;

        void Flush()
        {
            string w = current.ToString().Trim();
            if (w.Length > 0)
            {
                words.Add(w);
            }
            current.Clear();
        }
    }

    public static bool Matches(IReadOnlyList<string> words, PagerMessage m, string label, IEnumerable<string>? otherCapcodes = null)
    {
        if (words.Count == 0)
        {
            return true;
        }
        string text = Flatten(m.Text);
        foreach (string w in words)
        {
            bool found = text.Contains(Flatten(w), StringComparison.OrdinalIgnoreCase)
                || m.CapcodeText.Contains(w, StringComparison.Ordinal)
                || label.Contains(w, StringComparison.OrdinalIgnoreCase)
                || (otherCapcodes?.Any(c => c.Contains(w, StringComparison.Ordinal)) ?? false);
            if (!found)
            {
                return false;
            }
        }
        return true;
    }

    // Line breaks (kept as <LF>/<CR> in the page) and runs of spaces count as one space.
    private static string Flatten(string text)
    {
        string t = text.Replace("<CR><LF>", " ").Replace("<LF>", " ").Replace("<CR>", " ");
        var sb = new StringBuilder(t.Length);
        bool space = false;
        foreach (char c in t)
        {
            bool ws = char.IsWhiteSpace(c);
            if (ws && space)
            {
                continue;
            }
            sb.Append(ws ? ' ' : c);
            space = ws;
        }
        return sb.ToString();
    }
}
