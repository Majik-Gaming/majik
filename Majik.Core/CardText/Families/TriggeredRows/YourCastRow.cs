using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>A spell cast by you, an opponent or any player (CR 601.2i, 603.2).
/// An ordinal limits when the cast matches. The other-caster heads offer the caster.</summary>
internal sealed class YourCastRow : TriggerEventRow
{
    internal override string Id => "your-cast";

    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.NewToken | TriggerOffer.Source
        | TriggerOffer.SourcePermanent | TriggerOffer.Once | TriggerOffer.CastManaSpent | TriggerOffer.CastSpellTypes
        | (trigger is TriggerDef.SpellCast { KickedOnly: true } ? TriggerOffer.CastKickerAmount
            : trigger is TriggerDef.SpellCast { TargetsAtCast: TriggerDef.SpellCast.AnnouncedTargetTest.OneOrMoreWithCount }
            ? TriggerOffer.CastTargetCountAmount : TriggerOffer.SpellManaValueAmount)
        | (trigger is TriggerDef.SpellCast { Who: not TriggerPlayer.You } ? TriggerOffer.Player : TriggerOffer.None);

    internal override bool Matches(TriggerDef trigger) => trigger is TriggerDef.SpellCast;
}
