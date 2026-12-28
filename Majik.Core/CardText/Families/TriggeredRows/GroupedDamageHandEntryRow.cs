using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>"Whenever one or more (creature type)s you control deal combat damage to a player, you may put a permanent card
/// with mana value less than or equal to that damage from your hand onto the battlefield." The bound, "that damage", is no
/// wording of <see cref="HandEntryEffectFamily"/>, so the row holds the sentence.</summary>
internal sealed class GroupedDamageHandEntryRow : TriggerOwnEventRow
{
    internal const string Name = "grouped-damage-hand-entry";
    internal const string Instruction =
        "you may put a permanent card with mana value less than or equal to that damage from your hand onto the battlefield";

    internal override string Id => Name;

    internal override bool Reserves(TriggeredAbilityDef frame) =>
        frame.Effect is EffectDef.MayPutFromHand { MaximumManaValue: QuantityDef.TriggeringCombatDamage };

    internal override bool Accepts(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.YourCreatureSubtypeGroupHitsAPlayer { To: TriggerPlayer.APlayer },
        Effect: EffectDef.MayPutFromHand
        {
            What: CostSpellFilter.PermanentCard, MaximumManaValue: QuantityDef.TriggeringCombatDamage,
            StampsEntry: false, EntersTapped: false, EntersTappedAndAttacking: false, MaximumCount: null,
            AdditionalCounters.Count: 0, HasteDuration: null,
        },
        Targets.Count: 0, Word: null, Optional: false, If: null,
        FunctionsIn: ZoneType.Battlefield, RequiredAnchor: null,
    };

    internal override TriggeredAbilityDef? Read(TriggeredWordsAfter words)
    {
        if (words.Trigger is not TriggerDef.YourCreatureSubtypeGroupHitsAPlayer { To: TriggerPlayer.APlayer }
            || words.Word is not null || words.Condition is not null || words.Effect != Instruction) return null;
        var frame = new TriggeredAbilityDef(words.Trigger,
            new EffectDef.MayPutFromHand(new CostSpellFilter.PermanentCard(), new QuantityDef.TriggeringCombatDamage()));
        return Accepts(frame) ? frame : null;
    }

    internal override string? Render(TriggeredAbilityDef frame) => Accepts(frame) ? Instruction : null;
}
