using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using PagerScope.Core;

namespace PagerScope.App;

// Portable self-update from GitHub Releases. Nothing is installed in Windows: the files in the
// folder PagerView runs from are swapped for the new ones. Running files can be renamed on
// Windows, so each old file becomes <name>.old, the new file goes in its place, and the new
// PagerView deletes the .old files once it has started. If anything fails, the .old files are
// put back and the old version keeps running.
public static class Updater
{
    // PagerView-POCSAG: updates come from this fork's own releases. Upstream PagerView is "YYC-CDN/PagerView";
    // pointed there, "Update now" would replace this build with one that has no POCSAG.
    public const string Repo = "calebking-me/PagerView-POCSAG";
    public const string ReleasesPage = "https://github.com/" + Repo + "/releases";

    public static string AppFolder => AppContext.BaseDirectory;
    private static string WorkFolder => Path.Combine(Path.GetTempPath(), "PagerView-update");

    private static HttpClient NewClient(TimeSpan timeout)
    {
        var http = new HttpClient { Timeout = timeout };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("PagerView/" + Branding.Version);
        return http;
    }

    // Asks GitHub for the latest release. Sends nothing about the user. Null when there is none.
    public static async Task<ReleaseInfo?> GetLatestAsync()
    {
        using HttpClient http = NewClient(TimeSpan.FromSeconds(15));
        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repo}/releases/latest");
        req.Headers.Accept.ParseAdd("application/vnd.github+json");
        using HttpResponseMessage resp = await http.SendAsync(req).ConfigureAwait(false);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
        resp.EnsureSuccessStatusCode();
        return ReleaseInfo.Parse(await resp.Content.ReadAsStringAsync().ConfigureAwait(false));
    }

    public static bool CanWriteAppFolder()
    {
        try
        {
            string probe = Path.Combine(AppFolder, $".write-test-{Environment.ProcessId}");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static async Task<string> DownloadAsync(ReleaseInfo r, IProgress<(long done, long total)> progress, CancellationToken ct)
    {
        Directory.CreateDirectory(WorkFolder);
        string zip = Path.Combine(WorkFolder, string.IsNullOrEmpty(r.ZipName) ? $"PagerView-{r.VersionText}.zip" : r.ZipName);
        using HttpClient http = NewClient(TimeSpan.FromMinutes(30));
        using HttpResponseMessage resp = await http.GetAsync(r.ZipUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        long total = resp.Content.Headers.ContentLength ?? r.ZipSize;
        await using (Stream src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
        await using (var dst = new FileStream(zip, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, true))
        {
            var buf = new byte[1 << 16];
            long done = 0;
            int n;
            while ((n = await src.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                done += n;
                progress.Report((done, total));
            }
        }
        if (r.ZipSize > 0 && new FileInfo(zip).Length != r.ZipSize)
        {
            throw new IOException("The download was incomplete. Please try again.");
        }
        return zip;
    }

    // Unpacks the zip and swaps the files. Returns the path of the new PagerView.exe.
    public static string Install(string zipPath, string newVersion)
    {
        string staging = Path.Combine(WorkFolder, "new-" + newVersion);
        if (Directory.Exists(staging))
        {
            Directory.Delete(staging, true);
        }
        ZipFile.ExtractToDirectory(zipPath, staging);
        string? root = Directory.EnumerateFiles(staging, "PagerView.exe", SearchOption.AllDirectories)
            .OrderBy(p => p.Length).Select(Path.GetDirectoryName).FirstOrDefault();
        if (root == null || !File.Exists(Path.Combine(root, "PagerView.dll")))
        {
            throw new InvalidDataException("The downloaded zip does not contain PagerView.");
        }

        string app = AppFolder;
        var moved = new List<string>();   // destination files renamed to .old
        var placed = new List<string>();  // new files copied in
        try
        {
            foreach (string src in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, src);
                string dst = Path.Combine(app, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                if (File.Exists(dst))
                {
                    File.Move(dst, dst + ".old", true);
                    moved.Add(dst);
                }
                File.Copy(src, dst, false);
                placed.Add(dst);
            }
        }
        catch (Exception)
        {
            foreach (string f in placed)
            {
                try { File.Delete(f); } catch (Exception) { }
            }
            foreach (string f in moved)
            {
                try { File.Move(f + ".old", f, true); } catch (Exception) { }
            }
            throw;
        }
        try { Directory.Delete(staging, true); } catch (Exception) { }
        return Path.Combine(app, "PagerView.exe");
    }

    // Called by the new version at start: removes the old files the update left behind.
    public static void CleanUpAfterUpdate()
    {
        try
        {
            foreach (string old in Directory.EnumerateFiles(AppFolder, "*.old", SearchOption.AllDirectories))
            {
                string current = old.Substring(0, old.Length - 4);
                if (File.Exists(current))
                {
                    try { File.Delete(old); } catch (Exception) { }
                }
            }
            if (Directory.Exists(WorkFolder))
            {
                Directory.Delete(WorkFolder, true);
            }
        }
        catch (Exception)
        {
        }
    }

    public static void Restart(string exe)
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = AppFolder };
        psi.ArgumentList.Add("--wait-pid");
        psi.ArgumentList.Add(Environment.ProcessId.ToString());
        psi.ArgumentList.Add("--updated");
        Process.Start(psi);
    }

    public static void OpenPage(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(string.IsNullOrEmpty(url) ? ReleasesPage : url) { UseShellExecute = true });
        }
        catch (Exception)
        {
        }
    }
}
