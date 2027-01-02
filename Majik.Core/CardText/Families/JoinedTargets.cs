using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Each independent occurrence of "target" declares a request in printed order (CR 115.3, 601.2c).
/// Rows that read a whole instruction in isolation describe its target as slot zero.
/// <para>Two requests can name the same object. A later "another target" excludes what the earlier request chose, also when
/// a copy chooses new targets (CR 115.7d, 707.10c). With every chosen target illegal nothing happens; otherwise each
/// instruction uses its own targets that are left (CR 608.2b). A group stated in a sentence of its own is gathered when that
/// instruction begins, so it includes a token an earlier one created (CR 608.2c, 611.2c).</para></summary>
internal static class JoinedTargets
{
    internal static int? Slot(EffectDef step) => step.JoinedTargetSlot;

    internal static EffectDef Local(EffectDef step) =>
        Slot(step) is > 0 ? At(step, 0) ?? step : step;

    private static EffectDef? At(EffectDef step, int slot) => step.AtJoinedTarget(slot)
        ?? (step is EffectDef.ModifyPt or EffectDef.GrantKeywords or EffectDef.Sequence
            && TurnChangeRows.Of(step, anySlot: true)?.Who is Affected.Target target
            ? step.ChangeAbout(target with { Slot = slot }) : null);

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
        first is { Min: 1, Max: 1, Rules.NotItsSource: false, Filter: ZoneSelector firstZone }
        && other is { Max: 1, Filter: ZoneSelector secondZone,
            Rules: { ControlledByRequest: null, DistinctFromRequest: null } }
        && (firstZone is ZoneSelector { Zone: Zones.ZoneType.Battlefield } && secondZone is ZoneSelector { Zone: Zones.ZoneType.Battlefield }
            || firstZone.IsOwnedGraveyard && secondZone.IsOwnedGraveyard);

    // A dependent player step uses a request already made by an earlier step (CR 115.1, 608.2c).
    internal static bool FitsStep(EffectDef.Instructions joined, int index, TriggerInstructionRow row,
        IReadOnlyList<TargetSpec> targets, ref int addressed)
    {
        var step = joined.Steps[index];
        var local = Local(step);
        if (row.TakesJoined(local, [])) return true;
        if (joined.Subjects.Count != 0
            && joined.Subjects[index] is EffectDef.StepSubject.Shared or EffectDef.StepSubject.ThatPlayer)
            return step.TargetPlayerSlot is int slot && (uint)slot < (uint)addressed
                && JoinedInstructionSteps.TakesSlot(row, local, targets[slot]);
        return addressed < targets.Count && JoinedInstructionSteps.TakesSlot(row, local, targets[addressed++]);
    }

    internal static bool Independent(EffectDef.Instructions joined, IReadOnlyList<TargetSpec> targets)
    {
        if (joined.Steps.Count is < 2 or > 3 || targets.Count != 2 || OrderedSteps.HasPermanentRider(joined)
            || joined.Subjects.Any(subject => subject is EffectDef.StepSubject.Shared or EffectDef.StepSubject.ThatPlayer)
            || targets.Any(target => target.CountIsX || target.MaximumQuantity is not null || target.Filter.ReadsAnnouncedX))
            return false;
        var declared = 0;
        foreach (var step in joined.Steps)
            if (Slot(step) is int slot && (slot != declared++ || slot > 0 && At(step, slot) is null)) return false;
        return declared == targets.Count;
    }
}
