using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>The printed creature and its static Bloodthirst ability (CR 702.54).</summary>
[CardName("Bloodrage Vampire")]
public static class BloodrageVampireFactory
{
    public const string CardName = "Bloodrage Vampire";
    public const string PrintedManaCost = "{2}{B}";
    public const int Power = 3;
    public const int Toughness = 1;
    public const int BloodthirstAmount = 1;

    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var card = new Creature(CardName, PrintedManaCost, Power, Toughness, subtypes: [CardSubtype.Vampire]);
        card.SetOwner(owner);
        card.SetController(owner);
        card.AddAbility(BloodthirstReplacement.Marker(card, owner, BloodthirstAmount));
        return card;
    }
}
