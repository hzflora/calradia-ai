using CalradiaAI.GameData.Models;

namespace CalradiaAI.GameData.Pipeline;

public static class ExtractionCli
{
    public static int Run(string[] args, TextWriter? output = null, TextWriter? error = null)
    {
        var stdout = output ?? Console.Out;
        var stderr = error ?? Console.Error;

        var gameDir = GameDataSchema.DefaultGameDirectory;
        string? outputDir = null;
        var includeCustomBattle = false;
        var allowUnsupportedVersion = false;
        var dryRun = false;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "--help":
                case "-h":
                    PrintUsage(stdout);
                    return 0;

                case "--game-dir":
                case "-g":
                    if (i + 1 >= args.Length)
                    {
                        stderr.WriteLine("ERROR: --game-dir requires a path argument.");
                        return 2;
                    }
                    gameDir = args[++i];
                    break;

                case "--output-dir":
                case "-o":
                    if (i + 1 >= args.Length)
                    {
                        stderr.WriteLine("ERROR: --output-dir requires a path argument.");
                        return 2;
                    }
                    outputDir = args[++i];
                    break;

                case "--include-custom-battle":
                    includeCustomBattle = true;
                    break;

                case "--allow-unsupported-version":
                    allowUnsupportedVersion = true;
                    break;

                case "--dry-run":
                    dryRun = true;
                    break;

                default:
                    stderr.WriteLine($"ERROR: Unknown argument '{arg}'. Use --help for usage.");
                    return 2;
            }
        }

        var options = new ExtractionOptions(
            GameDirectory: gameDir,
            OutputDirectoryOverride: outputDir,
            WriteOutput: !dryRun,
            IncludeCustomBattle: includeCustomBattle,
            AllowUnsupportedGameVersion: allowUnsupportedVersion);

        var result = GameDataExtractor.Extract(options);

        if (!result.Succeeded || result.Dataset is null)
        {
            stderr.WriteLine("CalradiaAI.GameData extraction FAILED.");
            foreach (var diag in result.Diagnostics)
            {
                var line = $"[{diag.Severity.ToString().ToUpperInvariant()}] [{diag.Code}] {FormatContext(diag)}{diag.Message}";
                if (diag.Severity == DiagnosticSeverity.Error)
                {
                    stderr.WriteLine(line);
                }
                else
                {
                    stdout.WriteLine(line);
                }
            }
            return 1;
        }

        PrintSummary(stdout, result);
        return 0;
    }

    private static void PrintUsage(TextWriter stdout)
    {
        stdout.WriteLine("CalradiaAI.GameData — Bannerlord Static Game Data Extractor");
        stdout.WriteLine();
        stdout.WriteLine("Usage:");
        stdout.WriteLine("  dotnet run --project CalradiaAI.GameData -- [options]");
        stdout.WriteLine();
        stdout.WriteLine("Options:");
        stdout.WriteLine($"  -g, --game-dir <path>         Bannerlord installation root (default: {GameDataSchema.DefaultGameDirectory})");
        stdout.WriteLine("  -o, --output-dir <path>       Output directory override (default: %LOCALAPPDATA%\\CalradiaAI\\GameData\\<gameVersion>\\)");
        stdout.WriteLine("  --include-custom-battle       Include official CustomBattle module characters (kept separate by GameScope)");
        stdout.WriteLine("  --allow-unsupported-version   Bypass strict v1.4.8.119303 version guard");
        stdout.WriteLine("  --dry-run                     Validate and report without writing gamedata.json");
        stdout.WriteLine("  -h, --help                    Show this help message");
    }

    private static void PrintSummary(TextWriter stdout, ExtractionResult result)
    {
        var dataset = result.Dataset!;
        var manifest = dataset.Manifest;
        var stats = manifest.Statistics;

        stdout.WriteLine("=== CalradiaAI.GameData Extraction Summary ===");
        stdout.WriteLine($"Schema Version       : v{manifest.SchemaVersion}");
        stdout.WriteLine($"Detected Game Version: {manifest.GameVersion} (Changeset: {manifest.CompileChangeset ?? "unknown"})");
        stdout.WriteLine($"Content Hash (SHA256): {manifest.ContentHashSha256}");
        stdout.WriteLine($"Includes CustomBattle: {manifest.IncludesCustomBattle}");
        stdout.WriteLine($"Output Dataset       : {result.OutputFilePath ?? "(dry-run, not written)"}");
        stdout.WriteLine();

        stdout.WriteLine("Discovered Official Modules:");
        foreach (var mod in manifest.Modules)
        {
            stdout.WriteLine($"  - {mod.ModuleId} ({mod.Version}, {mod.ModuleType}, folder='{mod.FolderName}', files={mod.ParsedXmlFileCount}, sha256={mod.ContentHashSha256[..12]}...)");
        }
        stdout.WriteLine();

        stdout.WriteLine("Extracted Entity Counts:");
        stdout.WriteLine($"  Total NPCCharacters           : {stats.TotalCharacters}");
        stdout.WriteLine($"  Active Singleplayer/Story     : {stats.ActiveSingleplayerCharacters}");
        stdout.WriteLine($"    - Active Combat Troops      : {stats.ActiveCombatTroops}");
        stdout.WriteLine($"    - Active Heroes             : {stats.ActiveHeroes}");
        stdout.WriteLine($"    - Active Templates          : {stats.ActiveTemplates}");
        stdout.WriteLine($"    - Active Non-Combat NPCs    : {stats.ActiveNonCombatCharacters}");
        stdout.WriteLine($"  Obsolete Characters           : {stats.ObsoleteCharacters}");
        if (manifest.IncludesCustomBattle)
        {
            stdout.WriteLine($"  CustomBattle Characters       : {stats.CustomBattleCharacters}");
        }
        stdout.WriteLine($"  Cultures                      : {stats.CultureCount}");
        stdout.WriteLine($"  Items (Item + CraftedItem)    : {stats.ItemCount}");
        stdout.WriteLine($"  Equipment Rosters             : {stats.EquipmentRosterCount}");
        stdout.WriteLine($"  Skill Sets                    : {stats.SkillSetCount}");
        stdout.WriteLine($"  Localization Entries          : {stats.LocalizationEntryCount}");
        stdout.WriteLine();

        stdout.WriteLine("Active Combat Troop Role Distribution:");
        foreach (var kv in stats.CombatRoleDistribution.OrderByDescending(k => k.Value).ThenBy(k => k.Key, StringComparer.Ordinal))
        {
            stdout.WriteLine($"  - {kv.Key,-20}: {kv.Value}");
        }
        stdout.WriteLine();

        stdout.WriteLine("Localization & Reference Validation:");
        stdout.WriteLine($"  Active TR Localization Keys   : {stats.ActiveTurkishKeysResolved}/{stats.ActiveTurkishKeysTotal} resolved");
        stdout.WriteLine($"  Unresolved Combat Culture Refs: {stats.UnresolvedActiveCombatCultureRefs}");
        stdout.WriteLine($"  Unresolved Combat Upgrade Refs: {stats.UnresolvedActiveCombatUpgradeRefs}");
        stdout.WriteLine($"  Unresolved Combat Item Refs   : {stats.UnresolvedActiveCombatItemRefs}");
        stdout.WriteLine($"  Unresolved EquipmentSet Refs  : {stats.UnresolvedEquipmentSetRefs}");

        var warnings = result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Warning).ToList();
        var infos = result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Info).ToList();
        var errors = result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToList();

        stdout.WriteLine($"  Diagnostics                   : {errors.Count} errors, {warnings.Count} warnings, {infos.Count} info");
        if (warnings.Count > 0)
        {
            stdout.WriteLine();
            stdout.WriteLine("Warnings (first 15):");
            foreach (var w in warnings.Take(15))
            {
                stdout.WriteLine($"  [WARN] [{w.Code}] {FormatContext(w)}{w.Message}");
            }
            if (warnings.Count > 15)
            {
                stdout.WriteLine($"  ... and {warnings.Count - 15} more warnings recorded in manifest.");
            }
        }
    }

    private static string FormatContext(DataDiagnostic diag)
    {
        if (diag.SourceModule is null && diag.EntityId is null)
        {
            return string.Empty;
        }

        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(diag.SourceModule))
        {
            parts.Add(diag.SourceFile is not null ? $"{diag.SourceModule}/{diag.SourceFile}" : diag.SourceModule);
        }
        if (!string.IsNullOrWhiteSpace(diag.EntityId))
        {
            parts.Add($"id={diag.EntityId}");
        }
        return $"({string.Join(", ", parts)}) ";
    }
}
