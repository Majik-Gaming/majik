using Majik.Core.CardData.Definitions;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>CR 602.5b and 400.7: bind the shared limited self-pump frame. Madness remains
/// intrinsic to discarding the card (CR 702.35) through <see cref="Keywords.MadnessCatalog"/>.</summary>
[CardName("Blazing Rootwalla")]
public static class BlazingRootwallaFactory
{
    public const string CardName = "Blazing Rootwalla";
    public const string Slug = "blazing-rootwalla";
    public const string PumpCost = "{R}";
    public const int PowerBoost = 2;
    public const int ToughnessBoost = 0;

    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var card = (Creature)CardDefinitionFactory.Build(definition, owner);
        var pump = new PumpUntilEndOfTurnFamily.Activation(PumpCost, "This creature", PowerBoost, ToughnessBoost);
        card.AddAbility(pump.ToFrame().Bind(card, owner, pump.Render()));
        return card;
    }
}
