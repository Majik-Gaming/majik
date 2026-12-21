using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Game.Casting;
using Majik.Core.Game.Offering;
using Majik.Core.Payments;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

[Trait("Category", "Guard")]
public class PrintedOffspringGuardTests
{
    [Fact]
    public async Task EveryPrintedOffspringBuildChargesItsCostAndMakesTheToken()
    {
        // Read the pool independently of the cost reader and the card builders.
        var line = new System.Text.RegularExpressions.Regex(@"(?m)^Offspring ((?:\{[^{}]+\})+)");
        var pool = EmbeddedCardRepository.Shared.Search(q: null, implementedOnly: false, limit: int.MaxValue)
            .Select(row => (row.Name, Price: line.Match(row.OracleText ?? "")))
            .Where(row => row.Price.Success).ToArray();
        pool.Should().NotBeEmpty();

        foreach (var row in pool)
        {
            using var game = new TestGame();
            var player = game.Alice;
            var card = game.Place(player, row.Name, ZoneType.Hand);
            game.AddMana(player, "WWWWUUUUBBBBRRRRGGGG");
            game.SetTurn(player);
            var context = game.Context(player);
            var expected = ManaCost.Parse(row.Price.Groups[1].Value);
            var paid = CastOptions.Candidates(player, context)
                .Should().ContainSingle(o => o.Card == card && o.Kind == "Offspring").Which;
            paid.Additional.Should().ContainSingle(c => c is OffspringAdditionalCost && ((OffspringAdditionalCost)c).Cost.Equals(expected), row.Name);

            // This witness isolates the keyword even on cards with other unproved
            // text. The ordinary payment, entry and copy still run in the game.
            var scope = new GameContext(player, game.Players, player, 1, StepStateType.PreCombatMain, game.Services.Stack);
            var flow = new SpellCastFlow(game.Services.Stack, game.Services.Zones, game.Services.EventBus);
            game.Script(player).OtherTargets = request => request.LegalCandidates.Take(request.MinTargets).ToArray();
            await flow.CastAsync(player, card, CastDefinitions.PlainPermanent, game.Script(player), scope,
                additionalCosts: paid.Additional, payment: CastPayment.InFlow(PaymentContext.For(player)));
            await game.ResolveAsync();
            player.Zones.Battlefield.GetCards().OfType<Permanent>()
                .Should().ContainSingle(c => c.IsToken && c.Name == row.Name
                    && c.GetEffectivePower() == 1 && c.GetEffectiveToughness() == 1, row.Name);
        }
    }
}
