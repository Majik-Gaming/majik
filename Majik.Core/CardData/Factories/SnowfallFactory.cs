using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardData.Factories;

[CardName("Snowfall")]
public static class SnowfallFactory
{
    private static readonly ImmutableArray<ManaCost> IslandOutputs = [ManaCost.Zero, ManaCost.Parse("{U}")];
    private static readonly ImmutableArray<ManaCost> SnowIslandOutputs = [.. IslandOutputs, ManaCost.Parse("{U}{U}")];

    public static Enchantment Create(Player owner)
    {
        var card = new Enchantment("Snowfall", "{2}{U}");
        card.SetOwner(owner);
        card.SetController(owner);
        card.AddAbility(TappedForManaAbility.ForLandSubtype(card, owner, CardSubtype.Island,
            IslandOutputs, SnowIslandOutputs, SpendRestriction.CumulativeUpkeepOnly));
        return card;
    }
}
