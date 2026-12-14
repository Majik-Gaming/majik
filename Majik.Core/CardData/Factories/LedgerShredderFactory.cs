using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Ledger Shredder — {1}{U} Creature — Bird Advisor 1/3.
///   "Flying
///    Whenever a player casts their second spell each turn, this creature
///    connives."
///
/// The condition reads each player's turn history
/// (<see cref="Triggers.OnAnyPlayerCastsTheirNthSpellEachTurn"/>), whether or
/// not the Shredder saw the first spell.
/// </summary>
[CardName("Ledger Shredder")]
public static class LedgerShredderFactory
{
    public const string CardName = "Ledger Shredder";

    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            name: CardName,
            manaCost: "{1}{U}",
            power: 1,
            toughness: 3,
            subtypes: new[] { CardSubtype.Bird, CardSubtype.Advisor });
        Permanent abilitySource = card;
        card.SetOwner(owner);
        card.SetController(owner);

        card.AddAbility(new KeywordAbility("Flying", card, owner));

        var connive = new Effect(
            $"{CardName}: this creature connives",
            _ => Fx.ConniveAsync(abilitySource));

        card.AddAbility(new TriggeredAbility(
            source: card,
            controller: owner,
            condition: Triggers.OnAnyPlayerCastsTheirNthSpellEachTurn(2),
            effects: new IEffect[] { connive },
            activeZones: new[] { ZoneType.Battlefield }));

        return card;
    }
}
