using System.Security.Cryptography;
using HubWarden.Core.Network;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Presentation.Updates;

/// <summary>
/// S-07: checks GitHub for a newer HubWarden and downloads its installer, verified before it can be run.
/// Network only when the user clicks "Check now" (client rule: no automatic check, nothing goes out unless asked).
/// </summary>
public sealed class AppUpdateService(HttpClient http, string folder)
{
    public static string DefaultFolder => Path.Join(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HubWarden");

    private const long MaxInstallerBytes = 300L * 1024 * 1024;

    public static HttpClient CreateHttpClient()
    {
        var client = new HttpClient(NetworkPolicy.CreateHandler()) { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("HubWarden"); // Generic: no version, no machine data.
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public async Task<AvailableUpdate?> CheckAsync(Version current, CancellationToken cancellationToken)
    {
        var json = await http.GetStringAsync(AppUpdate.ReleasesApi, cancellationToken).ConfigureAwait(false);
        return AppUpdate.PickNewest(json, current);
    }

    /// <summary>
    /// Downloads the installer to %LOCALAPPDATA%\HubWarden\Updates and checks its SHA-256 against the digest GitHub
    /// published for it. A file that does not match is deleted and an exception is thrown.
    /// </summary>
    public async Task<string> DownloadAsync(AvailableUpdate update, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(update);
        var dir = Path.Join(folder, "Updates");
        Directory.CreateDirectory(dir);
        var path = Path.Join(dir, update.InstallerName);
        var partial = path + ".download";

        using (var response = await http.GetAsync(update.InstallerUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
        {
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength;
            if (total > MaxInstallerBytes)
            {
                throw new InvalidDataException(T("The installer is larger than expected."));
            }

            await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using var target = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[81920];
            long read = 0;
            int n;
            while ((n = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                read += n;
                if (read > MaxInstallerBytes)
                {
                    throw new InvalidDataException(T("The installer is larger than expected."));
                }

                sha.AppendData(buffer, 0, n);
                await target.WriteAsync(buffer.AsMemory(0, n), cancellationToken).ConfigureAwait(false);
                if (total > 0)
                {
                    progress?.Report((double)read / total.Value);
                }
            }

            var actual = Convert.ToHexStringLower(sha.GetHashAndReset());
            if (!string.Equals(actual, update.InstallerSha256, StringComparison.Ordinal))
            {
                await target.DisposeAsync().ConfigureAwait(false);
                File.Delete(partial);
                throw new InvalidDataException(T("The downloaded installer does not match the checksum published on GitHub. It was deleted."));
            }
        }

        File.Move(partial, path, overwrite: true);
        return path;
    }

    /// <summary>Checks a downloaded installer again right before it is run (it could have changed on disk).</summary>
    public static async Task<bool> IsIntactAsync(string path, string expectedSha256, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return string.Equals(Convert.ToHexStringLower(hash), expectedSha256, StringComparison.Ordinal);
    }
}
