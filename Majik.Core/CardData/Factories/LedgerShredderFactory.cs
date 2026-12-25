using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;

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

    private static readonly TriggeredAbilityDef Connive =
        new(new TriggerDef.NthSpellEachTurn(2), new EffectDef.ConniveSelf(1));

    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            name: CardName,
            manaCost: "{1}{U}",
            power: 1,
            toughness: 3,
            subtypes: new[] { CardSubtype.Bird, CardSubtype.Advisor });
        card.SetOwner(owner);
        card.SetController(owner);

        card.AddAbility(new KeywordAbility("Flying", card, owner));

        card.AddAbility(Connive.Build(card, owner));

        return card;
    }
}
