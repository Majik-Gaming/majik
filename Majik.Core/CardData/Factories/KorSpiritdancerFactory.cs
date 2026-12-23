using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Kor Spiritdancer — {1}{W} Creature — Kor Wizard 0/2.
///   "This creature gets +2/+2 for each Aura attached to it.
///    Whenever you cast an Aura spell, you may draw a card."
/// </summary>
[CardName("Kor Spiritdancer")]
public static class KorSpiritdancerFactory
{
    public const string CardName = "Kor Spiritdancer";
    public const string Slug = "kor-spiritdancer";

    public static Creature Create(CardBuildContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var card = Create(ctx.Owner);
        ctx.ContinuousEffectWhileOnBattlefield(card, static card => PtEffects.ForEach(
            card,
            Quantity.Count(Selector.Permanents(ObjectFilter.Is(CardSubtype.Aura) & ObjectFilter.AttachedToSource)),
            power: 2, toughness: 2));
        return card;
    }

    /// <summary>The card with no game: the static ability applies to nothing.</summary>
    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var card = (Creature)CardDefinitionFactory.Build(CardDefinitionLoader.FromEmbeddedResource(Slug), owner);
        // CR 601.2i, 603.3: the cast line as the trigger product reads it (#350947752).
        var cast = new TriggeredAbilityDef(
            new TriggerDef.SpellCast(TriggerPlayer.You, new CostSpellFilter.Subtype(CardSubtype.Aura)),
            new EffectDef.Draw(new QuantityDef.Fixed(1)))
        { Optional = true };
        card.AddAbility(cast.Build(card, owner));

        return card;
    }
}
