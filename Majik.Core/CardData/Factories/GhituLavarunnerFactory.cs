using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>CR 613.1f and 613.4c — a modifier and haste while your graveyard has at least two spells.</summary>
[CardName("Ghitu Lavarunner")]
public static class GhituLavarunnerFactory
{
    public const string CardName = "Ghitu Lavarunner";
    public const string Slug = "ghitu-lavarunner";
    public const int Threshold = 2;
    public const int BonusPower = 1;

    private static readonly CardDefinition Definition = CardDefinitionLoader.FromEmbeddedResource(Slug);

    public static Creature Create(Player owner)
    {
        var card = (Creature)CardDefinitionFactory.Build(Definition, owner);
        card.SetOwner(owner);
        card.SetController(owner);
        card.DefinePowerToughnessModifier(new PowerToughnessModifier(
            static ctx => SpellThreshold(ctx.You) ? BonusPower : 0,
            static _ => 0)
        {
            PaymentRead = PaymentCharacteristicRead.Graveyard,
        });

        card.AddAbility(new ConditionalSelfGrant(
            new KeywordAbility("Haste", card, owner), static source => source.Controller is { } controller && SpellThreshold(controller),
            keyword: null, "As long as there are two or more instant and/or sorcery cards in your graveyard, this creature gets +1/+0 and has haste.", "Haste")
        {
            PaymentRead = PaymentCharacteristicRead.Graveyard,
        });
        return card;
    }

    private static bool SpellThreshold(Player player) =>
        CountInstantsAndSorceries(player.Zones.Graveyard.GetCards(), player) >= Threshold;

    public static int CountInstantsAndSorceries(IEnumerable<ICard> cards, Player owner)
    {
        ArgumentNullException.ThrowIfNull(cards);
        ArgumentNullException.ThrowIfNull(owner);

        var count = 0;
        foreach (var card in cards)
        {
            if (!ReferenceEquals(card.Owner, owner)) continue;
            if (CurrentCharacteristics.HasType(card, CardType.Instant) || CurrentCharacteristics.HasType(card, CardType.Sorcery)) count++;
        }
        return count;
    }
}
