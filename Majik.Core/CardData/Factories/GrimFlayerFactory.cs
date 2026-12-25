using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>CR 613.4c — a delirium modifier alongside trample and the printed combat-damage trigger.</summary>
[CardName("Grim Flayer")]
public static class GrimFlayerFactory
{
    public const string CardName = "Grim Flayer";
    public const int SurveilCount = 3;
    public const int DeliriumThreshold = 4;

    private static readonly CardDefinition Definition = CardDefinitionLoader.FromEmbeddedResource("grim-flayer");

    public static Creature Create(Player owner)
    {
        var card = (Creature)CardDefinitionFactory.Build(Definition, owner);
        card.SetOwner(owner);
        card.SetController(owner);
        card.DefinePowerToughnessModifier(PowerToughnessModifier.Each(static ctx => IsDeliriumActive(ctx.You) ? 2 : 0) with
        {
            PaymentRead = PaymentCharacteristicRead.Graveyard,
        });

        card.AddAbility(new KeywordAbility("Trample", card, owner));
        return card;
    }

    public static bool IsDeliriumActive(Player controller)
    {
        ArgumentNullException.ThrowIfNull(controller);
        return Majik.Core.Rules.CardTypeCount.Distinct(
            controller.Zones.Graveyard.GetCards()) >= DeliriumThreshold;
    }
}
