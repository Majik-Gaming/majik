using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>CR 613.1f and 613.4c — haste, plus trample and a modifier with delirium.</summary>
[CardName("Wildfire Wickerfolk")]
public static class WildfireWickerfolkFactory
{
    public const string CardName = "Wildfire Wickerfolk";
    public const int DeliriumThreshold = 4;
    public const string Slug = "wildfire-wickerfolk";

    private static readonly CardDefinition Definition = CardDefinitionLoader.FromEmbeddedResource(Slug);

    public static Creature Create(Player owner)
    {
        var card = (Creature)CardDefinitionFactory.Build(Definition, owner);
        card.SetOwner(owner);
        card.SetController(owner);
        card.DefinePowerToughnessModifier(PowerToughnessModifier.Each(static ctx => IsDeliriumActive(ctx.You) ? 1 : 0) with
        {
            PaymentRead = PaymentCharacteristicRead.Graveyard,
        });

        card.AddAbility(new ConditionalSelfGrant(
            new KeywordAbility("Trample", card, owner), static source => source.Controller is { } controller && IsDeliriumActive(controller),
            keyword: null, "Delirium — This creature gets +1/+1 and has trample as long as there are four or more card types among cards in your graveyard.", "Trample"));
        return card;
    }

    public static bool IsDeliriumActive(Player controller)
    {
        ArgumentNullException.ThrowIfNull(controller);
        return Majik.Core.Rules.CardTypeCount.Distinct(
            controller.Zones.Graveyard.GetCards()) >= DeliriumThreshold;
    }
}
