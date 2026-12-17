using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.DoneRecords;

/// <summary>
/// #6489 — the printed tapped-entry lines of a complete record against the replacements the named build registered
/// (CR 614.1d, 614.12): the life condition by its number, and on a generated definition the unconditional line too.
/// Each printed occurrence uses up its own registration on its face. A registration of unknown meaning (a callback)
/// is no credit. The general comparison of static and replacement lines is #6321's.
/// </summary>
internal static class ConstructedEntryReplacements
{
    /// <summary>The entry replacements of one build by the card each belongs to: read once for each build.</summary>
    internal static ILookup<Card, IReplacementEffect<ZoneMoveIntent>> Index(ReplacementBus bus) =>
        bus.Registered<ZoneMoveIntent>().Select(r => (Card: bus.MadeFor(r), Replacement: r))
            .Where(entry => entry.Card is not null)
            .ToLookup(entry => entry.Card!, entry => entry.Replacement, EqualityComparer<Card>.Default);

    /// <param name="installed">The card's own registrations.</param>
    /// <param name="unconditional">Whether the unconditional line is compared too: the card is a generated
    /// definition.</param>
    internal static (List<string> Problems, int Compared) Check(CardEntity row, Card card, CardRecord record,
        IEnumerable<IReplacementEffect<ZoneMoveIntent>> installed, bool unconditional)
    {
        var problems = new List<string>();
        var compared = 0;
        var open = installed.ToList();
        var lines = PrintedLines.Of(row);
        for (var position = 1; position < lines.Count && position < record.Lines.Count; position++)
        {
            var line = lines[position];
            var claim = record.Lines[position];
            // The activation check reports a row that does not match its line.
            if (!claim.IsProved || claim.Line != line.Number || claim.Text != line.RecordText) continue;
            foreach (var definition in ConstructedTriggers.Definitions(row, line, claim))
            {
                if (definition is not EntersTappedUnlessPlayerLifeDef && !(unconditional && definition is EntersTappedDef))
                    continue;
                compared++;
                var face = Math.Max(ConstructedLines.FaceOf(row, line.Face), 0);
                var matches = open.Where(r => r is IFaceReplacement f && f.FaceOrdinal == face && Is(definition, r)).ToList();
                if (matches.Count != 1)
                    Report($"expected one installed replacement, found {matches.Count}; expected {definition}");
                else open.Remove(matches[0]);

                void Report(string detail) => problems.Add($"{row.Name} (face {line.Face ?? row.Name}, {line.Section}) " +
                    $"line {line.Number} [{line.RecordText}] {string.Join(",", claim.ProvedBy)}: {detail}");
            }
        }

        // A second tapped entry beside the printed ones would apply for no line of the card (CR 614.5).
        if (compared > 0)
            foreach (var extra in open.Where(r => r.Tag is EntersTappedReplacement or ConditionalEntersTappedReplacement))
                problems.Add($"{row.Name}: a tapped-entry replacement no line accounts for: " +
                    $"{(extra.Tag as ConditionalEntersTappedReplacement)?.Condition?.ToString() ?? extra.Tag?.GetType().Name}");
        return (problems, compared);
    }

    // It must apply each time, ask nobody and be the replacement the line says.
    private static bool Is(AbilityDef definition, IReplacementEffect<ZoneMoveIntent> live) =>
        !live.OneShot && !live.RequiresChoice && definition switch
        {
            EntersTappedUnlessPlayerLifeDef frame =>
                live.Tag is ConditionalEntersTappedReplacement { Condition: APlayerHasLifeAtMost condition }
                && condition.Life == frame.Life,
            EntersTappedDef => live.Tag is EntersTappedReplacement,
            _ => false,
        };
}
