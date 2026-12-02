using System.Diagnostics;
using System.IO.Hashing;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using SPTarkov.Common.Models.Logging;
using SPTarkov.Server.Core.Exceptions.Database;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Utils;
using Path = System.IO.Path;

namespace SPTarkov.Server.Helpers;

public sealed class DatabaseImporter(
    ISptLogger<DatabaseImporter> logger,
    ServerLocalisationService serverLocalisationService,
    ImporterUtil importerUtil
)
{
    private const string SptDataPath = "./SPT_Data/";
    private const string ManifestPath = SptDataPath + "checks.dat";
    private const int MaxReportedMissingFiles = 10;
    private const int HashBufferSize = 1 << 16;

    /// <summary>
    ///     Check every shipped file exists and every database file matches the shipped manifest
    /// </summary>
    /// <exception cref="ValidationErrorException">A file is missing, modified or not part of the manifest</exception>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void VerifyShippedFiles()
    {
        Dictionary<string, string> expectedHashes;
        try
        {
            expectedHashes = ReadManifest();
        }
        catch (Exception ex)
        {
            throw new ValidationErrorException(serverLocalisationService.GetText("validation_error_exception", ManifestPath), ex);
        }

        VerifyFilesExist(expectedHashes);
        VerifyDatabaseHashes(expectedHashes);
    }

    // The JIT will not inline this with a catch block inside. The caller catches for it
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Dictionary<string, string> ReadManifest()
    {
        using var document = JsonDocument.Parse(Convert.FromBase64String(File.ReadAllText(ManifestPath, Encoding.ASCII)));

        var hashes = new Dictionary<string, string>();
        foreach (var entry in document.RootElement.EnumerateArray())
        {
            hashes.Add(entry.GetProperty("Path").GetString()!, entry.GetProperty("Hash").GetString()!);
        }

        return hashes;
    }

    /// <summary>
    /// Check every file the manifest lists is still on disk, a deleted file is never read so hash verification alone misses it
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void VerifyFilesExist(Dictionary<string, string> expectedHashes)
    {
        var missing = new List<string>();
        foreach (var path in expectedHashes.Keys)
        {
            if (!File.Exists(Path.Combine(SptDataPath, path)))
            {
                missing.Add(path);
            }
        }

        if (missing.Count == 0)
        {
            return;
        }

        foreach (var file in missing.Take(MaxReportedMissingFiles))
        {
            logger.Error(serverLocalisationService.GetText("validation_error_missing_file", file));
        }

        if (missing.Count > MaxReportedMissingFiles)
        {
            logger.Error(
                serverLocalisationService.GetText("validation_error_missing_file_overflow", missing.Count - MaxReportedMissingFiles)
            );
        }

        throw new ValidationErrorException(serverLocalisationService.GetText("validation_error_missing_files", missing.Count));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void VerifyDatabaseHashes(Dictionary<string, string> expectedHashes)
    {
        foreach (var file in Directory.EnumerateFiles($"{SptDataPath}database", "*.json", SearchOption.AllDirectories))
        {
            var hasher = new XxHash3();
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, HashBufferSize))
            {
                hasher.Append(stream);
            }

            var relativePath = Path.GetRelativePath(SptDataPath, file).Replace('\\', '/');
            if (
                !expectedHashes.TryGetValue(relativePath, out var expectedHash)
                || expectedHash != Convert.ToHexString(hasher.GetCurrentHash())
            )
            {
                throw new ValidationErrorException(serverLocalisationService.GetText("validation_error_file", relativePath));
            }
        }
    }

    /// <summary>
    /// Read all json files in database folder and map into a json object
    /// </summary>
    /// <param name="cancellationToken">
    /// The <see cref="CancellationToken"/> that can be used to cancel the database hydration operation.
    /// </param>
    /// <returns></returns>
    public async Task<DatabaseTables?> LoadDatabaseAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            logger.Info(serverLocalisationService.GetText("importing_database"));
            Stopwatch timer = new();
            timer.Start();

            var dataToImport = await importerUtil.LoadRecursiveAsync<DatabaseTables>(
                $"{SptDataPath}database/",
                cancellationToken: cancellationToken
            );

            timer.Stop();

            logger.Info(serverLocalisationService.GetText("importing_database_finish"));
            logger.Info($"Database import took {timer.ElapsedMilliseconds}ms");

            return dataToImport;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            logger.Warning("Database import was cancelled.");

            throw;
        }
    }
}
