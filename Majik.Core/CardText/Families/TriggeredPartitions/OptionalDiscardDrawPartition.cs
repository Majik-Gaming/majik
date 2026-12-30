using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>CR 118.12, 603.5. One discard paid during resolution followed by the fixed draw for each supported firing.</summary>
internal sealed class OptionalDiscardDrawPartition : TriggeredLinePartition
{
    internal const string Name = "optional-discard-draw";

    internal override string Id => Name;
    internal override bool Owns(TriggeredAbilityDef frame) => frame.Effect is EffectDef.OptionalDiscardDraw;
    internal override bool Accepts(TriggeredAbilityDef frame) => Matches(frame);

    // The payment itself prompts at resolution. There is no separate trigger may, condition, or target.
    internal static bool Matches(TriggeredAbilityDef frame) =>
        frame is { If: null, Optional: false, Word: null, RequiredAnchor: null, Targets.Count: 0, FunctionsIn: ZoneType.Battlefield } && frame is
        {
            When: TriggerDef.SpellCast
                { Who: TriggerPlayer.You, Spell: CostSpellFilter.Type { Value: CardType.Creature }, ManaValue: null },
            Effect: EffectDef.OptionalDiscardDraw { Then.Count: QuantityDef.Fixed { Value: 1 } },
        } or
        {
            When: TriggerDef.EntersSelf { PrintedReference: "this enchantment" },
            Effect: EffectDef.OptionalDiscardDraw { Then.Count: QuantityDef.Fixed { Value: 2 } },
        };
}
