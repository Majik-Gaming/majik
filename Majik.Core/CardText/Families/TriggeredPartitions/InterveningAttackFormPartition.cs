using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

internal sealed class InterveningAttackFormPartition : TriggeredLinePartition
{
    internal const string Name = "intervening-attack-creature-form";
    internal override string Id => Name;
    internal override bool RequiresCreature => true;

    internal override bool Owns(TriggeredAbilityDef frame) =>
        frame.Effect is EffectDef.BecomeForm { UntilEndOfTurn: true, SaysBaseSize: false, Subject: null };
    internal override bool Accepts(TriggeredAbilityDef frame) => MatchesForm(frame);

    // CR 603.4: the firing's controller must control at least three Dragons at declaration and at resolution.
    internal static bool MatchesForm(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.AttacksSelf { While: null, PrintedReference: var self },
        If: ConditionDef.YouControlAtLeast { Count: 3, Filter: ObjectFilter.HasCardSubtype { Subtype: CardSubtype.Dragon } },
        Effect: EffectDef.BecomeForm
        {
            UntilEndOfTurn: true, Type: null, Subtypes: [CardSubtype.Dragon], Keywords: ["Flying"],
            Power: QuantityDef.Fixed { Value: 5 }, Toughness: QuantityDef.Fixed { Value: 5 },
        } form,
        Targets.Count: 0, Word: null, Optional: false,
    } && self == form.PrintedReference;
}
