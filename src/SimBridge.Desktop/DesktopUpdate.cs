using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.Win32;

namespace SimBridge.Desktop;

internal static class DesktopUpdate
{
    private const string Repository = "LasseStiefel/SimBridge";
    private const string UninstallKey =
        @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{17031015-262D-4C96-AE36-415448627837}_is1";
    private const int MaxInstallerBytes = 512 * 1024 * 1024;
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(15),
        MaxResponseContentBufferSize = 1024 * 1024,
    };

    static DesktopUpdate() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("SimBridge-Updater/1");

    internal sealed record Release(Version Version, Uri Installer, string Digest);

    public static async Task<Release?> CheckAsync(CancellationToken token)
    {
        if (!IsInstalled()) return null;
        using var response = await Http.GetAsync($"https://api.github.com/repos/{Repository}/releases/latest", token);
        if (!response.IsSuccessStatusCode) return null;
        using var data = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(token));
        var root = data.RootElement;
        var tag = root.GetProperty("tag_name").GetString();
        if (tag is null || !tag.StartsWith('v') || !Version.TryParse(tag[1..], out var version) ||
            version.Build < 0 || version.Revision >= 0 || tag != $"v{version}" ||
            version <= new Version(typeof(App).Assembly.GetName().Version!.ToString(3))) return null;

        var filename = $"SimBridge-{version}-win-x64-setup.exe";
        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != filename ||
                asset.GetProperty("state").GetString() != "uploaded" ||
                !asset.TryGetProperty("digest", out var value)) continue;
            var digest = value.GetString();
            if (digest is { Length: 71 } && digest.StartsWith("sha256:", StringComparison.Ordinal) &&
                digest[7..].All(Uri.IsHexDigit))
            {
                if (!await Task.Run(() => HasTrustedSignature(Environment.ProcessPath!), token)) return null;
                return new Release(version,
                    new Uri($"https://github.com/{Repository}/releases/download/v{version}/{filename}"), digest[7..]);
            }
        }
        return null;
    }

    public static async Task<string> DownloadAsync(Release release, CancellationToken token)
    {
        var directory = Directory.CreateTempSubdirectory("SimBridge-update-");
        var installer = Path.Combine(directory.FullName, "SimBridge-setup.exe");
        try
        {
            using var response = await Http.GetAsync(release.Installer, HttpCompletionOption.ResponseHeadersRead, token);
            response.EnsureSuccessStatusCode();
            await using (var source = await response.Content.ReadAsStreamAsync(token))
            await using (var target = new FileStream(installer, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
            {
                var buffer = new byte[65536];
                int count;
                while ((count = await source.ReadAsync(buffer, token)) > 0)
                {
                    if (target.Length + count > MaxInstallerBytes) throw new IOException("The update exceeds the allowed size.");
                    await target.WriteAsync(buffer.AsMemory(0, count), token);
                }
            }
            await Task.Run(() => Verify(installer, release.Digest), token);
            return installer;
        }
        catch
        {
            DeleteDownload(installer);
            throw;
        }
    }

    public static void StartInstaller(string installer, Release release)
    {
        // Keep the verified file open for reading until Windows has started the process.
        using var locked = File.OpenRead(installer);
        Verify(installer, release.Digest);
        var start = new ProcessStartInfo(installer) { UseShellExecute = false };
        foreach (var argument in new[] { "/SP-", "/VERYSILENT", "/NORESTART", "/NORESTARTAPPLICATIONS",
            $"/SIMBRIDGEUPDATEPID={Environment.ProcessId}" })
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException("Could not start SimBridge setup.");
    }

    public static void DeleteDownload(string installer)
    {
        try
        {
            File.Delete(installer);
            Directory.Delete(Path.GetDirectoryName(installer)!);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static bool IsInstalled()
    {
        using var user = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
        using var entry = user.OpenSubKey(UninstallKey);
        var location = entry?.GetValue("InstallLocation") as string;
        return Environment.ProcessPath is { } executable && !string.IsNullOrWhiteSpace(location) &&
            Path.Combine(location, "SimBridge.Desktop.exe").Equals(executable, StringComparison.OrdinalIgnoreCase);
    }

    private static void Verify(string installer, string digest)
    {
        using var file = File.OpenRead(installer);
        if (!Convert.ToHexString(SHA256.HashData(file)).Equals(digest, StringComparison.OrdinalIgnoreCase))
            throw new IOException("The update download did not match its SHA-256 checksum.");
        var executable = Environment.ProcessPath!;
        if (!HasTrustedSignature(executable) || !HasTrustedSignature(installer))
            throw new IOException("SimBridge requires a valid Windows signature on the app and update.");
        using var installedSigner = X509Certificate.CreateFromSignedFile(executable);
        using var updateSigner = X509Certificate.CreateFromSignedFile(installer);
        if (!installedSigner.GetCertHash(HashAlgorithmName.SHA256)
            .SequenceEqual(updateSigner.GetCertHash(HashAlgorithmName.SHA256)))
            throw new IOException("The update was signed with a different certificate from this installation.");
    }

    private static bool HasTrustedSignature(string path)
    {
        var info = new TrustFile { Size = (uint)Marshal.SizeOf<TrustFile>(), Path = path };
        var pointer = Marshal.AllocHGlobal(Marshal.SizeOf<TrustFile>());
        Marshal.StructureToPtr(info, pointer, false);
        try
        {
            var data = new TrustData { Size = (uint)Marshal.SizeOf<TrustData>(), UiChoice = 2,
                RevocationChecks = 1, UnionChoice = 1, File = pointer, ProviderFlags = 0x80 };
            var action = new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
            return WinVerifyTrust(new IntPtr(-1), ref action, ref data) == 0;
        }
        finally
        {
            Marshal.DestroyStructure<TrustFile>(pointer);
            Marshal.FreeHGlobal(pointer);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TrustFile
    {
        public uint Size;
        [MarshalAs(UnmanagedType.LPWStr)] public string Path;
        public IntPtr Handle, KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TrustData
    {
        public uint Size;
        public IntPtr PolicyCallback, SipClient;
        public uint UiChoice, RevocationChecks, UnionChoice;
        public IntPtr File;
        public uint StateAction;
        public IntPtr StateData, UrlReference;
        public uint ProviderFlags, UiContext;
        public IntPtr SignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref TrustData data);
}
