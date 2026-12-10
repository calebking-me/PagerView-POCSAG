using System.Globalization;
using System.Text;

namespace PagerScope.Core;

// PagerView-POCSAG: pages as CSV (comma-separated values), for the CSV log and File > Export to CSV.
//
// The format follows RFC 4180, which is what Excel, LibreOffice and most tools read: fields are separated by
// commas, a field that holds a comma, a double quote or a line break is put in double quotes, and a double
// quote inside it is written twice. Each page is one line ending in CR LF.
//
// Page text comes from strangers over the air, and a spreadsheet runs a cell that starts with = + - or @ as a
// formula ("CSV injection"). Such text fields get a ' in front so they are always shown as plain text.
public static class Csv
{
    public static readonly string[] Header =
    {
        "Date", "Time", "MHz", "Channel", "Protocol", "Capcode", "Type", "Label", "Alert", "Damaged", "Message", "Also sent to"
    };

    // One page as a CSV line (without the line ending). frequencyName is the saved name of the channel, if any;
    // alert is e.g. "3 Urgent" (empty when no alert); others are the capcodes grouped on the same row ("+N").
    public static string PageLine(PagerMessage m, string frequencyName, string label, string alert, IEnumerable<string>? others = null)
    {
        return Line(new[]
        {
            m.Time.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            m.Time.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
            m.FrequencyHz > 0 ? (m.FrequencyHz / 1e6).ToString("0.0000", CultureInfo.InvariantCulture) : "",
            Text(frequencyName),
            m.Protocol,
            m.CapcodeText,
            m.Type.ToString(),
            Text(label),
            Text(alert),
            m.HasErrors ? "yes" : "",
            Text(OneLine(m.Text)),
            others == null ? "" : string.Join(" ", others),
        });
    }

    public static string HeaderLine => Line(Header);

    public static string Line(IEnumerable<string> fields)
    {
        return string.Join(",", fields.Select(Quote));
    }

    // Puts a field in double quotes when it needs them.
    public static string Quote(string field)
    {
        if (field.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0)
        {
            return field;
        }
        return "\"" + field.Replace("\"", "\"\"") + "\"";
    }

    // A text field that a spreadsheet would run as a formula gets a ' in front (see the top of this file).
    public static string Text(string field)
    {
        return field.Length > 0 && "=+-@\t\r".IndexOf(field[0]) >= 0 ? "'" + field : field;
    }

    // Line breaks inside a page are kept as <LF>/<CR>; in the CSV they become " | ", as in PagerView's list,
    // so every page stays on one line of the file.
    public static string OneLine(string text)
    {
        var sb = new StringBuilder(text.Replace("<CR><LF>", "<LF>").Replace("<LF>", " | ").Replace("<CR>", " | "));
        sb.Replace('\r', ' ').Replace('\n', ' ');
        return sb.ToString();
    }
}
