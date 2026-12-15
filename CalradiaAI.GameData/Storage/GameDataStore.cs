using System.Text;
using CalradiaAI.GameData.Models;
using CalradiaAI.GameData.Validation;

namespace CalradiaAI.GameData.Storage;

public static class GameDataStore
{
    public static string GetDefaultOutputDirectory(string gameVersion)
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var safeVersion = SanitizePathSegment(gameVersion);
        return Path.Combine(localAppData, "CalradiaAI", "GameData", safeVersion);
    }

    public static string GetDatasetFilePath(string outputDirectory) =>
        Path.Combine(outputDirectory, GameDataSchema.DatasetFileName);

    /// <summary>
    /// Atomically writes the dataset to a temporary file, validates round-trip deserialization,
    /// and replaces the destination file only after verification succeeds.
    /// Existing valid datasets are preserved if any step fails.
    /// </summary>
    public static string SaveAtomic(GameDataDataset dataset, string outputDirectory)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        DatasetValidator.ValidateLoadedDataset(dataset);

        Directory.CreateDirectory(outputDirectory);
        var finalPath = GetDatasetFilePath(outputDirectory);
        var tempPath = Path.Combine(outputDirectory, $"{GameDataSchema.DatasetFileName}.{Guid.NewGuid():N}.tmp");

        try
        {
            var json = GameDataJsonSerializer.Serialize(dataset, indented: true);
            File.WriteAllText(tempPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            // Round-trip verify written file before swapping
            var verifyJson = File.ReadAllText(tempPath, Encoding.UTF8);
            var verified = GameDataJsonSerializer.Deserialize(verifyJson);
            if (!string.Equals(verified.Manifest.ContentHashSha256, dataset.Manifest.ContentHashSha256, StringComparison.Ordinal))
            {
                throw new InvalidDataException("Written GameData JSON failed round-trip content hash verification.");
            }

            File.Move(tempPath, finalPath, overwrite: true);
            return finalPath;
        }
        catch
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch
            {
                // Preserve original exception
            }

            throw;
        }
    }

    public static GameDataDataset Load(string datasetFilePath)
    {
        if (!File.Exists(datasetFilePath))
        {
            throw new FileNotFoundException($"GameData dataset file was not found: '{datasetFilePath}'.", datasetFilePath);
        }

        var json = File.ReadAllText(datasetFilePath, Encoding.UTF8);
        return GameDataJsonSerializer.Deserialize(json);
    }

    private static string SanitizePathSegment(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            sb.Append(Array.IndexOf(invalid, ch) >= 0 ? '_' : ch);
        }

        return sb.Length == 0 ? "unknown" : sb.ToString();
    }
}
