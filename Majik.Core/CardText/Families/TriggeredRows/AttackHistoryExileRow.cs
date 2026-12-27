using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>One firing for the controller's declaration (CR 508.3), with the distinct opponents attacked this turn
/// counted at resolution (CR 508.6, 608.2h). The cards can be played through the controller's next turn (CR 611.2a).</summary>
internal sealed class AttackHistoryExileRow : TriggerOwnEventRow
{
    internal const string Name = "attack-history-exile";

    internal override string Id => Name;

    internal override bool Reserves(TriggeredAbilityDef frame) => frame.Effect is EffectDef.ExileTopForPlay
        { Count: QuantityDef.OpponentsAttackedThisTurn };

    internal override bool Accepts(TriggeredAbilityDef frame) => Matches(frame);

    internal static bool Matches(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.PlayerAttacks { With: null, AtLeast: 1, ByCreatures: false, ByAnyPlayer: false,
            ByOpponent: false, AgainstEnchantedPlayer: false },
        Effect: EffectDef.ExileTopForPlay { Count: QuantityDef.OpponentsAttackedThisTurn,
            Expiry: ExilePlayExpiry.EndOfYourNextTurn, StillExiled: null, Words: { Pronoun: false, DurationElsewhere: false } },
        Targets.Count: 0, Optional: false, If: null, FunctionsIn: ZoneType.Battlefield,
        RequiredAnchor: null, EachModeOncePerTurn: false,
    };

    internal override TriggeredAbilityDef? Read(TriggeredWordsAfter words)
    {
        if (ExileTopForPlayPhrase.ReadAttackHistory(words.Effect) is not { } exile) return null;
        var frame = new TriggeredAbilityDef(words.Trigger, exile) { Word = words.Word, If = words.Condition };
        return Matches(frame) ? frame : null;
    }

    internal override string? Render(TriggeredAbilityDef frame) =>
        Matches(frame) && frame.Effect is EffectDef.ExileTopForPlay exile
            ? ExileTopForPlayPhrase.PrintAttackHistory(exile) : null;
}
