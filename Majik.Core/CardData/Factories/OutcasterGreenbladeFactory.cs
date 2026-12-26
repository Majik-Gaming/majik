using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>CR 603.6a and 613.4c — a basic land or Desert search and a modifier for each Desert you control.</summary>
[CardName("Outcaster Greenblade")]
public static class OutcasterGreenbladeFactory
{
    public const string CardName = "Outcaster Greenblade";
    public const string Slug = "outcaster-greenblade";

    private static readonly CardDefinition Definition = CardDefinitionLoader.FromEmbeddedResource(Slug);

    public static Creature Create(Player owner)
    {
        var card = (Creature)CardDefinitionFactory.Build(Definition, owner);
        card.SetOwner(owner);
        card.SetController(owner);
        card.DefinePowerToughnessModifier(PowerToughnessModifier.Each(static ctx => CountDeserts(ctx.You)) with
        {
            PaymentRead = PaymentCharacteristicRead.Subtype(CardSubtype.Desert),
        });

        Permanent source = card;
        var search = new Effect("Search for a basic land or Desert", async ctx =>
            await LibrarySearch.RevealToHandAndShuffleAsync(ctx, ctx.You(ctx.Source ?? source),
                static card => (CurrentCharacteristics.HasType(card, CardType.Land) && CurrentCharacteristics.HasSupertype(card, CardSupertype.Basic))
                    || CurrentCharacteristics.HasSubtype(card, CardSubtype.Desert),
                "basic land card or Desert card to put into your hand", CardName, "outcaster-greenblade").ConfigureAwait(false));
        card.AddAbility(new TriggeredAbility(card, owner, Triggers.OnEnterBattlefieldSelf(card),
            effects: [search], activeZones: [ZoneType.Battlefield]));
        return card;
    }

    public static int CountDeserts(Player controller)
    {
        ArgumentNullException.ThrowIfNull(controller);

        var count = 0;
        foreach (var c in controller.Zones.Battlefield.GetCards())
        {
            if (CurrentCharacteristics.HasSubtype(c, CardSubtype.Desert)) count++;
        }
        return count;
    }
}
