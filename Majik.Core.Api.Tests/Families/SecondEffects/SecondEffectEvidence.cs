using System.Reflection;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed record CaseEvidence(ReadKey Key, LineSlot Line, object Node, string Test,
    IReadOnlyList<string> Helpers, int Seats, bool Runs, bool HasRow);

internal sealed record MissingRead(ReadKey Key, int Cards, LineSlot First);

internal sealed record SecondEffectCheck(IReadOnlyList<string> Errors, IReadOnlySet<ReadKey> Covered)
{
    internal MissingRead[] Missing(IReadOnlyList<ReadSlot> slots) =>
        slots.Where(slot => slot.Playable && slot.Exclusion is null && !Covered.Contains(slot.Key))
            .GroupBy(slot => slot.Key)
            .Select(group => new MissingRead(group.Key, group.Select(slot => slot.Line.Card).Distinct(StringComparer.Ordinal).Count(),
                group.First().Line))
            .OrderByDescending(gap => gap.Cards).ThenBy(gap => gap.Key.Reader, StringComparer.Ordinal)
            .ThenBy(gap => gap.Key.ToString(), StringComparer.Ordinal)
            .ToArray();

    internal IEnumerable<string> Report(IReadOnlyList<ReadSlot> slots, IReadOnlyList<MissingRead> missing)
    {
        var readers = missing.Select(gap => gap.Key.Reader).Distinct(StringComparer.Ordinal).Count();
        var playable = slots.Where(slot => slot.Playable).Select(slot => slot.Line.Card).Distinct(StringComparer.Ordinal).Count();
        yield return $"{slots.Count} read slots, {playable} playable cards, {Covered.Count} covered keys, "
            + $"{missing.Count} missing keys across {readers} readers/routes.";
        yield return "Ten largest derived gaps by playable cards";
        foreach (var gap in missing.Where(gap => gap.Key.Time != ReadTime.Unknown).Take(10))
            yield return $"- {gap.Cards} cards — {gap.Key.Reader} / {gap.Key}.";
        yield return "Uncovered slots by playable cards at the largest gap (top 4 readers)";
        foreach (var line in Rank(missing.Where(gap => gap.Key.Time == ReadTime.Unknown), 4)) yield return line;
        yield return "Classified exclusions (read slots)";
        foreach (var exclusion in slots.Where(slot => slot.Exclusion is not null).GroupBy(slot => slot.Exclusion)
                     .OrderBy(group => group.Key, StringComparer.Ordinal))
            yield return $"- {exclusion.Key}: {exclusion.Count()}.";
    }

    private static IEnumerable<string> Rank(IEnumerable<MissingRead> missing, int count)
    {
        foreach (var family in missing.GroupBy(gap => gap.Key.Reader).Take(count))
        {
            var top = family.First();
            yield return $"- {family.Key} — {top.Cards} cards at {top.Key} ({family.Count()} keys).";
        }
    }
}

internal static class SecondEffectEvidence
{
    private sealed record AuditSpec(ReadKey Key, string Path, object Node, object[] Row);

    private static readonly IReadOnlyDictionary<SecondEffect, AuditSpec> Audit = new Dictionary<SecondEffect, AuditSpec>
    {
        [SecondEffect.CopyOfManaOperand] = new(new(SecondEffectReads.Tron, "operand/mana condition", "copy", ReadTime.Mana),
            SecondEffectReads.Tron, SecondEffectReads.Tron, [SecondEffectAuditTests.Plant, SecondEffectAuditTests.Mine, SecondEffectAuditTests.Tower, 2]),
        [SecondEffect.NewSubtypeOfManaOperand] = new(new(SecondEffectReads.Tron, "operand/mana condition", "Subtypes", ReadTime.Mana),
            SecondEffectReads.Tron, SecondEffectReads.Tron, [SecondEffectAuditTests.Plant, SecondEffectAuditTests.Mine, SecondEffectAuditTests.Tower]),
        [SecondEffect.AlternatePriceUnderPlayPermission] = new(new("modal-triggered", "operand/unpriced play permission", "alternative price", ReadTime.Offer),
            "ability[0].Effect.Modes[0].Effect", new EffectDef.ExileTopForPlay(2) { Expiry = ExilePlayExpiry.EndOfYourNextTurn },
            [SecondEffectAuditTests.Dragon, SecondEffectAuditTests.Fireblast, "FromExile", "{0}", ZoneType.Exile, 4, 2]),
        [SecondEffect.CounterCancellationDuringDeath] = new(new("undying", "source/undying", "counter cancellation", ReadTime.PreCheck),
            "ability[0]", new AbilityDef.Keyword(UndyingFactory.Keyword), []),
    };

