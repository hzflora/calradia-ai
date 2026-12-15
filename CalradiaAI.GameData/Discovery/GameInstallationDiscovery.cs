using CalradiaAI.GameData.Models;

namespace CalradiaAI.GameData.Discovery;

public static class GameInstallationDiscovery
{
    private static readonly string[] CoreOfficialLoadOrder =
    {
        "Native",
        "SandBoxCore",
        "Sandbox",
        "StoryMode"
    };

    private const string CustomBattleModuleId = "CustomBattle";

    public static GameInstallationInfo? Discover(
        string gameDirectory,
        bool includeCustomBattle,
        List<DataDiagnostic> diagnostics)
    {
        if (string.IsNullOrWhiteSpace(gameDirectory) || !Directory.Exists(gameDirectory))
        {
            diagnostics.Add(new DataDiagnostic(
                DiagnosticSeverity.Error,
                "GameDirectoryNotFound",
                $"Bannerlord installation directory was not found: '{gameDirectory}'."));
            return null;
        }

        var modulesRoot = Path.Combine(gameDirectory, "Modules");
        if (!Directory.Exists(modulesRoot))
        {
            diagnostics.Add(new DataDiagnostic(
                DiagnosticSeverity.Error,
                "ModulesDirectoryNotFound",
                $"Bannerlord 'Modules' directory was not found under '{gameDirectory}'."));
            return null;
        }

        var desiredOrder = includeCustomBattle
            ? CoreOfficialLoadOrder.Concat(new[] { CustomBattleModuleId }).ToArray()
            : CoreOfficialLoadOrder;

        var discoveredById = new Dictionary<string, DiscoveredModule>(StringComparer.OrdinalIgnoreCase);

        foreach (var dir in Directory.GetDirectories(modulesRoot).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            var folderName = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            var isKnownOfficialFolder = desiredOrder.Contains(folderName, StringComparer.OrdinalIgnoreCase);

            var modDiagnostics = new List<DataDiagnostic>();
            var manifest = ModuleManifestParser.Parse(dir, modDiagnostics);
            if (manifest is null)
            {
                foreach (var d in modDiagnostics)
                {
                    if (!isKnownOfficialFolder && d.Severity == DiagnosticSeverity.Error)
                    {
                        diagnostics.Add(d with
                        {
                            Severity = DiagnosticSeverity.Warning,
                            Code = "IgnoredNonOfficialManifestError"
                        });
                    }
                    else
                    {
                        diagnostics.Add(d);
                    }
                }
                continue;
            }

            if (!string.Equals(manifest.ModuleType, "Official", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!desiredOrder.Contains(manifest.ModuleId, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            diagnostics.AddRange(modDiagnostics);

            if (discoveredById.ContainsKey(manifest.ModuleId))
            {
                diagnostics.Add(new DataDiagnostic(
                    DiagnosticSeverity.Error,
                    "DuplicateOfficialModule",
                    $"Duplicate official module Id '{manifest.ModuleId}' found in '{dir}'.",
                    manifest.ModuleId,
                    "SubModule.xml"));
                continue;
            }

            discoveredById[manifest.ModuleId] = manifest;
        }

        var orderedModules = new List<DiscoveredModule>();
        foreach (var expectedId in desiredOrder)
        {
            if (discoveredById.TryGetValue(expectedId, out var mod))
            {
                orderedModules.Add(mod);
            }
            else if (string.Equals(expectedId, "Native", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(expectedId, "SandBoxCore", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(expectedId, "Sandbox", StringComparison.OrdinalIgnoreCase))
            {
                diagnostics.Add(new DataDiagnostic(
                    DiagnosticSeverity.Error,
                    "RequiredOfficialModuleMissing",
                    $"Required official module '{expectedId}' was not found or did not declare ModuleType='Official'.",
                    expectedId));
            }
            else
            {
                diagnostics.Add(new DataDiagnostic(
                    DiagnosticSeverity.Warning,
                    "OptionalOfficialModuleMissing",
                    $"Official module '{expectedId}' was not found under '{modulesRoot}'.",
                    expectedId));
            }
        }

        if (!discoveredById.TryGetValue("Native", out var nativeModule))
        {
            return null;
        }

        var compileChangeset = ReadCompileChangeset(gameDirectory, diagnostics);
        var fullVersion = BuildFullGameVersion(nativeModule.Version, compileChangeset);

        return new GameInstallationInfo(
            GameDirectory: Path.GetFullPath(gameDirectory),
            NativeVersion: nativeModule.Version,
            CompileChangeset: compileChangeset,
            GameVersion: fullVersion,
            Modules: orderedModules);
    }

    public static bool IsEntryInScope(DiscoveredModule module, DeclaredXmlEntry entry)
    {
        if (entry.IncludedGameTypes.Count == 0)
        {
            return true;
        }

        if (string.Equals(module.ModuleId, CustomBattleModuleId, StringComparison.OrdinalIgnoreCase))
        {
            return entry.IncludedGameTypes.Any(gt =>
                string.Equals(gt, "CustomGame", StringComparison.OrdinalIgnoreCase));
        }

        return entry.IncludedGameTypes.Any(gt =>
            string.Equals(gt, "Campaign", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(gt, "CampaignStoryMode", StringComparison.OrdinalIgnoreCase));
    }

    private static string? ReadCompileChangeset(string gameDirectory, List<DataDiagnostic> diagnostics)
    {
        var packageInfoPath = Path.Combine(gameDirectory, "package_info.txt");
        if (!File.Exists(packageInfoPath))
        {
            diagnostics.Add(new DataDiagnostic(
                DiagnosticSeverity.Warning,
                "PackageInfoMissing",
                "File 'package_info.txt' was not found; Compile Changeset cannot be verified."));
            return null;
        }

        foreach (var line in File.ReadLines(packageInfoPath))
        {
            const string prefix = "Compile Changeset:";
            if (line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                var value = line[prefix.Length..].Trim();
                if (!string.IsNullOrWhiteSpace(value))
                {
                    return value;
                }
            }
        }

        diagnostics.Add(new DataDiagnostic(
            DiagnosticSeverity.Warning,
            "CompileChangesetMissing",
            "'Compile Changeset' entry was not found in 'package_info.txt'."));
        return null;
    }

    private static string BuildFullGameVersion(string nativeVersion, string? compileChangeset)
    {
        if (string.IsNullOrWhiteSpace(compileChangeset))
        {
            return nativeVersion;
        }

        var parts = nativeVersion.TrimStart('v', 'V').Split('.');
        if (parts.Length >= 4)
        {
            return nativeVersion;
        }

        return $"{nativeVersion}.{compileChangeset}";
    }
}
