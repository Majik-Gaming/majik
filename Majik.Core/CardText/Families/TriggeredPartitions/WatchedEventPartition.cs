using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "Whenever [an object does something], [effect]" (CR 603.2): the product of the event rows and instruction rows
/// (<see cref="TriggerProduct"/>, the files of <c>TriggeredRows</c>). A new event or instruction is one row with its game.
/// An intervening "if" is a third side (<see cref="TriggerConditionRow"/>), asked as the ability triggers and as it
/// resolves (CR 603.4). A pair the older frame proof
/// (<see cref="TriggeredLineFamily.ProvedBefore"/>) or another partition proves stays there. A row says what targets it takes.
/// </summary>
internal sealed class WatchedEventPartition : TriggeredLinePartition
{
    internal const string Name = "watched-event";
    private const string MayWords = "you may ";

    internal override string Id => Name;

    internal override IEnumerable<string> Citations =>
        [Name, DelayedObjectActionRow.CombatTriggerProof, .. TriggerProduct.OwnEventRows.Select(row => row.Id)];

    internal override string CitationOf(TriggeredAbilityDef frame) => DelayedObjectActionRow.HasCombatTriggerProof(frame)
        ? DelayedObjectActionRow.CombatTriggerProof : TriggerProduct.OwnEventRowOf(frame)?.Id ?? Name;

    internal static bool Watches(TriggerDef trigger) => TriggerProduct.EventOf(trigger) is not null;

    // An event no other reader has reserves every frame of a row's record, proved or not. The others have several owners,
    // so the product owns a frame only where the rows allow it and nothing older proves it.
    internal override bool Owns(TriggeredAbilityDef frame)
    {
        if (KickedEntryTokenFamily.Owns(frame)) return false;
        if (TriggerProduct.OwnEventRowOf(frame) is not null) return true;
        if (TriggerProduct.EventOf(frame.When) is not { } on) return false;
        var mine = on.ReservesRecords && TriggerProduct.IsRecord(frame.Effect)
            || TriggerProduct.InstructionFor(frame) is { } then
                && TriggerProduct.Allows(on, frame.When, then, frame.Effect, frame.Targets, frame.If);
        // A frame another line family writes stays its own.
        if (!mine || TriggeredLineFamily.ProvedBefore(frame) || CastTokenOrCountersLineFamily.IsCreatureBeast(frame)
            || CastTokenOrCountersLineFamily.IsNoncreatureCounters(frame))
            return false;
        foreach (var partition in All)
            if (partition != this && partition.Owns(frame)) return false;
        return true;
    }

    internal override bool RequiresCreatureFor(TriggeredAbilityDef frame) =>
        TriggerProduct.OwnEventRowOf(frame)?.RequiresCreature ?? frame.Effect is EffectDef.Goad { IsConditionalPair: true } or EffectDef.ShareKeywords { Recipients: Affected.ThisObject };

    internal override bool Accepts(TriggeredAbilityDef frame) =>
        TriggerProduct.OwnEventRowOf(frame) is { } row ? row.Accepts(frame) : Matches(frame);

    /// <summary>The rows hold the frame and their games play it.</summary>
    internal static bool Matches(TriggeredAbilityDef frame) =>
        frame is { RequiredAnchor: null }
        && !KickedEntryTokenFamily.Owns(frame)
        && SelfCombatDamageRow.MatchesWording(frame.When, frame.Effect)
        && !BorrowedQuotedTriggerRow.IsUnprovedVariant(frame.Effect)
        && (!DelayedObjectActionRow.HasCombatTriggerProof(frame) || frame is { If: null, Optional: false })
        && TriggerProduct.EventOf(frame.When) is { } on && frame.FunctionsIn == on.ZoneFor(frame.Effect)
        && (on.FunctionsIn != Zones.ZoneType.Graveyard || frame.When is not TriggerDef.ObjectLeaves
            || frame.If is ConditionDef.SourceInZone { Zone: Zones.ZoneType.Graveyard })
        && (frame.If is null || TriggerProduct.Asks(on, frame.When, frame.If))
        && TriggerProduct.InstructionFor(frame) is { } then
        && TriggerProduct.Allows(on, frame.When, then, frame.Effect, frame.Targets, frame.If)
        && (!frame.Optional || frame.When is not TriggerDef.ControlState && (then.MayBeOptionalIn(frame) || IsOptionalHitToken(frame)))
        && (frame.Effect is not EffectDef.ShareKeywords || frame is { If: null, Word: null })
        && (frame.Effect is not EffectDef.Goad { IsConditionalPair: true }
            || frame is { If: null, EachModeOncePerTurn: false })
        && (!JoinedRow.IsCounterThenTokens(frame.Effect) || frame is { If: null, When:
            TriggerDef.SpellCast { Who: TriggerPlayer.You, Spell: null, Nth: 2 }
            or TriggerDef.YourStep { Step: StateMachine.StepStateType.Upkeep } });

