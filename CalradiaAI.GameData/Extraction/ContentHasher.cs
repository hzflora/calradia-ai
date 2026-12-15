using System.Security.Cryptography;
using System.Text;
using CalradiaAI.GameData.Models;

namespace CalradiaAI.GameData.Extraction;

public static class ContentHasher
{
    public static string ComputeFilesHash(string baseDirectory, IEnumerable<string> filePaths)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        var distinctOrdered = filePaths
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => XmlParsingHelpers.NormalizeRelativePath(baseDirectory, p), StringComparer.OrdinalIgnoreCase);

        foreach (var path in distinctOrdered)
        {
            var rel = XmlParsingHelpers.NormalizeRelativePath(baseDirectory, path).ToLowerInvariant();
            var headerBytes = Encoding.UTF8.GetBytes($"FILE:{rel}\n");
            sha.AppendData(headerBytes);

            var contentBytes = File.ReadAllBytes(path);
            sha.AppendData(contentBytes);
            sha.AppendData(new byte[] { (byte)'\n' });
        }

        return Convert.ToHexString(sha.GetHashAndReset());
    }

    public static string ComputeDatasetHash(
        int schemaVersion,
        string gameVersion,
        bool includesCustomBattle,
        IEnumerable<SourceModuleInfo> modules)
    {
        var sb = new StringBuilder();
        sb.Append("schema=").Append(schemaVersion).Append('\n');
        sb.Append("gameVersion=").Append(gameVersion).Append('\n');
        sb.Append("customBattle=").Append(includesCustomBattle ? "true" : "false").Append('\n');

        foreach (var mod in modules.OrderBy(m => m.ModuleId, StringComparer.OrdinalIgnoreCase))
        {
            sb.Append(mod.ModuleId)
              .Append('|').Append(mod.Version)
              .Append('|').Append(mod.ContentHashSha256)
              .Append('\n');
        }

        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexString(hashBytes);
    }
}
