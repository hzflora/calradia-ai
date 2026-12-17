using CalradiaAI.Contracts;
using IntelligenceRosterEntry = CalradiaAI.Intelligence.Models.PartyRosterEntry;

namespace CalradiaAI.Web.Services;

public sealed record LiveRosterAdaptationResult(
    IReadOnlyList<IntelligenceRosterEntry> Entries,
    int DistinctEntryCount,
    int AnalyzedMemberCount,
    bool HasCaptureDiscrepancy,
    string? CaptureDiscrepancyMessageTr);

/// <summary>
/// Pure Web-side adapter mapping a validated Contracts regular <see cref="PartyRosterSnapshot"/>
/// into <see cref="IntelligenceRosterEntry"/> inputs for <c>CalradiaAI.Intelligence</c>.
/// Strictly excludes <c>PrisonerRoster</c>, preserves full member counts including wounded
/// (never subtracts <c>WoundedCount</c>), and never mutates the source snapshot.
/// </summary>
public static class LiveSnapshotRosterAdapter
{
    public static LiveRosterAdaptationResult AdaptRegularRoster(PartyRosterSnapshot roster)
    {
        ArgumentNullException.ThrowIfNull(roster);

        if (roster.Entries is null || roster.Entries.Count == 0)
        {
            var hasEmptyDiscrepancy = roster.CapturedTotalCount != 0;
            return new LiveRosterAdaptationResult(
                Entries: Array.Empty<IntelligenceRosterEntry>(),
                DistinctEntryCount: 0,
                AnalyzedMemberCount: 0,
                HasCaptureDiscrepancy: hasEmptyDiscrepancy,
                CaptureDiscrepancyMessageTr: hasEmptyDiscrepancy
                    ? $"Yakalanan toplam üye sayısı ({roster.CapturedTotalCount}) ile analiz edilen kayıt toplamı (0) uyuşmuyor."
                    : null);
        }

        var mapped = new IntelligenceRosterEntry[roster.Entries.Count];
        long sum = 0;

        for (var i = 0; i < roster.Entries.Count; i++)
        {
            var source = roster.Entries[i];
            sum += source.Count;

            // Use full captured Count (including wounded); never subtract WoundedCount.
            mapped[i] = new IntelligenceRosterEntry(source.TroopStringId, source.Count)
            {
                IsRuntimeHero = source.IsHero,
                RuntimeDisplayName = source.IsHero ? source.RuntimeDisplayName : null,
                RuntimeCultureId = source.IsHero ? source.RuntimeCultureId : null
            };
        }

        var analyzedMemberCount = sum > int.MaxValue ? int.MaxValue : (int)sum;
        var hasDiscrepancy = sum != roster.CapturedTotalCount;
        string? discrepancyMsg = hasDiscrepancy
            ? $"Yakalanan toplam üye sayısı ({roster.CapturedTotalCount}) ile analiz edilen kayıt toplamı ({sum}) uyuşmuyor."
            : null;

        return new LiveRosterAdaptationResult(
            Entries: Array.AsReadOnly(mapped),
            DistinctEntryCount: mapped.Length,
            AnalyzedMemberCount: analyzedMemberCount,
            HasCaptureDiscrepancy: hasDiscrepancy,
            CaptureDiscrepancyMessageTr: discrepancyMsg);
    }
}
