using System.Globalization;
using System.Text.RegularExpressions;

namespace PagerScope.Core;

// PagerView-POCSAG: keyword and capcode alerts.
//
// An alert rule watches for a keyword or phrase in the page text, or for pages sent to one or more capcodes,
// and has a level (1 = mildest). What each level does (bold text, colours, sound, window flash, pop-up) is
// set in the app; this file only decides which rule, if any, a page sets off. Unlike favorites and ignore
// rules (Filters.cs), where the first matching rule decides, every alert rule is checked and the highest
// level wins, so the order of the rules does not matter.
public enum AlertMatchKind
{
    Text = 0,
    Capcode = 1
}

public sealed class AlertRule
{
    public bool Enabled { get; set; } = true;

    public AlertMatchKind Kind { get; set; } = AlertMatchKind.Text;

    // Text rules: the keyword or phrase. Capcode rules: one or more capcodes separated by commas or spaces,
    // each of which may use '?' for any digit, as in favorite rules (12????? = every capcode starting with 12).
    public string Pattern { get; set; } = "";

    // Text rules only: match upper and lower case exactly ("Fire" does not match "FIRE").
    public bool MatchCase { get; set; }

    // Text rules only: the keyword must not be part of a longer word ("CPR" does not match "CPRS").
    public bool WholeWord { get; set; }

    public int Level { get; set; } = 1;

    // Optional note, shown with the alert (for example "Station 4").
    public string Label { get; set; } = "";

    public int Hits { get; set; }

    public DateTime? LastHit { get; set; }

    // What the rule looks for, for the alert window and the page window, e.g. keyword "CHEST PAIN".
    public string Describe()
    {
        string what = Kind == AlertMatchKind.Capcode ? $"capcode {Pattern.Trim()}" : $"keyword \"{Pattern.Trim()}\"";
        return Label.Trim().Length > 0 ? $"{Label.Trim()} ({what})" : what;
    }

    public bool Matches(PagerMessage m)
    {
        if (!Enabled || Pattern.Trim().Length == 0)
        {
            return false;
        }
        return Kind == AlertMatchKind.Capcode ? CapcodeListMatches(Pattern, m.Capcode) : TextMatches(Pattern, m.Text, MatchCase, WholeWord);
    }

    // Capcodes separated by commas, semicolons or spaces; any one of them matching is enough.
    public static bool CapcodeListMatches(string patterns, long capcode)
    {
        foreach (string p in SplitCapcodes(patterns))
        {
            if (FilterRule.CapcodeMatches(p, capcode))
            {
                return true;
            }
        }
        return false;
    }

    public static IEnumerable<string> SplitCapcodes(string patterns)
    {
        return patterns.Split(new[] { ',', ';', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
    }

    // True when every entry of a capcode rule is digits and '?' only (what the alert editor checks before saving).
    public static bool IsValidCapcodeList(string patterns)
    {
        var parts = SplitCapcodes(patterns).ToList();
        return parts.Count > 0 && parts.All(p => p.Length <= 10 && p.All(c => char.IsDigit(c) || c == '?'));
    }

    // The keyword or phrase anywhere in the page. Line breaks in the page (kept as <LF>/<CR>) and runs of spaces
    // count as one space, in the page and in the keyword, so a phrase still matches when the page wraps a line.
    public static bool TextMatches(string keyword, string pageText, bool matchCase, bool wholeWord)
    {
        string key = Normalise(keyword).Trim();
        if (key.Length == 0)
        {
            return false;
        }
        string page = Normalise(pageText);
        StringComparison how = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        for (int at = page.IndexOf(key, how); at >= 0; at = page.IndexOf(key, at + 1, how))
        {
            if (!wholeWord || IsWholeWord(page, at, key.Length))
            {
                return true;
            }
        }
        return false;
    }

    // A whole word has no letter or digit right before or right after it. A keyword that itself starts or ends
    // with punctuation (for example "#100") only needs the letter-or-digit side to be checked.
    private static bool IsWholeWord(string page, int at, int length)
    {
        bool startOk = at == 0 || !char.IsLetterOrDigit(page[at - 1]) || !char.IsLetterOrDigit(page[at]);
        int end = at + length;
        bool endOk = end >= page.Length || !char.IsLetterOrDigit(page[end]) || !char.IsLetterOrDigit(page[end - 1]);
        return startOk && endOk;
    }

    private static readonly Regex Spaces = new(@"[ \t ]+", RegexOptions.Compiled);

    private static string Normalise(string text)
    {
        return Spaces.Replace(text.Replace("<CR><LF>", " ").Replace("<LF>", " ").Replace("<CR>", " "), " ");
    }
}

public static class AlertRules
{
    // The rule with the highest level that the page sets off, or null. Levels above maxLevel (the number of
    // levels the user has switched on) count as maxLevel. Every matching rule gets a hit, so the editor's
    // hit counts show which rules fire; when two rules have the same level, the first one in the list wins.
    public static AlertRule? Evaluate(IReadOnlyList<AlertRule> rules, PagerMessage m, int maxLevel)
    {
        AlertRule? best = null;
        foreach (AlertRule r in rules)
        {
            if (!r.Matches(m))
            {
                continue;
            }
            if (r.Hits < int.MaxValue)
            {
                r.Hits++;
            }
            r.LastHit = m.Time;
            if (best == null || EffectiveLevel(r, maxLevel) > EffectiveLevel(best, maxLevel))
            {
                best = r;
            }
        }
        return best;
    }

    public static int EffectiveLevel(AlertRule r, int maxLevel)
    {
        return Math.Clamp(r.Level, 1, Math.Max(1, maxLevel));
    }

    // Shown in the rules list, e.g. "12" or "" for none.
    public static string HitsText(AlertRule r)
    {
        return r.Hits > 0 ? r.Hits.ToString(CultureInfo.InvariantCulture) : "";
    }
}
