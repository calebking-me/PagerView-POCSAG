namespace PagerScope.App;

internal static class Program
{
    public static bool JustUpdated { get; private set; }

    [STAThread]
    private static void Main(string[] args)
    {
        // After a self-update the new copy waits for the old one to close (it frees the dongle and saves settings).
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--wait-pid" && i + 1 < args.Length && int.TryParse(args[i + 1], out int pid))
            {
                try
                {
                    using var old = System.Diagnostics.Process.GetProcessById(pid);
                    old.WaitForExit(20000);
                }
                catch (Exception)
                {
                }
            }
            JustUpdated |= args[i] == "--updated";
        }

        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.ThreadException += (_, e) => LogCrash(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogCrash(e.ExceptionObject as Exception);
        UiFonts.Load(); // PagerView-POCSAG: the bundled fonts, before any window is made

        // Show the splash straight away, then build the main window behind it.
        var splash = new SplashForm();
        splash.Show();
        splash.SetStatus("Loading settings and radios...");
        Application.DoEvents();

        var main = new MainForm();
        main.Shown += (_, _) =>
        {
            splash.Close();
            splash.Dispose();
            main.Activate();
        };
        Application.Run(main);
    }

    // Problems go to Documents\PagerView\errors.txt so they can be sent in.
    private static void LogCrash(Exception? ex)
    {
        try
        {
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PagerView");
            Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder, "errors.txt"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {ex}\r\n\r\n");
        }
        catch (Exception)
        {
        }
    }
}
