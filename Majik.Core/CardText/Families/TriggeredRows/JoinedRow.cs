using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// Two or more instructions joined in one sentence or two, done in printed order (CR 608.2c): each is a row of its own that
/// may be joined (<see cref="TriggerInstructionRow.Joins"/>). Each step has its own targets. With every chosen target
/// illegal none of them happens (CR 608.2b); with none chosen for "up to one" the others do. "You may" before them is not
/// proved.
/// </summary>
internal sealed class JoinedRow : TriggerInstructionRow
{
    internal override string Id => "joined";

    internal override bool Records(EffectDef effect) => effect is EffectDef.Instructions;
    // CR 109.5, 603.3a: fixed self-draw, discard, life loss and library looks need only the controller,
    // even when the trigger's other games use the active player or the equipped creature's damage.
    internal override bool UsesControllerAlone(EffectDef effect) => effect is EffectDef.Instructions { Steps.Count: 2 or 3 } joined
        && joined.Steps.All(step => step is EffectDef.Draw { Count: QuantityDef.Fixed }
            or EffectDef.Discard or EffectDef.SkipTurns
            or EffectDef.LoseLife { Who: LifeLosers.You, Amount: QuantityDef.Fixed }
            or EffectDef.LibraryLook { Count: QuantityDef.Fixed });

    // A fourth step needs a row with games in a longer join (CR 608.2c).
    internal override bool Matches(EffectDef effect) => effect is EffectDef.Instructions joined
        && (joined.HasNamedDiscard || !joined.Steps.Any(NeedsDiscardWitness))
        && (IsCounterThenTokens(joined) || IsCounterThenPowerTokens(joined)
            || IsCounterCastThenTokens(joined) || IsSacrificeAndEntryTokens(joined) || IsLifeThenOptionalReturn(joined)
            || IsCombatDamageTokenJoin(joined)
            || OrderedSteps.HasPermanentRider(joined)
                && joined.Steps.Count is 2 or 3
                && joined.Steps.All(step => OrderedSteps.ChangedPermanent(step) is Affected.ThisObject or Affected.Target or Affected.Each
                    || MayJoinIndependently(step))
            // The one return that joins is the dying permanent's own (CR 603.10a): it takes no target.
            || joined.Steps.All(step => step is not EffectDef.ReturnFromGraveyard { Who: not Affected.DepartedSource }
                && MayJoinIndependently(step, legacyOnly: joined.Steps.Count > 3)));

    // The trigger games cover these subjects only beside a discard. Other joins need their own proof
    // before admission, even though the same resolution order applies to them (CR 608.2c).
    private static bool NeedsDiscardWitness(EffectDef step) => step is
        EffectDef.PlayersDraw { Who: Drawers.Each }
        or EffectDef.Mill { Who: Drawers.Target or Drawers.Each { Group: not DamagedPlayers.Each } };

