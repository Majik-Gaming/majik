using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>CR 613.4c — this creature gets +1/+1 while you control another artifact.</summary>
[CardName("Court Homunculus")]
public static class CourtHomunculusFactory
{
    public const string CardName = "Court Homunculus";
    public const string PrintedManaCost = "{W}";
    public const int Power = 1;
    public const int Toughness = 1;
    public const int Bonus = 1;

    public static Creature Create(Player owner)
    {
        var card = new Creature(CardName, PrintedManaCost, Power, Toughness, subtypes: [CardSubtype.Homunculus]);
        card.AddCardType(CardType.Artifact);
        card.SetOwner(owner);
        card.SetController(owner);
        card.DefinePowerToughnessModifier(PowerToughnessModifier.Each(static ctx => ControlsAnotherArtifact(ctx.You, ctx.Self) ? Bonus : 0) with
        {
            PaymentRead = PaymentCharacteristicRead.OtherArtifacts,
        });
        return card;
    }

    public static bool ControlsAnotherArtifact(Player controller, Permanent source)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(source);

        foreach (var c in controller.Zones.Battlefield.GetCards())
        {
            if (ReferenceEquals(c, source)) continue;
            if (CurrentTypes.HasType(c, CardType.Artifact)) return true;
        }
        return false;
    }
}