    internal static IReadOnlyList<ReadKey> Required { get; } = [.. Audit.Values.Select(spec => spec.Key)];

    internal static IEnumerable<CaseEvidence> Discover()
    {
        foreach (var type in typeof(SecondEffectEvidence).Assembly.GetTypes())
        foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
        {
            if (method.GetCustomAttribute<SecondEffectCaseAttribute>() is not { } tag) continue;
            var arrangement = SecondEffectAuditTests.Case(tag.Effect);
            var spec = Audit[tag.Effect];
            var name = $"{type.Name}.{method.Name}";
            var (real, _) = FamilyRegistry.IsRealGame(name);
            var rows = method.GetCustomAttributes<InlineDataAttribute>().SelectMany(data => data.GetData(method));
            var arity = method.GetParameters().Length;
            var hasRow = method.IsDefined(typeof(TheoryAttribute))
                ? rows.Count(row => row.Length == arity && row.SequenceEqual(spec.Row)) == 1
                : arity == 0 && spec.Row.Length == 0;
            var claim = CardRecords.All.GetValueOrDefault(arrangement.Card)?.Lines
                .SingleOrDefault(line => line.ProvedBy.Contains(arrangement.Citation, StringComparer.Ordinal));
            yield return new(spec.Key, new(arrangement.Card, claim?.Line ?? -1, 0, LineSection.None, arrangement.Citation, spec.Path),
                spec.Node, name, [arrangement.Helper, .. arrangement.OtherCards], 2, real, hasRow);
        }
    }

    internal static SecondEffectCheck Check(IReadOnlyList<ReadSlot> slots, IEnumerable<CaseEvidence> evidence,
        IReadOnlyList<ReadKey> required, Func<CaseEvidence, bool> isPlayable)
    {
        var errors = new List<string>();
        var known = slots.Where(slot => slot.Exclusion is null && slot.Key.Property != "uncovered").ToLookup(slot => slot.Line);
        var covered = new HashSet<ReadKey>();
        foreach (var cases in evidence.GroupBy(row => row.Key))
        {
            var row = cases.First();
            var reads = known[row.Line].Where(slot => slot.Key == row.Key).ToArray();
            var problem = cases.Skip(1).Any() ? "duplicate case"
                : !row.Runs ? "skipped or has no real game"
                : !row.HasRow ? "empty or ambiguous game row"
                : row.Helpers.Count == 0 ? "no helper"
                : reads.Length == 0 && known.Contains(row.Line) ? "wrong role, property or read time"
                : !reads.Any(slot => slot.Playable && Equals(slot.Node, row.Node)) ? "stale occurrence or operation"
                : !isPlayable(row) ? "case or helper fails strict admission"
                : null;
            if (problem is null) covered.Add(row.Key);
            else errors.Add($"{row.Key.Reader} {row.Key} at {row.Test}: {problem}");
        }

        foreach (var key in required.Distinct().Where(key => !covered.Contains(key)))
            errors.Add($"{key.Reader} {key}: missing second-effect game");
        return new(errors, covered);
    }

    internal static bool IsPlayableArrangement(CaseEvidence row)
    {
        var repo = EmbeddedCardRepository.Shared;
        var names = row.Helpers.Prepend(row.Line.Card).Distinct(StringComparer.Ordinal).ToArray();
        return names.All(name => repo.GetByName(name) is { IsAnotherPrinting: false } card && card.Name == name
                && CardRecords.Judge(card, CardRecords.All.GetValueOrDefault(name)) is null)
            && CardPlayability.RefusedIn(names, repo, row.Seats).Count == 0;
    }
}