    // CR 608.2b–d: one target declaration for the ability and a separate choice for its second step.
    internal static bool IsLifeThenOptionalReturn(EffectDef effect) => effect is EffectDef.Instructions
    {
        Joins: [EffectDef.StepJoin.And],
        Steps: [EffectDef.GainLife { Amount: QuantityDef.Fixed { Value: > 0 } },
            EffectDef.ReturnFromGraveyard { MayReturn: true, To: ReturnTo.Hand,
                Who: Affected.Target { Slot: 0, Distributive: false, JoinedSource: null } }],
    };

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition)
    {
        var joined = (EffectDef.Instructions)effect;
        if (trigger is TriggerDef.AttacksSelf && joined.Steps is
            [EffectDef.Draw, EffectDef.PlayersDiscard { Who: Drawers.You, AtRandom: true }]) return false;
        if (joined.Steps.Any(step => step is EffectDef.DealDamage { Amount: QuantityDef.SourceCounters }))
            return condition is ConditionDef.TriggeringSpellWasKicked && joined is
            {
                Joins: [EffectDef.StepJoin.CommaThen],
                Steps: [EffectDef.PutCounters { Who: Affected.ThisObject, Count: 1 } put,
                    EffectDef.DealDamage { Players: DamagedPlayers.Opponents, Amount: QuantityDef.SourceCounters count }],
            } && put.Counter == count.Counter;
        if (IsCounterThenPowerTokens(effect))
            return trigger is TriggerDef.AttacksSelf { While: null } && condition is null;
        if (IsCounterCastThenTokens(effect))
            return trigger is TriggerDef.SpellCast { Who: TriggerPlayer.You, IsNoncreature: true, Nth: null }
                && condition is null;
        if (IsSacrificeAndEntryTokens(effect))
            return trigger is TriggerDef.ObjectEnters { OneOrMore: false, OrSelf: false } entry
                && WatchedEntryRow.NamesCreature(entry.What) && condition is null;
        if (IsCombatDamageTokenJoin(effect))
            return trigger is TriggerDef.CombatDamageSelf { To: TriggerPlayer.APlayer } && condition is null;
        if (IsLifeThenOptionalReturn(effect))
            return trigger is TriggerDef.AttachedCreatureHitsAPlayer
                { Attachment: Attachment.Equipped, Damage: DealtDamage.Combat, Damaged: TriggerPlayer.APlayer } && condition is null;
        if (joined.Steps.Any(step => step is EffectDef.BecomeForm))
            return trigger is TriggerDef.AttacksSelf && condition is null
                && joined.Steps is [EffectDef.Untap, EffectDef.BecomeForm { Subject: Affected.Target, SaysBaseSize: true }];
        if (OrderedSteps.HasPermanentRider(joined))
            return joined.Steps.All(step => step is not EffectDef.Conditional)
                && (!joined.Steps.Any(step => step is EffectDef.DelayedObjectAction) || trigger is TriggerDef.AttacksSelf);
        // The separate target requests are played on their own entry event.
        if (joined.Steps.Any(step => JoinedTargets.Slot(step) is > 0))
            return trigger is TriggerDef.EntersSelf && condition is null;
        if (joined.Steps.Any(step => step is EffectDef.ModifyPt { Who: Affected.ThisObject }))
            return trigger is TriggerDef.SpellCast { Who: TriggerPlayer.You, IsNoncreature: true }
                && condition is null && joined.Steps is [EffectDef.ModifyPt, EffectDef.LibraryLook { Operation: LibraryOperation.Scry }];
        if (joined.Steps.Any(step => step is EffectDef.GrantKeywords { Who: Affected.ThisObject { PrintedReference: not "it" } }))
            return trigger is TriggerDef.ObjectEnters { IsLandfall: true } && condition is null
                && joined.Steps is [EffectDef.GrantKeywords, EffectDef.GainLife];
        if (joined.Steps.Any(step => TurnChangeRows.Of(step) is { Who: Affected.Each }))
            return IsDrawThenGroupPump(joined) || trigger is TriggerDef.EntersSelf && condition is null
                && joined.Steps is [EffectDef.CreateCreatureTokens, var group]
                && TurnChangeRows.Of(group) is { Who: Affected.Each };
        if (joined.Steps.Any(step => step is EffectDef.ReturnToOwnersHand { Who: Affected.Target }))
            return trigger is TriggerDef.EntersSelf && condition is null
                && joined.Steps is [EffectDef.ReturnToOwnersHand, EffectDef.LibraryLook { Operation: LibraryOperation.Scry }];
        return true;
    }

    // CR 608.2c: count the same marker after placing it. Other joins keep their independent steps.
    internal static bool IsCounterThenTokens(EffectDef effect) => effect is EffectDef.Instructions
    {
        Joins: [EffectDef.StepJoin.SentenceThen],
        Steps: [EffectDef.PutCounters put, EffectDef.CreateCreatureTokens { Count: QuantityDef.SourceCounters count } tokens],
    } && SourceCountersRow.IsMarkerPlacement(put) && CreatureTokensRow.CountsSourceCounters(tokens)
        && put.Counter == count.Counter;

    // CR 601.2h, 608.2c: the captured cast receipt survives the attempt to counter its spell.
    internal static bool IsCounterCastThenTokens(EffectDef effect) => effect is EffectDef.Instructions
    {
        Joins: [EffectDef.StepJoin.Sentence],
        Steps: [EffectDef.CounterTriggeringCast
            { TargetingSpell: false, UnlessControllerDiscards: false, OrAbility: false, UnlessControllerPays: 0 },
            EffectDef.CreateCreatureTokens
            { Count: QuantityDef.TriggeringCastManaSpent { SaysCastIt: false }, CountWording: CountedTokenWording.EqualTo } tokens],
    } && CreatureTokenEffectFamily.CanWrite(tokens);

    // CR 608.2c, 608.2h: read the power after the counter, or from the departing incarnation when it left.
    internal static bool IsCounterThenPowerTokens(EffectDef effect) => effect is EffectDef.Instructions
    {
        Joins: [EffectDef.StepJoin.CommaThen],
        Steps: [EffectDef.PutCounters { Who: Affected.ThisObject, Count: 1 } put,
            EffectDef.CreateCreatureTokens { Count: QuantityDef.SourcePower, CountWording: CountedTokenWording.EqualTo } tokens],
    } && put.Counter == Counters.CounterType.PlusOnePlusOne && CreatureTokenEffectFamily.CanWrite(tokens);

    // CR 608.2c, 608.2h: even an unsuccessful sacrifice leaves the entrant's own mana value available.
    internal static bool IsSacrificeAndEntryTokens(EffectDef effect) => effect is EffectDef.Instructions
    {
        Joins: [EffectDef.StepJoin.And],
        Steps: [EffectDef.SacrificeSource { AtEndOfCombat: false }, var tokens],
    } && CreatureTokensRow.CountsEnteringCreature(tokens);

    // CR 120.8, 603.3a, 608.2c: later instructions share the combat hit's receipt even if the source leaves.
    internal static bool IsCombatDamageTokenJoin(EffectDef effect) => effect is EffectDef.Instructions
    {
        Joins: [EffectDef.StepJoin.And],
        Steps: [EffectDef.SacrificeSource { AtEndOfCombat: false },
            EffectDef.CreatePredefinedTokens { Count: QuantityDef.TriggeringCombatDamage, Creator: null }],
    } || effect is EffectDef.Instructions
    {
        Joins: [EffectDef.StepJoin.CommaThen],
        Steps: [EffectDef.CreateCreatureTokens { Count: QuantityDef.TriggeringCombatDamage, Creator: TokenCreator.Implicit },
            EffectDef.PutCounters { Who: Affected.ThisObject, Count: 1 } put],
    } && put.Counter == Counters.CounterType.PlusOnePlusOne;

    // CR 608.2c, 611.2c: take the group after the draw, even when that draw is replaced or prevented.
    internal static bool IsDrawThenGroupPump(EffectDef effect) => effect is EffectDef.Instructions
    {
        Joins: [EffectDef.StepJoin.CommaThen],
        Steps: [EffectDef.Draw { Count: QuantityDef.Fixed }, var pump],
    } && IsGroupPump(pump);

    private static bool IsGroupPump(EffectDef effect) =>
        effect is EffectDef.ModifyPt && TurnChangeRows.Of(effect) is { Who: Affected.Each, Power: >= 0, Toughness: >= 0 };

    internal static bool HasLegacySpecialStep(EffectDef step) =>
        IsGroupPump(step) || CreatureTokensRow.CountsSourceCounters(step) || CreatureTokensRow.CountsEnteringCreature(step)
        || step is EffectDef.SacrificeSource { AtEndOfCombat: false }
            or EffectDef.CreatePredefinedTokens { Count: QuantityDef.TriggeringCombatDamage, Creator: null }
            or EffectDef.CreateCreatureTokens { Count: QuantityDef.TriggeringCombatDamage, Creator: TokenCreator.Implicit }
        || step is EffectDef.CounterTriggeringCast
            { TargetingSpell: false, UnlessControllerDiscards: false, OrAbility: false, UnlessControllerPays: 0 }
        || step is EffectDef.CreateCreatureTokens { CountWording: CountedTokenWording.EqualTo,
            Count: QuantityDef.SourcePower or QuantityDef.TriggeringCastManaSpent { SaysCastIt: false } };

    // A joined effect is no step of another.
    internal static bool MayJoinIndependently(EffectDef step, bool legacyOnly = false) => step is not EffectDef.Instructions
        && (step is EffectDef.Conditional conditional
            ? MayJoinIndependently(conditional.Then, legacyOnly)
            : step is EffectDef.PlayersDraw { Who: Drawers.TriggeringPlayer, Count: QuantityDef.Fixed, CountedByDrawer: false }
                or EffectDef.DealDamage { Recipient: Affected.TriggeringPlayer, Amount: QuantityDef.Fixed, Dealer: null }
                || ((legacyOnly ? TriggerProduct.InstructionOf(step) : JoinedInstructionSteps.Trigger.Row(step)) is { } row
                    ? JoinsRow(row, JoinedTargets.Local(step), legacyOnly)
                    : JoinsWithoutARow(step)));

    private static bool JoinsRow(TriggerInstructionRow row, EffectDef local, bool legacyOnly) =>
        row.Joins(local) || !legacyOnly && (row.JoinedHosts & InstructionHost.Trigger) != 0 && row.MatchesJoined(local, InstructionHost.Trigger);

    // Discard, mill and source markers have other readers for their standalone lines.
    private static bool JoinsWithoutARow(EffectDef step) =>
        step is EffectDef.Discard or EffectDef.Mill && OrderedSteps.Independent(step)
        || SourceCountersRow.IsMarkerPlacement(step);

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets)
    {
        if (IsLifeThenOptionalReturn(effect))
            return targets is [var target] && GraveyardTargetPhrase.Print(target)
                == "up to one target creature card from your graveyard";

        var joined = (EffectDef.Instructions)effect;
        if (OrderedSteps.HasPermanentRider(joined))
            return OrderedSteps.PermanentLayoutFits(joined, targets, step => MayJoinIndependently(step));

        if (targets.Count > 1 && !JoinedTargets.Independent(joined, targets)) return false;
        var addressed = 0;
        var withDiscard = joined.HasNamedDiscard;
        for (var i = 0; i < joined.Steps.Count; i++)
        {
            var step = joined.Steps[i];
            if (!withDiscard && step is EffectDef.PlayersDraw { Who: Drawers.Target { Slot: var slot } }
                && ((uint)slot >= (uint)targets.Count || targets[slot] != TargetSpec.Opponent())) return false;
            if (JoinedInstructionSteps.Trigger.Row(step) is { } row
                && !JoinedTargets.FitsStep(joined, i, row, targets, ref addressed)) return false;
        }
        return addressed == targets.Count;
    }

    internal override TriggerOffer Needs(EffectDef effect)
    {
        var joined = (EffectDef.Instructions)effect;
        if (IsCounterThenTokens(joined) || IsCounterThenPowerTokens(joined))
            return TriggerOffer.SourcePermanent | TriggerOffer.NewToken;
        // The source is sacrificed first. Even if it stays, these entrants have mana value zero (CR 202.3a).
        if (IsSacrificeAndEntryTokens(joined)) return TriggerOffer.SourcePermanent | TriggerOffer.BattlefieldCreature;
        if (IsCounterCastThenTokens(joined)) return TriggerOffer.ExactCast | TriggerOffer.CastManaSpent | TriggerOffer.NewToken;
        if (IsCombatDamageTokenJoin(joined)) return TriggerOffer.CombatDamageAmount | TriggerOffer.SourcePermanent | TriggerOffer.NewToken;
        var needs = TriggerOffer.None;
        var it = Referent.None;
        foreach (var step in joined.Steps)
        {
            var instruction = step;
            var asks = TriggerOffer.None;
            if (step is EffectDef.Conditional conditional)
            {
                instruction = conditional.Then;
                if (conditional.Condition.AsksTheEventObject) asks |= TriggerOffer.Player;
                if (conditional.Condition is ConditionDef.SelfCounterThreshold) asks |= TriggerOffer.SourcePermanent | TriggerOffer.It;
            }
            asks |= JoinedInstructionSteps.Trigger.Row(instruction)?.Needs(JoinedTargets.Local(instruction))
                ?? (SourceCountersRow.IsMarkerPlacement(instruction) ? TriggerOffer.SourcePermanent : TriggerOffer.None);
            // An earlier step said what "it" is, not the event. The source still has to be a permanent (CR 400.7).
            if (it == Referent.Source) asks &= ~TriggerOffer.It;
            if (OrderedSteps.HasPermanentRider(joined) && OrderedSteps.ChangedPermanent(step) is Affected.ThisObject)
                asks |= TriggerOffer.SourcePermanent;
            needs |= asks;
            it = OrderedSteps.Antecedent(step, it);
        }
        return needs;
    }

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        if (!JoinedInstructionSteps.HasJoin(phrase.Text) && !phrase.Text.Contains('"')) return null;
        var before = session.Targets.Count;
        if (OrderedSteps.Read(phrase, session, JoinedInstructionSteps.Trigger) is { } joined
            && (Matches(joined) || IsDrawThenGroupPump(joined))) return joined;
        // A refused combination must leave the next reader's target slots alone.
        if (session.Targets.Count != before) session.UseTargets(session.Targets.Take(before).ToArray());
        return null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        OrderedSteps.Render((EffectDef.Instructions)effect, renderer, JoinedInstructionSteps.Trigger);
}
