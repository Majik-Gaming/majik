using Majik.Core.CardData;
using Majik.Core.Game;
using Majik.Core.CardText;
using Majik.Core.Players.Agents;

namespace Majik.Core.Api.Tests.DoneRecords;

internal sealed class ConstructedActivationComparison : IConstructedLineComparison
{
    private const string NamedGame = "named game";

    /// <summary>The proofs whose activated lines (CR 602.1) have no typed operation to compare yet, and the item
    /// that adds it. A family that stops defining its activation, or a new one that never did, is not here and fails.
    /// A line only named games prove is not one of them: <see cref="ActivationReplay"/> finds its installation.
    /// Mana and loyalty abilities are counted below and are #6319's.</summary>
    private static readonly Dictionary<string, string> NotComparedYet = new(StringComparer.Ordinal)
    {
        ["adapt"] = "#6319",
        ["fetch-land"] = "#6319",
        ["zone-ability"] = "#6319",
    };

    public int Order => 0;

    public void Compare(ConstructedLineBuild build, ConstructedLineReport report)
    {
        SpellDefinition? ResolveSpell()
        {
            var services = build.Seat.Game!.Services;
            return SpellDefinitionResolverFactory.Create(EmbeddedCardRepository.Shared, services)!
                (build.Card, build.Seat, services.Stack);
        }

        if (build.EmbeddedRecord is { } embedded)
            report.Problems.AddRange(ConstructedLines.Check(build.Row, build.Card, embedded, canonical: build.Canonical,
                compared: Count, consumed: build.Consumed, resolveSpell: ResolveSpell));
        if (build.ChangedRecord is { } current)
            report.Problems.AddRange(ConstructedLines.Check(build.Row, build.Card, current, canonical: build.Canonical,
                compared: build.EmbeddedRecord is null ? Count : ClaimTyped,
                consumed: build.EmbeddedRecord is null ? build.Consumed : null, resolveSpell: ResolveSpell));

        void ClaimTyped(PrintedLine line, CardRecordLine claim, int compared, ReplayLine occurrence)
        {
            if (compared > 0 && (line.Context & PrintedParagraphContext.Station) == 0) build.Claim(line.Number);
        }

        void Count(PrintedLine line, CardRecordLine claim, int compared, ReplayLine occurrence)
        {
            if (compared > 0)
            {
                // The joined definition comparison still needs the symbol, its box and its ordered siblings.
                ClaimTyped(line, claim, compared, occurrence);
                report.CheckedActivations += compared;
                return;
            }
            if ((line.Context & PrintedParagraphContext.Station) != 0) return;
            var kind = OracleLines.Classify(line.Text, isInstantOrSorcery: false)[0].Kind;
            if (kind is not (LineKind.Activated or LineKind.Mana or LineKind.Loyalty)) return;
            if (kind == LineKind.Activated && claim.ProvedBy.All(p => ProofName(p) == NamedGame))
            {
                build.Claim(line.Number);
                build.Replay.Add(occurrence);
                return;
            }
            if (kind == LineKind.Activated) build.UncheckedFaces.Add(occurrence.Face);
            foreach (var proof in claim.ProvedBy.Select(ProofName).Distinct())
            {
                if (proof == NamedGame && claim.ProvedBy.Any(p => ProofName(p) != NamedGame)) continue;
                build.NotCompared(line.Number, $"{kind}, {proof}");
                if (kind == LineKind.Activated && !NotComparedYet.ContainsKey(proof))
                    report.Problems.Add($"{build.Row.Name} ({build.Route}) line {line.Number} [{line.RecordText}] {proof}: " +
                        "the proof defines no activation to compare with the built card; give the family a Define");
            }
        }
    }

    public void Finish(ConstructedLineReport report)
    {
        // A filtered report cannot show that the pool no longer uses an exception.
        if (Majik.TestSupport.CardFilter.Current.IsActive) return;
        foreach (var stale in NotComparedYet.Keys.Where(proof => !report.NotCompared.ContainsKey($"{LineKind.Activated}, {proof}")))
            report.Problems.Add($"{stale}: every activated line it proves is compared now; remove it from {nameof(NotComparedYet)}");
    }

    internal static string ProofName(string citation) =>
        !citation.StartsWith(CardRecords.FamilyProofPrefix, StringComparison.Ordinal) ? NamedGame
        : citation[CardRecords.FamilyProofPrefix.Length..].Split('(')[0];
}
