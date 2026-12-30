using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Each independent occurrence of "target" declares a request in printed order (CR 115.3, 601.2c).
/// Rows that read a whole instruction in isolation describe its target as slot zero.</summary>
internal static class JoinedTargets
{
    internal static int? Slot(EffectDef step) => step switch
    {
        EffectDef.CounterSpell counter => counter.Slot,
        EffectDef.DealDamage { Dealer: null, Recipient: Affected.Target target } => target.Slot,
        EffectDef.Destroy { Who: Affected.Target target } => target.Slot,
        EffectDef.Exile { Who: Affected.Target target } => target.Slot,
        EffectDef.ReturnToOwnersHand { Who: Affected.Target target } => target.Slot,
        EffectDef.ReturnFromGraveyard { Who: Affected.Target target } => target.Slot,
        EffectDef.PutCounters { Who: Affected.Target target } => target.Slot,
        EffectDef.Tap { Who: Affected.Target target } => target.Slot,
        EffectDef.Untap { Who: Affected.Target target } => target.Slot,
        EffectDef.PhaseOut { Who: Affected.Target target } => target.Slot,
        EffectDef.RestrictCombat { Who: Affected.Target target } => target.Slot,
        EffectDef.Sequence { Steps: [EffectDef.ModifyPt, EffectDef.GrantKeywords] } => step.ChangedTargetSlot,
        _ => step.TargetPlayerSlot ?? step.ChangedTargetSlot,
    };

    internal static EffectDef Local(EffectDef step) =>
        Slot(step) is > 0 ? At(step, 0) ?? step : step;

    internal static EffectDef? At(EffectDef step, int slot) => step switch
    {
        EffectDef.CounterSpell counter => counter with { Slot = slot },
        EffectDef.DealDamage { Dealer: null, Recipient: Affected.Target target } damage =>
            new EffectDef.DealDamage(target with { Slot = slot }, damage.Amount)
            {
                Players = damage.Players, PrintedSource = damage.PrintedSource,
                TrampleExcessToController = damage.TrampleExcessToController,
            },
        EffectDef.Destroy { Who: Affected.Target target } destroy => destroy with { Who = target with { Slot = slot } },
        EffectDef.Exile { Who: Affected.Target target } exile => exile with { Who = target with { Slot = slot } },
        EffectDef.ReturnToOwnersHand { Who: Affected.Target target } bounce => bounce with { Who = target with { Slot = slot } },
        EffectDef.ReturnFromGraveyard { Who: Affected.Target target } back => back with { Who = target with { Slot = slot } },
        EffectDef.PutCounters { Who: Affected.Target target } put => put with { Who = target with { Slot = slot } },
        EffectDef.Tap { Who: Affected.Target target } tap => tap with { Who = target with { Slot = slot } },
        EffectDef.Untap { Who: Affected.Target target } untap => untap with { Who = target with { Slot = slot } },
        EffectDef.PhaseOut { Who: Affected.Target target } phase => phase with { Who = target with { Slot = slot } },
        EffectDef.RestrictCombat { Who: Affected.Target target } limit =>
            new EffectDef.RestrictCombat(target with { Slot = slot }, limit.Restrictions, limit.Duration),
        EffectDef.PlayersDraw { Who: Drawers.Target } draw => draw with { Who = new Drawers.Target(slot) },
        EffectDef.GainLife { Who: Drawers.Target } gain => gain with { Who = new Drawers.Target(slot) },
        EffectDef.Mill { Who: Drawers.Target } mill => new EffectDef.Mill(new Drawers.Target(slot), mill.Count),
        EffectDef.ModifyPt or EffectDef.GrantKeywords or EffectDef.Sequence
            when TurnChangeRows.Of(step, anySlot: true)?.Who is Affected.Target target =>
            step.ChangeAbout(target with { Slot = slot }),
        _ => null,
    };

    internal static EffectDef? Append(EffectDef step, TargetSpec spec, IGrammar grammar)
    {
        if (grammar.Targets.Count == 0)
        {
            grammar.DeclareTarget(spec);
            return step;
        }
        if (Slot(step) != 0 || At(step, grammar.Targets.Count) is not { } rebased) return null;
        grammar.DeclareTarget(spec);
        return rebased;
    }

    internal static bool StartsWithOtherTarget(string text) =>
        text.StartsWith("another target ", StringComparison.OrdinalIgnoreCase)
        || text.StartsWith("up to one other target ", StringComparison.OrdinalIgnoreCase);

    // In a later instruction "another target" compares with the earlier request (CR 115.7d);
    // an opening "another target" can still mean another object than the source.
    internal static bool BindOther(IGrammar grammar, int firstNewSlot)
    {
        if (grammar.Targets.Count == firstNewSlot || firstNewSlot == 0) return true;
        var targets = grammar.Targets;
        if (targets[firstNewSlot] is not { Rules: { NotItsSource: true } rules } other) return true;
        if (firstNewSlot != 1 || targets.Count != 2 || grammar is not Grammar.Session session
            || !IsDistinctPair(targets[0], other)) return false;
        session.UseTargets([targets[0], other with { Rules = rules with { NotItsSource = false, DistinctFromRequest = 0 } }]);
        return true;
    }

    private static bool IsDistinctPair(TargetSpec first, TargetSpec other) =>
        first is { Min: 1, Max: 1, Filter: ZoneSelector { Zone: Zones.ZoneType.Battlefield } }
        && other is { Max: 1, Filter: ZoneSelector { Zone: Zones.ZoneType.Battlefield },
            Rules: { ControlledByRequest: null, DistinctFromRequest: null } };

    internal static bool Independent(EffectDef.Instructions joined, IReadOnlyList<TargetSpec> targets)
    {
        if (joined.Steps.Count is < 2 or > 3 || targets.Count != 2 || OrderedSteps.HasPermanentRider(joined)
            || joined.Subjects.Contains(EffectDef.StepSubject.Shared)
            || targets.Any(target => target.CountIsX || target.MaximumQuantity is not null || target.Filter.ReadsAnnouncedX))
            return false;
        var declared = 0;
        foreach (var step in joined.Steps)
            if (Slot(step) is int slot && slot != declared++) return false;
        return declared == targets.Count;
    }
}
