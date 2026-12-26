using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>CR 602.2b and 613.4c — an activated land search and a graveyard-dependent modifier.</summary>
[CardName("Elvish Reclaimer")]
public static class ElvishReclaimerFactory
{
    public const string CardName = "Elvish Reclaimer";
    public const string PrintedManaCost = "{G}";
    public const int PumpThreshold = 3;

    public static Creature Create(Player owner)
    {
        var card = new Creature(CardName, PrintedManaCost, 1, 2, subtypes: [CardSubtype.Elf, CardSubtype.Warrior]);
        card.SetOwner(owner);
        card.SetController(owner);
        card.DefinePowerToughnessModifier(PowerToughnessModifier.Each(static ctx => CountLandsInGraveyard(ctx.You) >= PumpThreshold ? 2 : 0) with
        {
            PaymentRead = PaymentCharacteristicRead.Graveyard,
        });

        Permanent source = card;
        var search = new Effect("Search for a land and put it onto the battlefield tapped",
            ctx => SearchAsync(ctx.You(ctx.Source ?? source), ctx));
        card.AddAbility(new ActivatedAbility(card, owner,
            costs: [new ManaCostCost("{2}"), AdditionalCost.Tap(card),
                new SacrificeFilteredCost(ObjectFilter.Is(CardType.Land), 1, "sacrifice a land", card)],
            effects: [search]));
        return card;
    }

    private static async ValueTask SearchAsync(Player player, ResolutionContext ctx)
    {
        var candidates = player.Zones.Library.GetCards().Where(static card => CurrentCharacteristics.HasType(card, CardType.Land)).ToList();
        var pick = await LibrarySearch.PromptOnlyAsync(ctx, player, candidates, "land card").ConfigureAwait(false);
        if (pick is not null)
            await ZoneService.PutOntoBattlefieldAsync(pick, player, ctx, tapped: true).ConfigureAwait(false);
        LibraryShuffle.ShuffleLibrary(player, "elvish-reclaimer");
    }

    public static int CountLandsInGraveyard(Player controller)
    {
        ArgumentNullException.ThrowIfNull(controller);
        int n = 0;
        foreach (var c in controller.Zones.Graveyard.GetCards())
        {
            if (CurrentCharacteristics.HasType(c, CardType.Land)) n++;
        }
        return n;
    }
}
