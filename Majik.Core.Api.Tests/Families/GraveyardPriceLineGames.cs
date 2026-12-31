using System.Text.RegularExpressions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal static class GraveyardPriceLineGames
{
    internal static async Task Play(string name)
    {
        using var game = Table.New(deck: ["Island", "Swamp", "Mountain", "Forest"]);
        var you = game.Alice;
        game.Place(game.Bob, "Hill Giant");
        game.SetTurn(you);
        var card = game.Place(you, name, ZoneType.Graveyard);
        var way = Assert.IsType<CastWayDef>(CastWayDef.GraveyardOf(card));
        var text = EmbeddedCardRepository.Shared.GetByName(name)!.OracleText!;
        var expectedPrice = Regex.Match(text, @"by paying (?<mana>(?:\{[^}]+\})+)").Groups["mana"].Value;
        if (expectedPrice.Length == 0) expectedPrice = card.ManaCostValue.ToBraceString();
        var pool = Regex.Replace(expectedPrice, @"\{([WUBRG])/[WUBRG]\}", "{$1}");
        game.AddMana(you, pool);

        var costs = way.Additions().ToArray();
        if (text.Contains("Retrace", StringComparison.Ordinal))
            Assert.Equal(CardType.Land, Assert.IsType<Majik.Core.Targeting.ObjectFilter.HasCardType>(
                Assert.IsType<CostDef.Discard>(Assert.Single(costs)).Filter).Type);
        if (text.Contains("Jump-start", StringComparison.Ordinal))
            Assert.Equal(new CostDef.Discard(1), Assert.Single(costs));
        if (text.Contains("by discarding two cards", StringComparison.Ordinal))
            Assert.Equal(new CostDef.Discard(2), Assert.Single(costs));
        if (text.Contains("and sacrificing two creatures", StringComparison.Ordinal))
            Assert.Equal(new CostDef.Sacrifice(new Majik.Core.Targeting.ObjectFilter.HasCardType(CardType.Creature), 2, "two creatures"), Assert.Single(costs));
        var life = Regex.Match(text, @"by paying (?<amount>[0-9]+) life");
        if (life.Success)
            Assert.Equal(int.Parse(life.Groups["amount"].Value, System.Globalization.CultureInfo.InvariantCulture),
                Assert.Single(costs.OfType<CostDef.Life>()).Amount);
        if (text.Contains("another creature card", StringComparison.Ordinal))
            Assert.Equal(new CostDef.ExileGraveyardCards(1, CardType.Creature, Other: true), Assert.Single(costs));
        Assert.Equal(text.Contains("rather than paying its mana cost", StringComparison.Ordinal), way.InsteadOfMana is not null);

        if (costs.All(cost => cost is not CostDef.Sacrifice)) game.Place(you, "Grizzly Bears");
        if (costs.Length > 0)
            Assert.DoesNotContain(CastOptionsFor(game, card), offer => offer.ZonePermissionId == PlayPermissions.GraveyardPrintedWayId);
        var payment = RequiredCastPaymentFixture.Supply(game, you, new(costs));
        if (payment.Moves.FirstOrDefault().Card is { } last)
        {
            var from = last.Zone;
            game.Services.Zones.MoveCard(last, from, ZoneType.Exile);
            Assert.DoesNotContain(CastOptionsFor(game, card), offer => offer.ZonePermissionId == PlayPermissions.GraveyardPrintedWayId);
            game.Services.Zones.MoveCard(last, ZoneType.Exile, from, controller: you);
        }
        payment.PreferReturnsAndSacrifices();
        game.Script(you).OtherTargets = request => [request.LegalCandidates.First()];
        var offer = Assert.Single(CastOptionsFor(game, card), option => option.ZonePermissionId == PlayPermissions.GraveyardPrintedWayId);
        if (pool == expectedPrice) Assert.Equal(ManaCost.Parse(pool), offer.ManaCost);
        Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(card, [], AlternativeCost: offer.Alternative)
        {
            ZonePermissionId = offer.ZonePermissionId,
        }));
        Assert.True(you.ManaPool.IsEmpty);
        payment.Check();
        await game.ResolveAsync();
        Assert.Equal(card is Permanent ? ZoneType.Battlefield
            : text.Contains("Jump-start", StringComparison.Ordinal) ? ZoneType.Exile : ZoneType.Graveyard, card.Zone);
        payment.Check();
    }

    private static IEnumerable<CastOption> CastOptionsFor(TestGame game, Card card)
    {
        var context = game.Context();
        var dry = new OfferDryRun(context, game.Services.Effects);
        return CastOptions.Candidates(game.Alice, context)
            .Where(way => ReferenceEquals(way.Card, card)).Select(dry.Offer).OfType<CastOption>();
    }
}
