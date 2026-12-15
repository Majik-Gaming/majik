using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>The printed creature and its static Bloodthirst ability (CR 702.54).</summary>
[CardName("Gorehorn Minotaurs")]
public static class GorehornMinotaursFactory
{
    public const string CardName = "Gorehorn Minotaurs";
    public const string PrintedManaCost = "{2}{R}{R}";
    public const int Power = 3;
    public const int Toughness = 3;
    public const int BloodthirstAmount = 2;

    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var card = new Creature(CardName, PrintedManaCost, Power, Toughness, subtypes: [CardSubtype.Minotaur, CardSubtype.Warrior]);
        card.SetOwner(owner);
        card.SetController(owner);
        card.AddAbility(BloodthirstReplacement.Marker(card, owner, BloodthirstAmount));
        return card;
    }
}
