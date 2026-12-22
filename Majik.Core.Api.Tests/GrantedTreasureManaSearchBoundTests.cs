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
                Assert.True(payable <= 64 * lands, $"Visited {payable} states for payable on {lands} lands.");
                Assert.True(hint <= 64 * lands, $"Visited {hint} states for the X hint on {lands} lands.");
                Assert.True(named <= 128 * lands, $"Visited {named} states naming every source on {lands} lands.");
                Assert.True(payable <= 5 * fewest, $"{fewest} states with 3 Treasures became {payable} with {treasures}.");
            }
        }
    }

    // CR 601.2g, 611.3a: one cost of every color asks for each Treasure's ten outputs. The grant is proved to stay
    // through the payment, so the search is no wider than it was when one ability made the two mana.
    [Theory]
    [InlineData("goldspan", false, false)]
    [InlineData("goldspan", true, false)]
    [InlineData("goldspan", false, true)]
    [InlineData("goldspan", true, true)]
    [InlineData("both", false, false)]
    [InlineData("both", true, false)]
    [InlineData("both", false, true)]
    [InlineData("both", true, true)]
    public async Task ACostOfEveryColorStaysBounded(string grantor, bool glitters, bool filter)
    {
        foreach (var (lands, treasures) in new[] { (8, 7), (8, 15), (20, 10), (20, 15) })
        {
            using var game = await Board(grantor, glitters, lands, treasures);
            if (filter) game.Place(game.Alice, "Boros Signet");
            var context = PaymentContext.For(game.Alice);
            foreach (var cost in new[] { $"{{{lands}}}WUBRR", $"{{{lands + treasures / 2}}}RG" })
            {
                ManaPaymentResolver.ResetSearchStates();
                Assert.True(Payment.IsPayable(TotalCost.OfMana(ManaCost.Parse(cost), ManaSpendContext.None), context));
                var states = ManaPaymentResolver.SearchStatesTotal;
                output.WriteLine($"{grantor} {glitters} {filter}: {lands} lands, {treasures} Treasures, {cost}: {states}");
                Assert.True(states <= 64 * lands, $"Visited {states} states for {cost} on {lands} lands and {treasures} Treasures.");
            }
        }
    }

    // CR 601.2g: a bot's own choice of sources, not a payment the player named. A source that is sacrificed
    // makes one mana or two of a color, and the choice does not try the one where the two does all it does.
    [Theory]
    // With a check land: its second color unmet, or met by a Swamp.
    [InlineData("goldspan", true, false)]
    [InlineData("goldspan", false, true)]
    [InlineData("goldspan", true, true)]
    [InlineData("talent", true, true)]
    [InlineData("goldspan", true, true, "Bleachbone Verge")]
    [InlineData("talent", true, true, "Bleachbone Verge", "Swamp")]
    public async Task ABotsChoiceOfSourcesStaysBounded(string grantor, bool glitters, bool filter, params string[] extra)
    {
        foreach (var lands in new[] { 8, 20 })
            foreach (var treasures in new[] { 7, 10, 15 })
            {
                using var game = await Board(grantor, glitters, lands, treasures);
                if (filter) game.Place(game.Alice, "Boros Signet");
                foreach (var name in extra) game.Place(game.Alice, name);
                var maximum = lands + 2 * treasures + (glitters ? 2 : 0) + (filter ? 1 : 0) + extra.Length;
                var context = PaymentContext.For(game.Alice);

                ManaPaymentResolver.ResetSearchStates();
                var before = GC.GetAllocatedBytesForCurrentThread();
                IReadOnlyList<ICard>? sources;
                using (ManaPaymentResolver.WithStateCap(128 * lands + 1))
                    sources = context.Search.SelectSourcesAllowing(game.Alice, ManaCost.Parse($"{{{maximum - 1}}}G"),
                        BotManaPolicy.MadeToBeSpent);
                var states = ManaPaymentResolver.SearchStatesTotal;
                output.WriteLine($"{grantor} {glitters} {filter} [{string.Join(", ", extra)}]: {lands} lands, {treasures} Treasures: {states} states, "
                    + $"{(GC.GetAllocatedBytesForCurrentThread() - before) >> 20} MB");

                Assert.True(states <= 128 * lands, $"Visited {states} states on {lands} lands and {treasures} Treasures.");
                Assert.Equal(treasures, sources!.Count(card => card.Name == "Treasure"));

                // The sources chosen pay: the payment a bot then makes names each one.
                if (treasures != 7) continue;
                var request = TestPayments.Request(game.Alice, $"{maximum - 1}G");
                Assert.Null(Payment.Validate(request.Cost, request.PlanFrom(sources!), request.Context).Problem);
            }
    }

    // CR 601.2g: the plan a player or bot makes by naming its sources, every one used. A Treasure's one mana
    // is tried before its two, and a payment that needs the two is not searched for after the ones left too little.
    [Theory]
    // Goldspan Dragon, All That Glitters and Whisperer of the Wilds; with a Boros Signet; or both.
    [InlineData("goldspan", true, false)]
    [InlineData("goldspan", false, true)]
    [InlineData("goldspan", true, true)]
    [InlineData("talent", true, true)]
    public async Task ThePlanOfNamedSourcesStaysBounded(string grantor, bool glitters, bool filter)
    {
        foreach (var lands in new[] { 8, 20 })
            foreach (var treasures in new[] { 7, 10, 15, 20 })
            {
                using var game = await Board(grantor, glitters, lands, treasures);
                if (filter) game.Place(game.Alice, "Boros Signet");
                var sources = game.Alice.Zones.Battlefield.GetCards()
                    .Where(card => card.Name is "Forest" or "Treasure" or "Whisperer of the Wilds" or "Boros Signet").ToList();
                var maximum = lands + 2 * treasures + (glitters ? 2 : 0) + (filter ? 1 : 0);

                // All of it, one less, and about half the Treasures' second mana.
                foreach (var amount in new[] { maximum, maximum - 1, maximum - treasures / 2 })
                {
                    var request = TestPayments.Request(game.Alice, $"{amount - 1}G");
                    ManaPaymentResolver.ResetSearchStates();
                    var before = GC.GetAllocatedBytesForCurrentThread();
                    PaymentPlan plan;
                    using (ManaPaymentResolver.WithStateCap(128 * lands + 1)) plan = request.PlanFrom(sources);
                    var states = ManaPaymentResolver.SearchStatesTotal;
                    output.WriteLine($"{grantor} {glitters} {filter}: {lands} lands, {treasures} Treasures, {{{amount - 1}}}{{G}}: "
                        + $"{states} states, {(GC.GetAllocatedBytesForCurrentThread() - before) >> 20} MB");

                    Assert.True(states <= 128 * lands, $"Visited {states} states for {amount} mana on {lands} lands and {treasures} Treasures.");
                    Assert.Null(Payment.Validate(request.Cost, plan, request.Context).Problem);
                    Assert.Equal(sources.Count, plan.Activations.Length);
                }

                // Five colors at once, and one mana more than the sources make, which is refused.
                foreach (var (cost, pays) in new[] { ($"{{{maximum - 5}}}{{W}}{{U}}{{B}}{{R}}{{G}}", true), ($"{{{maximum}}}{{G}}", false) })
                {
                    var request = TestPayments.Request(game.Alice, cost);
                    ManaPaymentResolver.ResetSearchStates();
                    PaymentPlan plan;
                    using (ManaPaymentResolver.WithStateCap(128 * lands + 1)) plan = request.PlanFrom(sources);
                    var states = ManaPaymentResolver.SearchStatesTotal;
                    output.WriteLine($"{grantor} {glitters} {filter}: {lands} lands, {treasures} Treasures, {cost}: {states} states");

                    Assert.True(states <= 128 * lands, $"Visited {states} states for {cost} on {lands} lands and {treasures} Treasures.");
                    Assert.Equal(pays, Payment.Validate(request.Cost, plan, request.Context).Problem is null);
                }
            }
    }

    private static async Task<TestGame> Board(string grantor, bool glitters, int lands, int treasures)
    {
        var game = new TestGame();
        var you = game.Alice;
        for (var i = 0; i < lands; i++) game.Place(you, "Forest");
        if (grantor is "talent" or "two" or "both") await LevelTwoTalent(game);
        if (grantor == "two") await LevelTwoTalent(game);
        if (grantor is "goldspan" or "both") game.Place(you, "Goldspan Dragon");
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
