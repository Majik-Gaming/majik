using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>CR 613.1f and 613.4c — lifelink, plus flying and a modifier at 30 life.</summary>
[CardName("Serra Ascendant")]
public static class SerraAscendantFactory
{
    public const string CardName = "Serra Ascendant";
    public const string Slug = "serra-ascendant";
    public const int Power = 1;
    public const int Toughness = 1;
    public const int LifeThreshold = 30;
    public const int BonusPower = 5;
    public const int BonusToughness = 5;

    private static readonly CardDefinition Definition = CardDefinitionLoader.FromEmbeddedResource(Slug);

    public static Creature Create(Player owner)
    {
        var card = (Creature)CardDefinitionFactory.Build(Definition, owner);
        card.DefinePowerToughnessModifier(PowerToughnessModifier.Each(static ctx => HasLifeThreshold(ctx.You) ? BonusPower : 0) with
        {
            PaymentRead = PaymentCharacteristicRead.Life,
        });

        card.AddAbility(new KeywordAbility("Lifelink", card, owner));

        card.AddAbility(new ConditionalSelfGrant(
            new KeywordAbility("Flying", card, owner), static source => source.Controller is { } controller && HasLifeThreshold(controller),
            keyword: null, "As long as you have 30 or more life, this creature gets +5/+5 and has flying.", "Flying"));
        return card;
    }

    public static bool HasLifeThreshold(Player controller)
    {
        ArgumentNullException.ThrowIfNull(controller);
        return controller.LifeTotal >= LifeThreshold;
    }
}
