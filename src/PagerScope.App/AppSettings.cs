using System.Text.Json;
using PagerScope.Core;

namespace PagerScope.App;

public sealed class AppSettings
{
    public string DeviceName { get; set; } = "";
    public int SampleRate { get; set; } = 48000;
    public bool HideTone { get; set; }
    public bool HideNumeric { get; set; } = true;
    public bool GroupSamePage { get; set; } = true;
    public bool UsageCountAsked { get; set; }
    public bool UsageCountAllowed { get; set; }
    public bool CheckUpdatesAtStart { get; set; } = true;
    public bool AutoStart { get; set; }
    public int SamePageMinutes { get; set; } = 10;
    public string SkippedUpdateVersion { get; set; } = "";
    public bool HideUnreadable { get; set; } = true;
    public bool HideErrors { get; set; }
    public bool HideTests { get; set; } = true;
    public bool DropDuplicates { get; set; } = true;
    public bool AutoScroll { get; set; } = true;
    public bool LogToFile { get; set; } = true;
    public string LogFolder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PagerView");
    public string Filter { get; set; } = "";
    public string FiltersPath { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PagerView", "filters.ini");
    public bool FiltersImportOffered { get; set; }
    public bool BeepOnFavorite { get; set; } = true;
    public bool UseIgnoreRules { get; set; } = true;
    public bool DarkTheme { get; set; } = true;
    public double SplitRatio { get; set; } = 0.65;
    public bool ShowCapcode { get; set; } = true;
    public bool ShowType { get; set; }
    public bool ShowLabel { get; set; }
    public bool ShowScope { get; set; } = true;
    public bool ShowFrequency { get; set; }
    public bool ShowFrequencyName { get; set; }

    // PagerView-POCSAG: display and alert settings (see docs/UI-AND-ALERTS.md).
    public bool WrapMessages { get; set; } = true; // show long pages in full, wrapped, instead of on one line
    public bool CsvLog { get; set; } // also log pages to pages-YYYY-MM-DD.csv
    public DisplayColorSettings DisplayColors { get; set; } = new();
    public List<AlertRule> AlertRules { get; set; } = new();
    public int AlertLevelCount { get; set; } = 3; // 1 to 5
    public List<AlertLevelSettings> AlertLevels { get; set; } = AlertLevelSettings.Defaults(); // always 5; only the first AlertLevelCount are used
    public bool AlertSoundsMuted { get; set; }

    // Radio (RTL-SDR) input.
    public string Source { get; set; } = "sdr"; // "sdr" or "audio"
    public int SdrIndex { get; set; }
    public int SdrSampleRate { get; set; } = 2_400_000;
    public double BandwidthHz { get; set; } = 25_000;
    public double CenterHz { get; set; } = 930_300_000;
    public List<double> Channels { get; set; } = new() { 929_662_500 };
    public double MonitorHz { get; set; } = 929_662_500;
    public int GainTenths { get; set; } = -1; // -1 = automatic
    public bool BiasTee { get; set; }
    public int Ppm { get; set; }
    public float FloorDb { get; set; } = -95;
    public float RangeDb { get; set; } = 50;
    public bool ShowRadio { get; set; } = true;
    public int RadioHeight { get; set; } = 190;
    public List<string> CollapsedGroups { get; set; } = new() { "DISPLAY" };
    public int SpectrumHeight { get; set; } = 80;
    public int SliderWidth { get; set; } = 220;
    public List<SavedFrequency> SavedFrequencies { get; set; } = new();
    public bool NewestFirst { get; set; } = true;
    public Dictionary<string, int> ColumnWidths { get; set; } = new();
    public int[] Window { get; set; } = Array.Empty<int>(); // x, y, width, height
    public bool WindowMaximized { get; set; }

    private static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PagerView", "settings.json");

    public static AppSettings Load()
    {
        MigrateFromPagerScope();
        try
        {
            if (File.Exists(FilePath))
            {
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
            }
        }
        catch (Exception)
        {
            // A damaged settings file falls back to defaults.
        }
        return new AppSettings();
    }

    // The program was called PagerScope up to version 0.2: bring its settings and rules across once.
    private static void MigrateFromPagerScope()
    {
        try
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string oldDir = Path.Combine(appData, "PagerScope");
            string newDir = Path.Combine(appData, "PagerView");
            if (File.Exists(FilePath) || !Directory.Exists(oldDir))
            {
                return;
            }
            Directory.CreateDirectory(newDir);
            string oldFilters = Path.Combine(oldDir, "filters.ini");
            if (File.Exists(oldFilters))
            {
                File.Copy(oldFilters, Path.Combine(newDir, "filters.ini"), overwrite: false);
            }
            string oldSettings = Path.Combine(oldDir, "settings.json");
            if (File.Exists(oldSettings))
            {
                // Old default locations point at the new folders; anything the user chose is kept.
                string json = File.ReadAllText(oldSettings)
                    .Replace(JsonEncodedText.Encode(oldFilters).ToString(), JsonEncodedText.Encode(Path.Combine(newDir, "filters.ini")).ToString())
                    .Replace(JsonEncodedText.Encode(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PagerScope")).ToString(),
                             JsonEncodedText.Encode(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PagerView")).ToString());
                File.WriteAllText(FilePath, json);
            }
        }
        catch (Exception)
        {
            // Starting fresh is fine if the old files cannot be read.
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception)
        {
            // Settings are a convenience; failing to save them must not stop the program.
        }
    }
}

public sealed class SavedFrequency
{
    public double Hz { get; set; }
    public string Name { get; set; } = "";

    public override string ToString() => (Hz / 1e6).ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture) + (Name.Length > 0 ? "  " + Name : "");
}
