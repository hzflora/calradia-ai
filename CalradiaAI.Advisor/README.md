# CalradiaAI.Advisor

Data-neutral shared library providing typed advisor context contracts, JSON serialization, Turkish UI context status mapping, and the deterministic bounded `AdvisorPromptBuilder` for CalradiaAI.

## Architecture & Dependency Boundaries

- **Target Framework:** `net8.0` (`Library`, zero external NuGet dependencies).
- **Project References:** **None.**
- **Explicitly Excluded:** No references to `CalradiaAI.Contracts`, `CalradiaAI.GameBridge`, `CalradiaAI.GameData`, `CalradiaAI.Intelligence`, `CalradiaAI.Web`, ASP.NET Core, WPF, or TaleWorlds assemblies.
- **Consumers:**
  - `CalradiaAI.Web` (`net10.0`) builds `AdvisorContextEnvelope` instances from live validated snapshots, `LiveArmyAnalysisService`, and `StaticGameDataRetriever` via `POST /api/advisor/context`.
  - `CalradiaAI` (`net8.0-windows` WPF) fetches `AdvisorContextEnvelope` from `http://127.0.0.1:5187/api/advisor/context` via `AdvisorContextClient` and builds bounded prompts inside the active `IAdvisorProvider` (`GeminiHeliumAdvisor`).

## Public Components

| Type | Namespace | Responsibility |
|---|---|---|
| `AdvisorContextConstants` | `CalradiaAI.Advisor.Models` | Contract version (`1`), fixed loopback context URL (`http://127.0.0.1:5187/api/advisor/context`), max question length (`1000`), max request body (`8192` B). |
| `AdvisorContextEnvelope` | `CalradiaAI.Advisor.Models` | Versioned DTO combining `Campaign`, `ArmyAnalysis`, `Heroes`, `Prisoners`, `GameData`, `Diagnostics`, `IsTruncated`, and `TruncationNotes`. |
| `AdvisorJsonSerializer` | `CalradiaAI.Advisor.Serialization` | Consistent camelCase JSON serialization/deserialization shared by Web and WPF. |
| `AdvisorPromptBuilder` | `CalradiaAI.Advisor.Prompting` | Pure, deterministic prompt formatter with strict 6-section data separation, untrusted-data escaping/delimiters (`[VERI_BASLANGIC]` / `[VERI_BITIS]`), character-budget truncation (`MaxContextCharacters = 4500`), and session partition key calculation. |
| `AdvisorContextStatusResolver` | `CalradiaAI.Advisor.Prompting` | Maps context toggle, Web reachability, and envelope freshness flags into accurate Turkish WPF status labels and severity kinds (`Live`, `Warning`, `Neutral`). |

## Trust, Freshness & History Boundaries

- **Untrusted Data Containment:** All dynamic values (Hero/player/clan/troop/culture names, StringIds, diagnostics) are sanitized to single-line quoted data with delimiter brackets neutralized (`[` → `(`, `]` → `)`) inside `[VERI_BASLANGIC]` / `[VERI_BITIS]`. User questions are **never** embedded into the system prompt.
- **Freshness & Static-vs-Runtime Separation:** System rules explicitly instruct the model to treat `stale` snapshots as last known, `demo` as synthetic, `partial` as incomplete, prisoners as separate from regular troops, runtime Hero cultures as authoritative with zero static fallback, and static `UpgradeTreeService` requirements (`horse`, `war_horse`) as static XML facts rather than live XP/inventory readiness.
- **Deterministic Truncation:** When context exceeds `MaxContextCharacters`, high-priority campaign status/freshness headers are preserved, `IsTruncated` is set to `true`, and an explicit Turkish truncation notice is appended inside the data block.
- **Session Isolation:** `ComputeSessionPartitionKey(context)` returns `campaign:<source>:<sessionId>`, `no-campaign`, or `generic`, allowing `IAdvisorProvider` implementations (`GeminiHeliumAdvisor`) to clear conversation history automatically whenever the campaign session or context mode changes.

## Running Automated Tests (13 tests)

```powershell
dotnet restore .\CalradiaAI.Advisor.Tests\CalradiaAI.Advisor.Tests.csproj
dotnet build .\CalradiaAI.Advisor.Tests\CalradiaAI.Advisor.Tests.csproj -c Release --no-restore
dotnet .\CalradiaAI.Advisor.Tests\bin\Release\net10.0\CalradiaAI.Advisor.Tests.dll
```
