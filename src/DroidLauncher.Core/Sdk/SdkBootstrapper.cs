using System.IO.Compression;
using System.Security.Cryptography;
using DroidLauncher.Core.Errors;
using DroidLauncher.Core.Logging;

namespace DroidLauncher.Core.Sdk;

/// <summary>Progress report: 0..1 fraction (or null if unknown) plus a status text.</summary>
public readonly record struct OperationProgress(double? Fraction, string Status);

/// <summary>
/// Installs the very first SDK component, the Command-line Tools (which contain sdkmanager),
/// into an empty SDK folder. This is a chicken-and-egg step: once sdkmanager exists,
/// it installs everything else (platform-tools, emulator, system images).
///
///   1. read Google's package index → newest stable Windows zip + its SHA-1
///   2. download from dl.google.com, hashing while downloading
///   3. refuse the file if the hash doesn't match
///   4. extract to &lt;sdk&gt;\cmdline-tools\latest   (the layout sdkmanager expects)
/// </summary>
public sealed class SdkBootstrapper
{
    private readonly HttpClient _http;
    private readonly AppLog _log;

    public SdkBootstrapper(HttpClient http, AppLog log)
    {
        _http = http;
        _log = log;
    }

    public async Task InstallCmdlineToolsAsync(string sdkRoot, IProgress<OperationProgress> progress, CancellationToken ct)
    {
        progress.Report(new(null, "Reading Google's package index…"));
        _log.Info($"Fetching {RepositoryParser.IndexUrl}");
        var xml = await _http.GetStringAsync(RepositoryParser.IndexUrl, ct);
        var archive = RepositoryParser.FindLatestCmdlineToolsForWindows(xml)
            ?? throw new DroidLauncherException("Google's package index didn't list Command-line Tools for Windows. Try again later.",
                "No cmdline-tools windows archive in repository2-3.xml");
        _log.Info($"Latest Command-line Tools: {archive.Revision} → {archive.Url} ({archive.Size / 1_048_576} MB, sha1 {archive.Sha1})");

        var tempDir = Path.Combine(Path.GetTempPath(), "DroidLauncher", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var zipPath = Path.Combine(tempDir, Path.GetFileName(new Uri(archive.Url).LocalPath));
            await DownloadVerifiedAsync(archive, zipPath, progress, ct);

            progress.Report(new(null, "Extracting…"));
            var extractDir = Path.Combine(tempDir, "x");
            await Task.Run(() => ZipFile.ExtractToDirectory(zipPath, extractDir), ct);

            // The zip contains a top folder "cmdline-tools" with bin\ and lib\ inside.
            var toolsDir = Directory.EnumerateDirectories(extractDir, "*", SearchOption.AllDirectories)
                .Prepend(extractDir)
                .FirstOrDefault(d => File.Exists(Path.Combine(d, "bin", "sdkmanager.bat")))
                ?? throw new DroidLauncherException("The downloaded Command-line Tools archive had an unexpected layout.",
                    "sdkmanager.bat not found in extracted archive");

            var target = Path.Combine(sdkRoot, "cmdline-tools", "latest");
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (Directory.Exists(target))
            {
                // A broken previous install: keep it aside instead of deleting it.
                var aside = $"{target}.old-{DateTime.Now:yyyyMMddHHmmss}";
                _log.Warn($"Moving existing {target} to {aside}");
                Directory.Move(target, aside);
            }
            MoveDirectory(toolsDir, target);
            _log.Info($"Command-line Tools installed to {target}");
            progress.Report(new(1, "Command-line Tools installed."));
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { /* temp cleanup is best-effort */ }
        }
    }

    private async Task DownloadVerifiedAsync(CmdlineToolsArchive archive, string destination,
        IProgress<OperationProgress> progress, CancellationToken ct)
    {
        using var response = await _http.GetAsync(archive.Url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength ?? archive.Size;

        // SHA-1 is what Google publishes in the index; we compute it while streaming, so no second pass.
        using var sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        await using var input = await response.Content.ReadAsStreamAsync(ct);
        await using (var output = File.Create(destination))
        {
            var buffer = new byte[81920];
            long done = 0;
            int read;
            var lastReport = DateTime.MinValue;
            while ((read = await input.ReadAsync(buffer, ct)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read), ct);
                sha1.AppendData(buffer, 0, read);
                done += read;
                if ((DateTime.UtcNow - lastReport).TotalMilliseconds > 150)
                {
                    lastReport = DateTime.UtcNow;
                    progress.Report(new((double)done / total, $"Downloading Command-line Tools… {done / 1_048_576} / {total / 1_048_576} MB"));
                }
            }
        }

        var actual = Convert.ToHexStringLower(sha1.GetHashAndReset());
        if (!actual.Equals(archive.Sha1, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(destination);
            throw new CryptographicException($"SHA-1 mismatch for {archive.Url}: expected {archive.Sha1}, got {actual}");
        }
        _log.Info("Download verified (SHA-1 matches Google's index).");
    }

    /// <summary>Directory.Move fails across drives (temp on C:, SDK on D:), so fall back to copy+delete.</summary>
    private static void MoveDirectory(string source, string target)
    {
        try
        {
            Directory.Move(source, target);
        }
        catch (IOException)
        {
            Directory.CreateDirectory(target);
            foreach (var dir in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(dir.Replace(source, target));
            foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
                File.Copy(file, file.Replace(source, target), overwrite: true);
            Directory.Delete(source, recursive: true);
        }
    }
}
