using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace ITGmaniaLauncher.Services;

public sealed record UpdateProgress(int Percent, string Message, bool IsIndeterminate = false);

public sealed class UpdateService
{
    private static readonly HttpClient DownloadClient = CreateDownloadClient();

    private static HttpClient CreateDownloadClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ITGmania-Launcher/1.0");
        return client;
    }

    public static bool IsItgmaniaRunning()
    {
        return Process.GetProcessesByName("ITGmania").Length > 0;
    }

    /// <summary>
    /// Installs or updates official ITGmania, fetches upstream Simply Love + our extensions,
    /// applies overlays & 5 surgical hooks in staging, and atomically swaps Themes/Simply Love.
    /// </summary>
    public async Task<string> InstallUpdatesAsync(
        VersionStatus status,
        IProgress<UpdateProgress> progress,
        CancellationToken ct = default)
    {
        if (IsItgmaniaRunning())
            throw new InvalidOperationException("ITGmania is currently running. Please close ITGmania before installing updates.");

        var tempStaging = Path.Combine(Path.GetTempPath(), "ITGmaniaLauncher_Staging");
        Directory.CreateDirectory(tempStaging);

        var targetItgRoot = status.ItgRoot;

        // 1. Install or upgrade official ITGmania Engine first (if missing or outdated)
        if (status.EngineUpdateAvailable)
        {
            var dlUrl = !status.IsEngineInstalled ? status.EngineFreshInstallerUrl : status.EngineInstallerUrl;
            var fileName = !status.IsEngineInstalled ? status.EngineFreshInstallerName : status.EngineInstallerName;

            if (string.IsNullOrWhiteSpace(dlUrl))
                throw new InvalidOperationException("No Windows installer asset found for the latest ITGmania release.");

            if (string.IsNullOrWhiteSpace(fileName))
                fileName = $"ITGmania-{status.LatestEngineVersion}-Windows.exe";

            var installerPath = Path.Combine(tempStaging, fileName);
            var actionLabel = !status.IsEngineInstalled ? "Downloading ITGmania" : "Downloading ITGmania update";
            progress.Report(new UpdateProgress(5, $"{actionLabel} {status.LatestEngineVersion}..."));
            await DownloadFileWithProgressAsync(dlUrl, installerPath, 5, 45, $"{actionLabel} {status.LatestEngineVersion}", progress, ct);

            progress.Report(new UpdateProgress(48, "Running official ITGmania installer (complete setup to continue)...", IsIndeterminate: true));
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = installerPath,
                UseShellExecute = true,
            }) ?? throw new InvalidOperationException("Failed to start the ITGmania installer.");

            await proc.WaitForExitAsync(ct);

            try { File.Delete(installerPath); } catch { }

            targetItgRoot = PathsConfig.ResolveItgRoot();
            if (!PathsConfig.HasItgmaniaExe(targetItgRoot))
            {
                throw new InvalidOperationException(
                    "ITGmania installation was not detected after the installer closed. " +
                    "If you cancelled setup, click the install button again when ready.");
            }
            PathsConfig.SaveItgRoot(targetItgRoot);
        }

        // 2. Fetch upstream Simply Love + our extensions, patch cleanly in staging, and swap atomically
        if ((status.ThemeOrExtensionsUpdateAvailable || status.EngineUpdateAvailable)
            && !string.IsNullOrWhiteSpace(status.LatestUpstreamThemeSha)
            && !string.IsNullOrWhiteSpace(status.LatestExtensionsSha))
        {
            if (!PathsConfig.HasItgmaniaExe(targetItgRoot))
                throw new InvalidOperationException($"ITGmania was not found at '{targetItgRoot}'. Install ITGmania first.");

            var stagingRoot = Path.Combine(targetItgRoot, "Data", "_staging");
            Directory.CreateDirectory(stagingRoot);

            var runId = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var upZipPath = Path.Combine(stagingRoot, $"simplylove_{status.ShortLatestUpstreamSha}.zip");
            var extZipPath = Path.Combine(stagingRoot, $"extensions_{status.ShortLatestExtSha}.zip");
            var upExtractDir = Path.Combine(stagingRoot, $"up_extract_{runId}");
            var extExtractDir = Path.Combine(stagingRoot, $"ext_extract_{runId}");
            var stagedTheme = Path.Combine(stagingRoot, $"theme_stage_{runId}");
            var prevThemeBackup = Path.Combine(stagingRoot, $"theme_prev_{runId}");

            try
            {
                var upStart = status.EngineUpdateAvailable ? 52 : 10;
                var upEnd = status.EngineUpdateAvailable ? 72 : 55;
                var upUrl = $"https://github.com/{PathsConfig.UpstreamThemeRepo}/archive/{status.LatestUpstreamThemeSha}.zip";
                progress.Report(new UpdateProgress(upStart, $"Downloading upstream Simply Love ({status.ShortLatestUpstreamSha})..."));
                await DownloadFileWithProgressAsync(upUrl, upZipPath, upStart, upEnd, "Downloading upstream Simply Love", progress, ct);

                var extStart = upEnd + 2;
                var extEnd = status.EngineUpdateAvailable ? 84 : 78;
                var extUrl = $"https://github.com/{PathsConfig.ExtensionsRepo}/archive/{status.LatestExtensionsSha}.zip";
                progress.Report(new UpdateProgress(extStart, $"Downloading extensions & companion ({status.ShortLatestExtSha})..."));
                await DownloadFileWithProgressAsync(extUrl, extZipPath, extStart, extEnd, "Downloading extensions", progress, ct);

                progress.Report(new UpdateProgress(86, "Extracting packages..."));
                SafeExtractZip(upZipPath, upExtractDir);
                SafeExtractZip(extZipPath, extExtractDir);

                var upRoot = LocateArchiveRoot(upExtractDir);
                var extRoot = LocateArchiveRoot(extExtractDir);

                if (!File.Exists(Path.Combine(upRoot, "ThemeInfo.ini")))
                    throw new InvalidOperationException("Downloaded Simply Love archive is missing ThemeInfo.ini.");

                var overlaySrc = Path.Combine(extRoot, "theme-overlay");
                if (!Directory.Exists(overlaySrc))
                    throw new InvalidOperationException("Downloaded extensions archive is missing theme-overlay/.");

                // Assemble upstream Simply Love into staging
                progress.Report(new UpdateProgress(90, "Applying overlays & theme hooks..."));
                Directory.CreateDirectory(stagedTheme);
                foreach (var dir in Directory.GetDirectories(upRoot))
                {
                    var name = Path.GetFileName(dir);
                    if (PathsConfig.ExcludeUpstreamDirs.Contains(name)) continue;
                    CopyDirectory(dir, Path.Combine(stagedTheme, name));
                }
                foreach (var file in Directory.GetFiles(upRoot))
                {
                    var name = Path.GetFileName(file);
                    if (PathsConfig.ExcludeUpstreamFiles.Contains(name)) continue;
                    File.Copy(file, Path.Combine(stagedTheme, name), overwrite: true);
                }

                // Drop standalone Lua overlays on top of staged Simply Love
                CopyDirectory(overlaySrc, stagedTheme);

                // Apply the 5 surgical hooks in staging BEFORE touching live Themes/Simply Love
                var patchResult = ThemePatcher.ApplyAll(stagedTheme);
                if (!patchResult.Success)
                {
                    throw new InvalidOperationException(
                        "Failed to patch upstream Simply Love cleanly (existing installation preserved):\n" +
                        string.Join("\n", patchResult.Errors));
                }

                // Atomic swap Themes/Simply Love with rollback protection
                progress.Report(new UpdateProgress(94, "Installing patched Simply Love theme..."));
                var themeDest = Path.Combine(targetItgRoot, "Themes", "Simply Love");
                Directory.CreateDirectory(Path.Combine(targetItgRoot, "Themes"));
                var movedOld = false;
                try
                {
                    if (Directory.Exists(themeDest))
                    {
                        Directory.Move(themeDest, prevThemeBackup);
                        movedOld = true;
                    }
                    Directory.Move(stagedTheme, themeDest);
                }
                catch
                {
                    if (movedOld && Directory.Exists(prevThemeBackup) && !Directory.Exists(themeDest))
                    {
                        try { Directory.Move(prevThemeBackup, themeDest); } catch { }
                    }
                    throw;
                }

                if (Directory.Exists(prevThemeBackup))
                {
                    try { Directory.Delete(prevThemeBackup, recursive: true); } catch { }
                }

                // Update companion Data scripts without touching daily_rotation_state.json or launcher_state.json
                progress.Report(new UpdateProgress(97, "Installing companion scripts..."));
                var compData = Path.Combine(extRoot, "companion", "Data");
                var dataDest = Path.Combine(targetItgRoot, "Data");
                Directory.CreateDirectory(dataDest);
                if (Directory.Exists(compData))
                {
                    foreach (var file in Directory.GetFiles(compData))
                    {
                        File.Copy(file, Path.Combine(dataDest, Path.GetFileName(file)), overwrite: true);
                    }
                }

                WriteUpdatedState(targetItgRoot, status);
                PathsConfig.SaveItgRoot(targetItgRoot);
                progress.Report(new UpdateProgress(100, "Installation complete!"));
            }
            finally
            {
                try { if (File.Exists(upZipPath)) File.Delete(upZipPath); } catch { }
                try { if (File.Exists(extZipPath)) File.Delete(extZipPath); } catch { }
                try { if (Directory.Exists(upExtractDir)) Directory.Delete(upExtractDir, recursive: true); } catch { }
                try { if (Directory.Exists(extExtractDir)) Directory.Delete(extExtractDir, recursive: true); } catch { }
                try { if (Directory.Exists(stagedTheme)) Directory.Delete(stagedTheme, recursive: true); } catch { }
            }
        }

        return targetItgRoot;
    }

    private static async Task DownloadFileWithProgressAsync(
        string url,
        string destinationPath,
        int startPct,
        int endPct,
        string label,
        IProgress<UpdateProgress> progress,
        CancellationToken ct)
    {
        using var resp = await DownloadClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();

        var totalBytes = resp.Content.Headers.ContentLength ?? -1L;
        await using var input = await resp.Content.ReadAsStreamAsync(ct);
        await using var output = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true);

        var buffer = new byte[65536];
        long readTotal = 0;
        int read;
        var lastReport = DateTime.UtcNow;

        while ((read = await input.ReadAsync(buffer, ct)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), ct);
            readTotal += read;

            if ((DateTime.UtcNow - lastReport).TotalMilliseconds >= 120)
            {
                lastReport = DateTime.UtcNow;
                if (totalBytes > 0)
                {
                    var frac = (double)readTotal / totalBytes;
                    var pct = startPct + (int)Math.Round(frac * (endPct - startPct));
                    var mbDone = readTotal / (1024.0 * 1024.0);
                    var mbTotal = totalBytes / (1024.0 * 1024.0);
                    progress.Report(new UpdateProgress(pct, $"{label}... {mbDone:F1} / {mbTotal:F1} MB"));
                }
                else
                {
                    var mbDone = readTotal / (1024.0 * 1024.0);
                    progress.Report(new UpdateProgress(startPct, $"{label}... {mbDone:F1} MB", IsIndeterminate: true));
                }
            }
        }
    }

    private static void SafeExtractZip(string zipPath, string destDir)
    {
        Directory.CreateDirectory(destDir);
        var fullDest = Path.GetFullPath(destDir);
        if (!fullDest.EndsWith(Path.DirectorySeparatorChar))
            fullDest += Path.DirectorySeparatorChar;

        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.FullName)) continue;
            var targetPath = Path.GetFullPath(Path.Combine(destDir, entry.FullName));
            if (!targetPath.StartsWith(fullDest, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Unsafe archive path: {entry.FullName}");

            if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
            {
                Directory.CreateDirectory(targetPath);
            }
            else
            {
                var dir = Path.GetDirectoryName(targetPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                entry.ExtractToFile(targetPath, overwrite: true);
            }
        }
    }

    private static string LocateArchiveRoot(string extractDir)
    {
        var dirs = Directory.GetDirectories(extractDir);
        return dirs.Length == 1 ? dirs[0] : extractDir;
    }

    private static void CopyDirectory(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);
        foreach (var file in Directory.GetFiles(sourceDir))
        {
            File.Copy(file, Path.Combine(destDir, Path.GetFileName(file)), overwrite: true);
        }
        foreach (var dir in Directory.GetDirectories(sourceDir))
        {
            CopyDirectory(dir, Path.Combine(destDir, Path.GetFileName(dir)));
        }
    }

    private static void WriteUpdatedState(string itgRoot, VersionStatus status)
    {
        var statePath = Path.Combine(itgRoot, "Data", PathsConfig.StateFileName);
        var nowIso = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
        var payload = new Dictionary<string, object?>
        {
            ["upstream_theme_sha"] = status.LatestUpstreamThemeSha,
            ["extensions_sha"] = status.LatestExtensionsSha,
            ["last_updated"] = nowIso,
            ["itgmania_latest_version"] = status.LatestEngineVersion,
        };

        var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }) + "\n";
        File.WriteAllText(statePath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }
}
