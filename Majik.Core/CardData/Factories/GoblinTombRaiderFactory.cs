using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>CR 613.1f and 613.4c — this creature gets +1/+0 and has haste while you control an artifact.</summary>
[CardName("Goblin Tomb Raider")]
public static class GoblinTombRaiderFactory
{
    public const string CardName = "Goblin Tomb Raider";
    public const string Slug = "goblin-tomb-raider";
    public const int Power = 1;
    public const int Toughness = 2;
    public const int ArtifactBonusPower = 1;
    public const int ArtifactBonusToughness = 0;

    private static readonly CardDefinition Definition = CardDefinitionLoader.FromEmbeddedResource(Slug);

    public static Creature Create(Player owner)
    {
        var card = (Creature)CardDefinitionFactory.Build(Definition, owner);
        card.DefinePowerToughnessModifier(new PowerToughnessModifier(
            static ctx => ControlsArtifact(ctx.You) ? ArtifactBonusPower : 0,
            static _ => 0)
        {
            PaymentRead = PaymentCharacteristicRead.Artifacts,
        });

        card.AddAbility(new ConditionalSelfGrant(
            new KeywordAbility("Haste", card, owner), static source => source.Controller is { } controller && ControlsArtifact(controller),
            keyword: null, "As long as you control an artifact, this creature gets +1/+0 and has haste.", "Haste")
        {
            PaymentRead = PaymentCharacteristicRead.Artifacts,
        });
        return card;
    }

    public static bool ControlsArtifact(Player controller)
    {
        ArgumentNullException.ThrowIfNull(controller);
        foreach (var c in controller.Zones.Battlefield.GetCards())
        {
            if (CurrentTypes.HasType(c, CardType.Artifact)) return true;
        }
        return false;
    }
}
