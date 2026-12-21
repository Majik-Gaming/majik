using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>CR 613.4c — the threshold modifier applies while its controller has seven graveyard cards.</summary>
[CardName("Mind Drill Assailant")]
public static class MindDrillAssailantFactory
{
    public const string CardName = "Mind Drill Assailant";
    public const string Slug = "mind-drill-assailant";
    public const int ThresholdCount = 7;

    private static readonly CardDefinition Definition = CardDefinitionLoader.FromEmbeddedResource(Slug);

    public static Creature Create(Player owner)
    {
        var card = (Creature)CardDefinitionFactory.Build(Definition, owner);
        card.SetOwner(owner);
        card.SetController(owner);
        card.DefinePowerToughnessModifier(new PowerToughnessModifier(
            static ctx => IsThresholdActive(ctx.You) ? 3 : 0,
            static _ => 0)
        {
            PaymentRead = PaymentCharacteristicRead.Graveyard,
        });
        return card;
    }

    public static bool IsThresholdActive(Player controller)
    {
        ArgumentNullException.ThrowIfNull(controller);
        return controller.Zones.Graveyard.GetCards().Count() >= ThresholdCount;
    }
}
