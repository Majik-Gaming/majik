using Majik.Bot;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class BattlefieldSpellPricesInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BotsUseTheDiscountAndPayTheTaxAtFourSeats(bool client)
    {
        var seat = new TestSeat(Deck: ["Mountain"], Life: 8);
        using var game = new TestGame(seat, seat, seat, dave: seat, seed: client ? 71 : 72, playersGame: true);
        var you = game.Alice;
        game.SetTurn(you);
        var bots = client
            ? (IPlayerAgent)new BotPlayerAgent(you, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 71))
            : new HeuristicBotAgent();
        for (var i = 1; i < game.Players.Count; i++)
        {
            var foe = game.Players[i];
            game.SetAgent(foe, (i % 2 == 0) == client
                ? BotSeat.Create(foe, "Default", seed: 80 + i, strategy: "heuristic")
                : new HeuristicBotAgent());
        }
        var helm = game.Place(you, "Helm of Awakening", ZoneType.Hand);
        Assert.True(CardImplementation.IsPlayable(helm, out var refusal), refusal);
        var piker = game.Place(you, "Goblin Piker", ZoneType.Hand);
        game.Place(game.Bob, "Chill");
        Permanent[] lands = [.. new[] { "Wastes", "Wastes", "Wastes", "Wastes", "Mountain" }
            .Select(name => (Permanent)game.Place(you, name))];

        foreach (var (expected, price) in new[] { (helm, "{2}"), (piker, "{2}{R}") })
        {
            Assert.Equal(price, Quote(game, you, expected));
            var action = await bots.ChoosePriorityActionAsync(game.Context(you));
            Assert.True(action is PriorityAction.CastSpell, $"Expected to cast {expected.Name} for {price}, but chose {action}.");
            var move = (PriorityAction.CastSpell)action;
            Assert.Same(expected, move.Card);
            game.SetAgent(you, bots);
            Assert.True(await game.ActAsync(you, move));
            game.SetAgent(you, game.Script(you));
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Battlefield, expected.Zone);
        }
        Assert.All(lands, land => Assert.True(land.IsTapped));
        Assert.True(you.ManaPool.IsEmpty);
        game.SetAgent(you, bots);
        using var faults = EngineDiagnostics.Collect();
        await game.PlayOnAsync(you, turn: 3, lastTurn: 14).WaitAsync(HangGuard.Bound);
        Assert.Empty(faults.Faults);
        Assert.Single(game.Players, player => !player.HasLost);
    }

    [Fact]
    public void TheTaxPolicyOnlyUsesOpponentCardsItCanSee()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        var chill = game.Place(you, "Chill", ZoneType.Hand);
        game.Place(you, "Goblin Piker", ZoneType.Hand);
        var question = new CastHoldQuestion(game.Context(you), you, chill, null);
        var policy = new StaticSpellPrice();
        Assert.True(policy.Holds(ref question));
        var hidden = game.Place(game.Players[^1], "Goblin Piker", ZoneType.Hand);
        Assert.True(policy.Holds(ref question));
        using var revealed = HandReveals.RevealToAll([hidden]);
        Assert.False(policy.Holds(ref question));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void AQuoteLeavesThePositionIntactAndCountsEachTaxOnce(int sources)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var caster = game.Alice;
        var spell = game.Place(caster, "Goblin Piker", ZoneType.Hand);
        for (var i = 0; i < sources; i++) game.Place(game.Bob, "Chill");
        var basis = ManaCost.Parse(spell.ManaCost);
        var position = Fingerprint();
        var generic = 0;
        const int quotes = 128;

        var bytes = AllocationMeasurement.MeasureBytes(() =>
        {
            for (var i = 0; i < quotes; i++)
                generic = CostReduction.GetEffectiveCost(spell, caster, game.Players, basis).Generic;
        });
        if (sources == 0) bytes.RequireClean();
        else bytes.AtMost(320 * quotes);

        Assert.Equal(1 + 2 * sources, generic);
        Assert.Equal(position, Fingerprint());
        string Fingerprint() => StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
    }
}
