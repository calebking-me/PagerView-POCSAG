using System.Text;
using PagerScope.Core;

namespace PagerScope.App;

// PagerView-POCSAG: View > Save to CSV log. Each page shown in the lists is added to a daily
// pages-YYYY-MM-DD.csv in the log folder (the same folder as the text log), which Excel, LibreOffice and
// similar programs open directly. The line format is in PagerScope.Core/Csv.cs.
//
// A new file starts with a header line and is UTF-8 with a byte-order mark, so Excel shows accented letters
// correctly. Excel locks a CSV file while it has it open; pages that cannot be written then are kept (up to
// 5,000) and written with the next page once the file is free again.
public sealed class CsvLog
{
    private const int MaxWaiting = 5000;
    private readonly List<(DateTime Day, string Line)> _waiting = new();

    public string Folder { get; set; } = "";

    public string? LastError { get; private set; }

    // Pages kept because the file could not be written (for the status bar).
    public int Waiting => _waiting.Count;

    public static string FileName(DateTime day) => "pages-" + day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) + ".csv";

    public void Write(PagerMessage m, string frequencyName, string label, string alert)
    {
        _waiting.Add((m.Time.Date, Csv.PageLine(m, frequencyName, label, alert)));
        if (_waiting.Count > MaxWaiting)
        {
            _waiting.RemoveRange(0, _waiting.Count - MaxWaiting);
        }
        Flush();
    }

    // Writes the pages that are waiting, oldest first, each to the file of its own day.
    public void Flush()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            while (_waiting.Count > 0)
            {
                DateTime day = _waiting[0].Day;
                int count = _waiting.TakeWhile(w => w.Day == day).Count();
                string path = Path.Combine(Folder, FileName(day));
                bool isNew = !File.Exists(path) || new FileInfo(path).Length == 0;
                var text = new StringBuilder();
                if (isNew)
                {
                    text.Append(Csv.HeaderLine).Append("\r\n");
                }
                for (int i = 0; i < count; i++)
                {
                    text.Append(_waiting[i].Line).Append("\r\n");
                }
                using (var file = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read))
                {
                    byte[] bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text.ToString());
                    if (isNew)
                    {
                        file.Write(Encoding.UTF8.Preamble);
                    }
                    file.Write(bytes);
                }
                _waiting.RemoveRange(0, count);
            }
            LastError = null;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }
    }
}
