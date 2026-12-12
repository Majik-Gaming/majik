using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>CR 603.6a, 613.1f and 613.4c — a basic-land search and delirium-dependent vigilance and modifier.</summary>
[CardName("Spineseeker Centipede")]
public static class SpineseekerCentipedeFactory
{
    public const string CardName = "Spineseeker Centipede";
    public const int DeliriumThreshold = 4;

    private static readonly CardDefinition Definition = CardDefinitionLoader.FromEmbeddedResource("spineseeker-centipede");

    public static Creature Create(Player owner)
    {
        var card = (Creature)CardDefinitionFactory.Build(Definition, owner);
        card.SetOwner(owner);
        card.SetController(owner);
        card.DefinePowerToughnessModifier(new PowerToughnessModifier(
            static ctx => IsDeliriumActive(ctx.You) ? 1 : 0,
            static ctx => IsDeliriumActive(ctx.You) ? 2 : 0));

        Permanent source = card;
        var search = new Effect("Search for a basic land", ctx =>
            SearchAsync(ctx.You(ctx.Source ?? source), ctx));
        card.AddAbility(new TriggeredAbility(card, owner, Triggers.OnEnterBattlefieldSelf(card),
            effects: [search], activeZones: [ZoneType.Battlefield]));

        card.AddAbility(new ConditionalSelfGrant(
            new KeywordAbility("Vigilance", card, owner), static source => source.Controller is { } controller && IsDeliriumActive(controller),
            keyword: null, "Delirium — This creature gets +1/+2 and has vigilance as long as there are four or more card types among cards in your graveyard.", "Vigilance"));
        return card;
    }

    private static async ValueTask SearchAsync(Player player, ResolutionContext ctx)
    {
        var candidates = player.Zones.Library.GetCards().Where(static card => card.HasType(CardType.Land) && card.HasSupertype(CardSupertype.Basic)).ToList();
        var pick = await LibrarySearch.PromptOnlyAsync(ctx, player, candidates, "basic land card to put into your hand", CardName)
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
        LibraryShuffle.ShuffleLibrary(player, "spineseeker-centipede");
    }

    public static bool IsDeliriumActive(Player controller)
    {
        ArgumentNullException.ThrowIfNull(controller);
        return TarmogoyfFactory.CountDistinctCardTypes(
            controller.Zones.Graveyard.GetCards()) >= DeliriumThreshold;
    }
}
