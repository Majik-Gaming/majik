using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>A turn change on the individual creature declared as an attacker (CR 508.3a, 400.7).
/// The count is an instruction of this event, proved on the current attack (CR 508.4, 608.2h).</summary>
internal sealed class AttackerPumpRow : TriggerOwnEventRow
{
    internal const string Name = "attacker-pump";
    private const string SharedPrefix = "it gets +1/+0 until end of turn for each ";
    private static readonly ObjectFilter Creature = ObjectFilter.Is(CardType.Creature);

    internal override string Id => Name;

    internal override bool Reserves(TriggeredAbilityDef frame) => MatchesAttacker(frame.When)
        && frame.Effect is EffectDef.ModifyPt { Who: Affected.TriggeringPermanent };

    internal override bool Accepts(TriggeredAbilityDef frame) => PumpOf(frame) is not null;

    internal static bool MatchesAttacker(TriggerDef trigger) => trigger is TriggerDef.ObjectAttacks
        { Host: null, Whose: TriggerPlayer.You, Goaded: false } attack && attack.What == Creature;

    internal static EffectDef.ModifyPt? PumpOf(TriggeredAbilityDef frame) =>
        MatchesAttacker(frame.When) && frame is
        {
            Effect: EffectDef.ModifyPt
            {
                Who: Affected.TriggeringPermanent { PrintedReference: null },
                Power: QuantityDef.Fixed { Value: > 0 } or QuantityDef.OtherAttackingCreaturesSharingType,
                Toughness: QuantityDef.Fixed { Value: >= 0 },
                DurationFirst: false,
            } pump,
            Targets.Count: 0, Optional: false, If: null, Word: null, FunctionsIn: ZoneType.Battlefield,
            RequiredAnchor: null, EachModeOncePerTurn: false,
        } && pump.Duration == DurationDef.UntilEndOfTurn
            && (pump.Power is QuantityDef.Fixed || pump.Toughness.Printed == 0) ? pump : null;

    internal override TriggeredAbilityDef? Read(TriggeredWordsAfter words)
    {
        if (!MatchesAttacker(words.Trigger) || words.Word is not null || words.Condition is not null
            || !words.Effect.StartsWith("it gets +", StringComparison.Ordinal)) return null;
        var pump = words.Effect == SharedPrefix + QuantityDef.OtherAttackingCreaturesSharingType.Noun
            ? new EffectDef.ModifyPt(new Affected.TriggeringPermanent(), new QuantityDef.OtherAttackingCreaturesSharingType(),
                QuantityDef.Of(0), DurationDef.UntilEndOfTurn)
            : Grammar.Engine.Start(words.Phrase.Card).Read<EffectDef.ModifyPt>(NodeKind.Effect,
                new Phrase(words.Effect, words.Phrase.Card, Referent.TriggeringPermanent));
        if (pump is null) return null;
        var frame = new TriggeredAbilityDef(words.Trigger, pump);
        return Accepts(frame) ? frame : null;
    }

    internal override string? Render(TriggeredAbilityDef frame) =>
        PumpOf(frame)?.Power is QuantityDef.OtherAttackingCreaturesSharingType
            ? SharedPrefix + QuantityDef.OtherAttackingCreaturesSharingType.Noun : null;
}
