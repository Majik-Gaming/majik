using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>Honored Crop-Captain uses the printed trigger frame for the game and its copies (CR 603.3, 113.7a).</summary>
[CardName("Honored Crop-Captain")]
public static class HonoredCropCaptainFactory
{
    public const string CardName = "Honored Crop-Captain";
    public const string Slug = "honored-crop-captain";

    /// <summary>+1/+0 to each other attacking creature.</summary>
    public const int PumpPower = 1;
    public const int PumpToughness = 0;

    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var card = (Creature)CardDefinitionFactory.Build(definition, owner);
        var creatures = Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.Attacking & ObjectFilter.Other);
        var attack = new TriggeredAbilityDef(new TriggerDef.AttacksSelf("this creature"),
            new EffectDef.ModifyPt(new Affected.Each(creatures), new QuantityDef.Fixed(PumpPower),
                new QuantityDef.Fixed(PumpToughness), DurationDef.UntilEndOfTurn));
        card.AddAbility(attack.Build(card, owner));
        return card;
    }
}