    internal static bool IsOptionalHitToken(TriggeredAbilityDef frame) =>
        frame.When is TriggerDef.ObjectHitsAPlayer or TriggerDef.YourCreatureSubtypeHitsAPlayer
        && frame.Effect is EffectDef.CreateCreatureTokens { Count: QuantityDef.Fixed, Abilities.Count: 0, Fate: null };

    internal static (TriggeredAbilityDef Node, IReadOnlyList<TargetSpec> Targets)? Read(
        Phrase phrase, Grammar.Session session, TriggerDef trigger, string effect, string? word, ConditionDef? condition = null)
    {
        trigger = WatchedDepartureRow.WithSourceZone(trigger, condition);
        // A "you may" that is part of an instruction's record leaves the frame's own slot empty.
        var own = effect.StartsWith(MayWords, StringComparison.Ordinal)
            ? TriggerProduct.ReadOwnMay(TriggerProduct.EffectWords(effect, phrase.Card, trigger, condition), session) : null;
        var optional = own is null && effect.StartsWith(MayWords, StringComparison.Ordinal);
        var words = optional ? effect[MayWords.Length..] : effect;
        var optionalGain = optional && words.StartsWith("gain ", StringComparison.Ordinal);
        var body = TriggerProduct.EffectWords(words, phrase.Card, trigger, condition);
        var on = TriggerProduct.EventOf(trigger);
        var read = own ?? (optionalGain ? GainLifeEffectFamily.ReadFixed(words, session, optional: true) : null)
            ?? (optional && words.StartsWith(GoadKeywordCase.Word, StringComparison.Ordinal)
                ? TriggerProduct.ReadExposed(body, session, trigger) : null)
            ?? on?.ReadSourceInstruction(words)
            ?? (optional ? CountedAmountRow.ReadCounted(body, session) : null)
            ?? TriggerProduct.ReadOwnWords(body, session)
            ?? session.Read<EffectDef>(NodeKind.Effect, body)
            ?? session.Read<EffectDef>(NodeKind.Effect, body with { Text = SliceInfo.Sentence(words) })
            ?? TriggerProduct.ReadExposed(body, session, trigger);
        if (condition is ConditionDef.NoManaSpentOnTriggeringSpell && trigger is not TriggerDef.SpellCast) return null;
        if (condition is ConditionDef.TriggeringSpellWasKicked && (on is null || !TriggerProduct.Asks(on, trigger, condition)))
            return null;
        // A syntax reader can recognize an instruction the event does not supply. Reject it before
        // constructing a frame, whose constructor checks the instruction's event operands.
        if (read is null || optional && read is EffectDef.GainLife && !optionalGain
            || (read.EventAmountNeeds & TriggerOffer.CastKickerAmount) == TriggerOffer.CastKickerAmount
            && trigger is not TriggerDef.SpellCast { KickedOnly: true }
            || on?.AcceptsInstruction(trigger, read) == false
            && TriggerProduct.InstructionOf(read)?.UsesControllerAlone(read) != true
            && !ControlledCreatureGroupCountersRow.IsPlacement(read)) return null;
        var targets = session.Targets.ToArray();
        var frame = new TriggeredAbilityDef(trigger, read, new Seq<TargetSpec>(targets))
        {
            Word = word,
            If = condition,
            Optional = optional,
            FunctionsIn = on?.ZoneFor(read) ?? Zones.ZoneType.Battlefield,
        };
        return Matches(frame) || MarkerCounterRow.AcceptsBesideItsEvents(frame) ? (frame, targets) : null;
    }
}
