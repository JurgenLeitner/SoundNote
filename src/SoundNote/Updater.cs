using System.Diagnostics;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace SoundNote;

/// <summary>
/// Manual update check. Runs only when the user clicks "Check for updates" in the tray menu:
/// there are no background checks and nothing is installed without the user choosing to.
/// </summary>
internal static class Updater
{
    private const string Repo = "JurgenLeitner/SoundNote";
    private const string LatestReleaseApi = $"https://api.github.com/repos/{Repo}/releases/latest";
    public const string ReleasesPage = $"https://github.com/{Repo}/releases";

    public static Version CurrentVersion =>
        Assembly.GetExecutingAssembly().GetName().Version is { } v ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : new Version(0, 0, 0);

    public sealed record ReleaseInfo(Version Version, string Tag, string AssetName, string DownloadUrl, string PageUrl);

    private static HttpClient NewClient(TimeSpan timeout)
    {
        var http = new HttpClient { Timeout = timeout };
        // GitHub's API requires a User-Agent. Nothing identifying is sent.
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"SoundNote/{CurrentVersion}");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return http;
    }

    /// <summary>Gets the latest published release, or throws with a readable message.</summary>
    public static async Task<ReleaseInfo> GetLatestAsync()
    {
        using var http = NewClient(TimeSpan.FromSeconds(15));
        using var doc = JsonDocument.Parse(await http.GetStringAsync(LatestReleaseApi));
        var root = doc.RootElement;
        var tag = root.GetProperty("tag_name").GetString() ?? "";
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var version))
            throw new InvalidOperationException($"Unexpected release version \"{tag}\".");
        var page = root.TryGetProperty("html_url", out var h) ? h.GetString() ?? ReleasesPage : ReleasesPage;
        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            var name = asset.GetProperty("name").GetString() ?? "";
            if (name.StartsWith("SoundNote-Setup", StringComparison.OrdinalIgnoreCase)
                && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                return new ReleaseInfo(version, tag, name, asset.GetProperty("browser_download_url").GetString()!, page);
        }
        throw new InvalidOperationException($"Release {tag} has no installer attached.");
    }

    /// <summary>Downloads the installer to the user's Downloads folder and returns its path.</summary>
    public static async Task<string> DownloadAsync(ReleaseInfo release)
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        if (!Directory.Exists(dir)) dir = Path.GetTempPath();
        var target = Path.Combine(dir, Path.GetFileName(release.AssetName));
        var partial = target + ".part";
        using var http = NewClient(TimeSpan.FromMinutes(10));
        using (var resp = await http.GetAsync(release.DownloadUrl, HttpCompletionOption.ResponseHeadersRead))
        {
            resp.EnsureSuccessStatusCode();
            await using var src = await resp.Content.ReadAsStreamAsync();
            await using var dst = File.Create(partial);
            await src.CopyToAsync(dst);
        }
        File.Move(partial, target, overwrite: true);
        return target;
    }

    /// <summary>
    /// Checks the downloaded file's Authenticode signature: the file must be intact and signed with
    /// the same certificate as this running copy of Sound Note. (The certificate is self-signed, so
    /// Windows reports an untrusted root; that is expected and accepted, a tampered file is not.)
    /// </summary>
    public static (bool ok, string reason) VerifySignature(string file)
    {
        int hr = WinVerify(file);
        const int CERT_E_UNTRUSTEDROOT = unchecked((int)0x800B0109);
        const int CERT_E_CHAINING = unchecked((int)0x800B010A);
        if (hr != 0 && hr != CERT_E_UNTRUSTEDROOT && hr != CERT_E_CHAINING)
            return (false, $"The file's signature is missing or invalid (0x{hr:X8}).");

        string? Thumb(string path)
        {
            try
            {
#pragma warning disable SYSLIB0057
                using var c = new X509Certificate2(X509Certificate.CreateFromSignedFile(path));
#pragma warning restore SYSLIB0057
                return c.Thumbprint;
            }
            catch { return null; }
        }

        var theirs = Thumb(file);
        if (theirs == null) return (false, "The file isn't signed.");
        var mine = Thumb(Environment.ProcessPath!);
        if (mine == null) return (true, "This copy of Sound Note isn't signed, so the publisher couldn't be compared.");
        return mine.Equals(theirs, StringComparison.OrdinalIgnoreCase)
            ? (true, "Signed by the same publisher as this version.")
            : (false, "The file is signed by a different publisher than this version.");
    }

    public static void RunInstaller(string path) =>
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });

    public static void ShowInFolder(string path) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });

    public static void OpenUrl(string url) =>
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    // ---- WinVerifyTrust --------------------------------------------------------------

    private static int WinVerify(string file)
    {
        var fileInfo = new WINTRUST_FILE_INFO
        {
            cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(),
            pcwszFilePath = file,
        };
        IntPtr pFile = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
        Marshal.StructureToPtr(fileInfo, pFile, false);
        var data = new WINTRUST_DATA
        {
            cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
            dwUIChoice = 2,            // WTD_UI_NONE
            fdwRevocationChecks = 0,   // WTD_REVOKE_NONE
            dwUnionChoice = 1,         // WTD_CHOICE_FILE
            pFile = pFile,
            dwStateAction = 1,         // WTD_STATEACTION_VERIFY
            dwProvFlags = 0x1000,      // WTD_CACHE_ONLY_URL_RETRIEVAL (no network)
        };
        var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
        try
        {
            return WinVerifyTrust(new IntPtr(-1), ref action, ref data);
        }
        finally
        {
            data.dwStateAction = 2; // WTD_STATEACTION_CLOSE
            WinVerifyTrust(new IntPtr(-1), ref action, ref data);
            Marshal.DestroyStructure<WINTRUST_FILE_INFO>(pFile);
            Marshal.FreeHGlobal(pFile);
        }
    }

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
    private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, ref WINTRUST_DATA data);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_FILE_INFO
    {
        public uint cbStruct;
        [MarshalAs(UnmanagedType.LPWStr)] public string pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINTRUST_DATA
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }
}
