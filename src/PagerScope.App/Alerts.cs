using System.Runtime.InteropServices;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace PagerScope.App;

// PagerView-POCSAG: what each alert level does. The rules that decide a page's level are in
// PagerScope.Core/AlertRules.cs; the editor is AlertsForm. Up to five levels exist; the user picks how many
// are in use (three by default) and what each one does. Stored in settings.json.
public sealed class AlertLevelSettings
{
    public const string SoundNone = "none";
    public const string SoundWindows = "windows";
    public const string SoundTone = "tone";
    public const string SoundFile = "file";

    public string Name { get; set; } = "";

    // How the page's row looks in the lists. Colours are "#RRGGBB"; empty = unchanged.
    public bool Bold { get; set; }
    public string TextColor { get; set; } = "";
    public string Highlight { get; set; } = "";

    // Flash PagerView's taskbar button until PagerView is brought to the front.
    public bool FlashTaskbar { get; set; }

    // Show the alert window (flashes, stays on top until dismissed).
    public bool PopUp { get; set; }

    public string Sound { get; set; } = SoundNone;

    // For Sound = windows: Asterisk, Beep, Exclamation, Hand or Question (the sounds set in Windows).
    public string WindowsSound { get; set; } = "Exclamation";

    // For Sound = tone: beeps of ToneMs milliseconds with equal gaps; with a second tone the beeps alternate
    // between the two (a classic two-tone pager alert).
    public int ToneHz { get; set; } = 1000;
    public int ToneHz2 { get; set; }
    public int ToneMs { get; set; } = 150;
    public int ToneBeeps { get; set; } = 3;

    // For Sound = file: an MP3 or WAV file.
    public string SoundFilePath { get; set; } = "";

    // 0-100, for tones and sound files.
    public int Volume { get; set; } = 80;

    public AlertLevelSettings Clone() => (AlertLevelSettings)MemberwiseClone();

    // Level 1 only makes the text bold; each level above adds more, up to level 5.
    public static List<AlertLevelSettings> Defaults() => new()
    {
        new() { Name = "Notice", Bold = true },
        new() { Name = "Alert", Bold = true, TextColor = "#E8A838", FlashTaskbar = true, Sound = SoundTone, ToneHz = 880, ToneMs = 120, ToneBeeps = 2, Volume = 70 },
        new() { Name = "Urgent", Bold = true, Highlight = "#B4441C", FlashTaskbar = true, PopUp = true, Sound = SoundTone, ToneHz = 1050, ToneMs = 160, ToneBeeps = 4, Volume = 85 },
        new() { Name = "Critical", Bold = true, Highlight = "#B91C1C", FlashTaskbar = true, PopUp = true, Sound = SoundTone, ToneHz = 960, ToneHz2 = 1440, ToneMs = 220, ToneBeeps = 6, Volume = 90 },
        new() { Name = "Emergency", Bold = true, Highlight = "#9D174D", FlashTaskbar = true, PopUp = true, Sound = SoundTone, ToneHz = 1440, ToneHz2 = 960, ToneMs = 300, ToneBeeps = 10, Volume = 100 },
    };

    public static readonly string[] WindowsSounds = { "Asterisk", "Beep", "Exclamation", "Hand", "Question" };
}

// Plays alert sounds through the default Windows sound output (NAudio, already used for the sound-card input).
// One sound at a time: a new alert of the same or a higher level replaces the one playing, a lower one does
// not interrupt it. Errors (no sound device, unreadable file) are kept in LastError for the status bar.
internal static class AlertSounds
{
    private const int Rate = 44100;
    private static WaveOutEvent? _output;
    private static IDisposable? _source;
    private static int _playingLevel;

    public static string? LastError { get; private set; }

    public static bool IsPlaying => _output != null;

    public static void Play(AlertLevelSettings s, int level)
    {
        if (IsPlaying && level < _playingLevel)
        {
            return;
        }
        Stop();
        LastError = null;
        try
        {
            switch (s.Sound)
            {
                case AlertLevelSettings.SoundWindows:
                    PlayWindowsSound(s.WindowsSound);
                    break;
                case AlertLevelSettings.SoundTone:
                    Start(new ArraySampleProvider(Tones(s), WaveFormat.CreateIeeeFloatWaveFormat(Rate, 1)), null, s.Volume, level);
                    break;
                case AlertLevelSettings.SoundFile:
                    PlayFile(s.SoundFilePath, s.Volume, level);
                    break;
            }
        }
        catch (Exception ex)
        {
            Stop();
            LastError = ex.Message;
        }
    }

