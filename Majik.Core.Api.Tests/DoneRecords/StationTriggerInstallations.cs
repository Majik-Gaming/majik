using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Simulation;

namespace Majik.Core.Api.Tests.DoneRecords;

/// <summary>CR 113.2c, 722.2a. Each printed trigger consumes one registered child under its own symbol.</summary>
internal static class StationTriggerInstallations
{
    private static readonly StationSymbolFamily Wrapper = new();

    private readonly record struct Slot(int Counters, TriggeredAbilityDef Frame);

    internal static int Check(CardEntity row, Card card, IReadOnlyList<IAbility> registrations,
        CardRecord? record, ICollection<IAbility>? consumed, List<string> problems, HashSet<int>? triggerLines = null)
    {
        if (StationSections.Of(row, out _) is not { } sections) return 0;
        Dictionary<Slot, Queue<(ConditionalSelfGrant Grant, TriggeredAbility Child)>> slots = [];
        HashSet<ConditionalSelfGrant> installed = new(ReferenceEqualityComparer.Instance);

        HashSet<TriggeredAbility> children = new(ReferenceEqualityComparer.Instance);

        foreach (var grant in registrations.OfType<ConditionalSelfGrant>())
        {
            // A max-speed or unrelated grant must never stand in for a printed station trigger.
            if (grant is not { IsUnderOwnSymbol: true, ChargeThreshold: int counters,
                Ability: TriggeredAbility { GrantedByConditionalSelfGrant: true } trigger }) continue;
            installed.Add(grant);
            if (!ReferenceEquals(trigger.Source, card) || !ReferenceEquals(trigger.Controller, card.Owner)
                || trigger is DelayedTriggeredAbility or TriggeredManaAbility
                || !card.OnPrintedFace(grant, 0, out _) || card.PrintedSectionGate(grant) is not null
                || trigger.Program is not TriggerProgram.FrameProgram program
                || !LiveBinding.Same(AbilityCondition.ChargeCounters(counters, sections.BoxOf(counters) is not null)
                    .Grant(trigger, grant.Text), grant)
                || !children.Add(trigger))
                continue;

            var key = new Slot(counters, program.Frame);
            if (!slots.TryGetValue(key, out var atSymbol)) slots.Add(key, atSymbol = new());
            atSymbol.Enqueue((grant, trigger));
        }

        var compared = 0;
        // StationSections gives the individual printed occurrence, including a trigger after the bar.
        foreach (var line in sections.Lines)
        {
            if (OracleLines.Classify(line.Body, isInstantOrSorcery: false)[0].Kind != LineKind.Triggered) continue;
            var number = line.Line.Number;
            triggerLines?.Add(number);
            if (record is not null && (number >= record.Lines.Count || record.Lines[number] is not { IsProved: true } claim
                || claim.Line != number || claim.Text != line.Line.RecordText)) continue;
            var inner = StationSymbolFamily.ReadInner(row, sections, line);
            if (inner is not { } read || read.Abilities.Any(ability => ability is not TriggeredAbilityDef))
            {
                problems.Add($"{row.Name} line {number}: station trigger has no typed reading");
                continue;
            }
            if (record is not null && !record.Lines[number].ProvedBy.Contains(
                    Wrapper.Cite(Wrapper.UnderSymbol(sections, line, read.Family, read.Reading))))
            {
                problems.Add($"{row.Name} line {number}: the station trigger citation does not match its printed symbol");
                continue;
            }

            foreach (var frame in read.Abilities.OfType<TriggeredAbilityDef>())
            {
                var key = new Slot(line.Counters, frame);
                if (!slots.TryGetValue(key, out var pool) || !pool.TryDequeue(out var live))
                {
                    problems.Add($"{row.Name} line {number}: no installed station trigger at {line.Counters}+ for {line.Body}");
                    continue;
                }
                installed.Remove(live.Grant);
                if (ConstructedTriggers.Difference(frame, card, live.Child) is { } difference)
                    problems.Add($"{row.Name} line {number}: station trigger at {line.Counters}+: {difference}");
                else compared++;
                // Leave the wrapper to the joined definition comparison (box and ordered siblings).
                consumed?.Add(live.Child);
            }
        }

        foreach (var grant in installed)
            problems.Add($"{row.Name}: unmatched station trigger at {grant.ChargeThreshold}+");

        return compared;
    }
}
