using Majik.Core.Api.Commands;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Abilities;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests;

/// <summary>
/// CR 601.2g, 605.3a, 613.1f: a mana ability granted to each Treasure leaves equal Treasures counted, not listed,
/// so the payment search stays bounded as they grow. Limits are those of the ungranted boards.
/// </summary>
[Trait("NotAGuard", "bounds of one payment board")]
public sealed class GrantedTreasureManaSearchBoundTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("none", false)]
    [InlineData("talent", false)]
    [InlineData("goldspan", false)]
    [InlineData("two", false)]
    [InlineData("none", true)]
    [InlineData("talent", true)]
    [InlineData("goldspan", true)]
    [InlineData("two", true)]
    public async Task ManyGrantedTreasuresKeepSearchWorkBounded(string grantor, bool glitters)
    {
        foreach (var lands in new[] { 8, 12, 20 })
        {
            var fewest = 0L;
            foreach (var treasures in new[] { 3, 5, 7 })
            {
                using var game = await Board(grantor, glitters, lands, treasures);
                var payer = game.Alice;
                var sources = payer.Zones.Battlefield.GetCards()
                    .Where(card => card.Name is "Forest" or "Treasure" or "Whisperer of the Wilds").ToList();
                var maximum = lands + (grantor == "none" ? 1 : 2) * treasures + (glitters ? 2 : 0);
                var context = PaymentContext.For(payer);

                long payable = 0;
                foreach (var amount in new[] { maximum, maximum + 1 })
                {
                    var cost = TotalCost.OfMana(ManaCost.Parse($"{{{amount - 1}}}G"), ManaSpendContext.None);
                    ManaPaymentResolver.ResetSearchStates();
                    Assert.Equal(amount == maximum, Payment.IsPayable(cost, context));
                    payable = Math.Max(payable, ManaPaymentResolver.SearchStatesTotal);
                }

                var hurricane = game.Place(payer, "Hurricane", ZoneType.Hand);
                var remote = new RemoteAgent(payer, id => id == hurricane.InstanceId ? hurricane : null);
                ManaPaymentResolver.ResetSearchStates();
                var pending = remote.ChooseXAsync(game.Context(payer), hurricane);
                var maxX = remote.PendingPayload?.MaxX;
                var hint = ManaPaymentResolver.SearchStatesTotal;
                remote.Submit(new ChooseXCommand(0) { PlayerId = payer.Id });
                await pending.WaitAsync(HangGuard.Bound);
                Assert.Equal(maximum - 1, maxX);

                var request = TestPayments.Request(payer, $"{maximum - 1}G", hurricane);
                ManaPaymentResolver.ResetSearchStates();
                var plan = request.PlanFrom(sources);
                var named = ManaPaymentResolver.SearchStatesTotal;
                Assert.NotNull(plan);

                output.WriteLine($"{grantor}{(glitters ? "+glitters" : "")}: {lands} lands, {treasures} Treasures: "
                    + $"payable {payable}, X hint {hint}, naming every source {named}");
                if (treasures == 3) fewest = payable;
                // With a read of the board beside them, each Treasure's two abilities are more to rule out.
                Assert.True(payable <= (glitters ? 128 : 64) * lands, $"Visited {payable} states for payable on {lands} lands.");
                Assert.True(hint <= (glitters ? 128 : 64) * lands, $"Visited {hint} states for the X hint on {lands} lands.");
                Assert.True(named <= 128 * lands, $"Visited {named} states naming every source on {lands} lands.");
                Assert.True(payable <= 5 * fewest, $"{fewest} states with 3 Treasures became {payable} with {treasures}.");
            }
        }
    }

    private static async Task<TestGame> Board(string grantor, bool glitters, int lands, int treasures)
    {
        var game = new TestGame();
        var you = game.Alice;
        for (var i = 0; i < lands; i++) game.Place(you, "Forest");
        if (grantor is "talent" or "two") await LevelTwoTalent(game);
        if (grantor == "two") await LevelTwoTalent(game);
        if (grantor == "goldspan") game.Place(you, "Goldspan Dragon");
        for (var i = 0; i < treasures; i++) TokenFactory.CreateTreasure(you, game.Services.Zones);
        if (glitters)
        {
            var bear = (Permanent)game.Place(you, "Grizzly Bears");
            ((Permanent)game.Place(you, "All That Glitters")).AttachTo(bear);
            ((Permanent)game.Place(you, "Whisperer of the Wilds")).ClearSummoningSickness();
        }
        return game;
    }

    private static async Task LevelTwoTalent(TestGame game)
    {
        var talent = await game.EnterAsync(game.Alice, (Permanent)DefinitionBuild.Build(
            EmbeddedCardRepository.Shared.GetByName("Alchemist's Talent")!.Print, game.Alice));
        await game.ResolveAsync();
        foreach (var token in game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>()
                     .Where(card => card.Name == "Treasure").ToArray())
            game.Leave(token, ZoneType.Graveyard);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "1R");
        await game.ActivateAsync(game.Alice,
            talent.Abilities.OfType<ActivatedAbility>().Single(a => a.Label == "{1}{R}: Level 2"));
        await game.ResolveAsync();
    }
}