    public static void Stop()
    {
        WaveOutEvent? output = _output;
        IDisposable? source = _source;
        _output = null;
        _source = null;
        _playingLevel = 0;
        try
        {
            output?.Stop();
            output?.Dispose();
        }
        catch (Exception)
        {
        }
        source?.Dispose();
    }

    private static void PlayWindowsSound(string name)
    {
        var sound = name switch
        {
            "Asterisk" => System.Media.SystemSounds.Asterisk,
            "Beep" => System.Media.SystemSounds.Beep,
            "Hand" => System.Media.SystemSounds.Hand,
            "Question" => System.Media.SystemSounds.Question,
            _ => System.Media.SystemSounds.Exclamation,
        };
        sound.Play();
    }

    private static void PlayFile(string path, int volume, int level)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            throw new FileNotFoundException("The alert sound file was not found: " + path);
        }
        WaveStream reader = path.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase)
            ? new Mp3FileReaderBase(path, wf => new AcmMp3FrameDecompressor(wf))
            : new WaveFileReader(path);
        try
        {
            Start(reader.ToSampleProvider(), reader, volume, level);
        }
        catch (Exception)
        {
            reader.Dispose();
            throw;
        }
    }

    private static void Start(ISampleProvider samples, IDisposable? source, int volume, int level)
    {
        var output = new WaveOutEvent();
        output.Init(new SampleToWaveProvider(new VolumeSampleProvider(samples) { Volume = Math.Clamp(volume, 0, 100) / 100f }));
        output.PlaybackStopped += (_, _) =>
        {
            if (ReferenceEquals(_output, output))
            {
                Stop();
            }
        };
        _output = output;
        _source = source;
        _playingLevel = level;
        output.Play();
    }

    // The beeps as samples, with 5 ms fades so they do not click.
    public static float[] Tones(AlertLevelSettings s)
    {
        int beeps = Math.Clamp(s.ToneBeeps, 1, 20);
        int beepLen = Rate * Math.Clamp(s.ToneMs, 30, 2000) / 1000;
        int gap = Math.Max(Rate * 60 / 1000, beepLen);
        int fade = Rate * 5 / 1000;
        var buf = new float[beeps * (beepLen + gap)];
        for (int b = 0; b < beeps; b++)
        {
            int hz = b % 2 == 1 && s.ToneHz2 > 0 ? s.ToneHz2 : s.ToneHz;
            double w = 2 * Math.PI * Math.Clamp(hz, 100, 5000) / Rate;
            int start = b * (beepLen + gap);
            for (int i = 0; i < beepLen; i++)
            {
                double env = Math.Min(1.0, Math.Min(i, beepLen - 1 - i) / (double)fade);
                buf[start + i] = (float)(0.6 * env * Math.Sin(w * i));
            }
        }
        return buf;
    }

    private sealed class ArraySampleProvider : ISampleProvider
    {
        private readonly float[] _data;
        private int _pos;

        public ArraySampleProvider(float[] data, WaveFormat format)
        {
            _data = data;
            WaveFormat = format;
        }

        public WaveFormat WaveFormat { get; }

        public int Read(float[] buffer, int offset, int count)
        {
            int n = Math.Min(count, _data.Length - _pos);
            Array.Copy(_data, _pos, buffer, offset, n);
            _pos += n;
            return n;
        }
    }
}

// Flashes a window's taskbar button (and title bar) until the window is brought to the front.
internal static class WindowFlash
{
    [StructLayout(LayoutKind.Sequential)]
    private struct FlashInfo
    {
        public uint Size;
        public IntPtr Window;
        public uint Flags;
        public uint Count;
        public uint Timeout;
    }

    [DllImport("user32.dll")]
    private static extern bool FlashWindowEx(ref FlashInfo info);

    private const uint FlashAll = 3;
    private const uint FlashUntilForeground = 12;

    // times = 0: until PagerView is brought to the front (nothing happens if it is in front already).
    // times > 0: that many flashes even when it is in front (for the Test buttons).
    public static void Flash(Form form, int times = 0)
    {
        if (!form.IsHandleCreated || (times == 0 && Form.ActiveForm == form))
        {
            return;
        }
        try
        {
            var info = new FlashInfo
            {
                Size = (uint)Marshal.SizeOf<FlashInfo>(),
                Window = form.Handle,
                Flags = times > 0 ? FlashAll : FlashAll | FlashUntilForeground,
                Count = (uint)Math.Max(0, times),
            };
            FlashWindowEx(ref info);
        }
        catch (Exception)
        {
        }
    }
}
