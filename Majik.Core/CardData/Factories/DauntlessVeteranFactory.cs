using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>Dauntless Veteran uses the printed trigger frame for the game and its copies (CR 603.3, 113.7a).</summary>
[CardName("Dauntless Veteran")]
public static class DauntlessVeteranFactory
{
    public const string CardName = "Dauntless Veteran";
    public const string Slug = "dauntless-veteran";
    public const int PumpPower = 1;
    public const int PumpToughness = 1;

    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var card = (Creature)CardDefinitionFactory.Build(definition, owner);
        var creatures = Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl);
        var attack = new TriggeredAbilityDef(new TriggerDef.AttacksSelf("this creature"),
            new EffectDef.ModifyPt(new Affected.Each(creatures), new QuantityDef.Fixed(PumpPower),
                new QuantityDef.Fixed(PumpToughness), DurationDef.UntilEndOfTurn));
        card.AddAbility(attack.Build(card, owner));
        return card;
    }
}
