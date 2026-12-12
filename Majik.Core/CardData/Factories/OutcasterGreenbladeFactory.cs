using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Services;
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
        card.DefinePowerToughnessModifier(PowerToughnessModifier.Each(static ctx => CountDeserts(ctx.You)));

        Permanent source = card;
        var search = new Effect("Search for a basic land or Desert", ctx =>
            SearchAsync(ctx.You(ctx.Source ?? source), ctx));
        card.AddAbility(new TriggeredAbility(card, owner, Triggers.OnEnterBattlefieldSelf(card),
            effects: [search], activeZones: [ZoneType.Battlefield]));
        return card;
    }

    private static async ValueTask SearchAsync(Player player, ResolutionContext ctx)
    {
        var candidates = player.Zones.Library.GetCards().Where(static card => (card.HasType(CardType.Land) && card.HasSupertype(CardSupertype.Basic))
            || card.HasSubtype(CardSubtype.Desert)).ToList();
        var pick = await LibrarySearch.PromptOnlyAsync(ctx, player, candidates, "basic land card or Desert card to put into your hand", CardName)
            .ConfigureAwait(false);
        if (pick is not null)
        {
            if ((ResolvingGame.Zones(ctx, null) ?? ZoneServiceRegistry.Get(player)) is { } zones)
                await zones.MoveCardToAsync(pick, ZoneType.Hand, ctx, player).ConfigureAwait(false);
            else
            {
                player.Zones.Library.RemoveCard(pick);
                player.Zones.Hand.AddCard(pick);
                pick.SetZone(ZoneType.Hand);
            }
        }
        LibraryShuffle.ShuffleLibrary(player, "outcaster-greenblade");
    }

    public static int CountDeserts(Player controller)
    {
        ArgumentNullException.ThrowIfNull(controller);

        var count = 0;
        foreach (var c in controller.Zones.Battlefield.GetCards())
        {
            if (CurrentTypes.HasSubtype(c, CardSubtype.Desert)) count++;
        }
        return count;
    }
}
